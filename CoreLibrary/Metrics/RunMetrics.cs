using System.Diagnostics;
using System.Net.NetworkInformation;

namespace CoreLibrary.Metrics
{
	/// <summary>
	/// Collects the per-run performance parameters for one program (Sending / Queuing / Buffering)
	/// under one experiment condition, and reduces them to a <see cref="RunSummary"/>.
	///
	/// Everything here is either a direct counter read or an arithmetic reduction of one. The only
	/// modelled value is energy when RAPL is unavailable, and it carries its provenance with it.
	/// </summary>
	public sealed class RunMetrics
	{
		private readonly object _gate = new();
		private readonly Process _process = Process.GetCurrentProcess();
		private readonly Stopwatch _wall = new();
		private readonly EnergyReader _energy;
		private readonly ConnectivityTracker? _connectivity;

		// One entry per message: we report the distribution, not just a mean. The off-net
		// latencies span orders of magnitude, where a mean alone is close to useless.
		private readonly List<double> _latenciesMs = new();
		private readonly List<double> _ingestMs = new();
		private readonly List<double> _dwellMs = new();
		private readonly List<double> _deliveryMs = new();

		// Delivery integrity.
		private readonly HashSet<int> _seenSeq = new();

		private readonly TimeSpan _cpuAtStart;
		private readonly TimeSpan _gcPauseAtStart;
		private readonly long _workingSetAtStart;
		private readonly long _managedHeapAtStart;
		private readonly long _allocatedAtStart;
		private readonly int _gen0AtStart;
		private readonly int _gen1AtStart;
		private readonly int _gen2AtStart;
		private readonly long _nicSentAtStart;
		private readonly long _nicRecvAtStart;

		private long _payloadBytesIn;
		private long _payloadBytesOut;
		private int _messageCount;
		private int _malformedCount;
		private int _duplicateCount;
		private int _outOfOrderCount;
		private int _highestSeqSeen;

		// Jitter (RFC 3550) and inter-arrival tracking.
		private DateTime? _prevSentUtc;
		private DateTime? _prevReceivedUtc;
		private double _rfc3550Jitter;
		private double _absIpdvSum;
		private int _ipdvSamples;

		// Backlog / drain.
		private int _peakBacklog;
		private int _lastBacklog;
		private DateTime? _firstMessageUtc;
		private DateTime? _lastMessageUtc;

		// Resource time series. Sampled every SampleEvery messages - reading the process counters
		// is a syscall, and doing it per message would add overhead to the latency being measured.
		private const int SampleEvery = 25;
		private readonly List<ResourceSample> _timeline = new();

		private readonly ClockOffset? _clockOffset;

		public RunMetrics(
			string program,
			ConnectivityTracker? connectivity = null,
			ClockOffset? clockOffset = null)
		{
			Program = program;
			StartedUtc = DateTime.UtcNow;

			_connectivity = connectivity;
			_clockOffset = clockOffset;
			_energy = new EnergyReader(AppConfig.CpuTdpWatts);

			_process.Refresh();
			_cpuAtStart = _process.TotalProcessorTime;
			_gcPauseAtStart = GC.GetTotalPauseDuration();
			_workingSetAtStart = _process.WorkingSet64;
			_managedHeapAtStart = GC.GetTotalMemory(forceFullCollection: false);
			_allocatedAtStart = GC.GetTotalAllocatedBytes(precise: false);
			_gen0AtStart = GC.CollectionCount(0);
			_gen1AtStart = GC.CollectionCount(1);
			_gen2AtStart = GC.CollectionCount(2);
			(_nicSentAtStart, _nicRecvAtStart) = ReadNicCounters();

			_wall.Start();
		}

		public string Program { get; }
		public DateTime StartedUtc { get; }

		/// <summary>Record one successfully delivered message.</summary>
		public void Record(in MessageObservation obs)
		{
			lock (_gate)
			{
				_messageCount++;
				_payloadBytesOut += obs.SentBytes;
				_payloadBytesIn += obs.ReceivedBytes;
				_latenciesMs.Add(obs.LatencyMs);

				if (obs.IngestMs.HasValue) _ingestMs.Add(obs.IngestMs.Value);
				if (obs.DwellMs.HasValue) _dwellMs.Add(obs.DwellMs.Value);
				if (obs.DeliveryMs.HasValue) _deliveryMs.Add(obs.DeliveryMs.Value);

				// --- Integrity: duplicates and reordering ---
				if (obs.Seq > 0)
				{
					if (!_seenSeq.Add(obs.Seq))
					{
						_duplicateCount++;
					}

					// A sequence number lower than the highest already seen means this message
					// overtook an earlier one in flight.
					if (obs.Seq < _highestSeqSeen)
					{
						_outOfOrderCount++;
					}
					else
					{
						_highestSeqSeen = obs.Seq;
					}
				}

				// --- Jitter ---
				// RFC 3550 s6.4.1: D(i-1,i) = (R_i - R_i-1) - (S_i - S_i-1), i.e. the change in
				// transit time between consecutive messages. Unlike absolute latency this is a
				// DIFFERENCE of differences, so a constant clock offset between the producer and
				// the fog node cancels out entirely - it is valid even if the clocks disagree.
				if (_prevSentUtc.HasValue && _prevReceivedUtc.HasValue)
				{
					var d = (obs.ReceivedUtc - _prevReceivedUtc.Value).TotalMilliseconds
							- (obs.SentUtc - _prevSentUtc.Value).TotalMilliseconds;

					_rfc3550Jitter += (Math.Abs(d) - _rfc3550Jitter) / 16.0;
					_absIpdvSum += Math.Abs(d);
					_ipdvSamples++;
				}

				_prevSentUtc = obs.SentUtc;
				_prevReceivedUtc = obs.ReceivedUtc;

				// Earliest and latest ARRIVAL, not first- and last-recorded. In the live consumers
				// these coincide, but taking them as min/max means drain time can never come out
				// negative - a duration that can go negative is a trap for whoever reads it.
				if (_firstMessageUtc is null || obs.ReceivedUtc < _firstMessageUtc)
				{
					_firstMessageUtc = obs.ReceivedUtc;
				}

				if (_lastMessageUtc is null || obs.ReceivedUtc > _lastMessageUtc)
				{
					_lastMessageUtc = obs.ReceivedUtc;
				}

				if (_messageCount % SampleEvery == 0)
				{
					_timeline.Add(SampleResources());
				}
			}
		}

		/// <summary>
		/// Reads the live CPU / memory / power / network counters. Called under _gate.
		/// </summary>
		private ResourceSample SampleResources()
		{
			_process.Refresh();

			var elapsed = _wall.Elapsed.TotalSeconds;
			var cpu = (_process.TotalProcessorTime - _cpuAtStart).TotalSeconds;
			var (nicSent, nicRecv) = ReadNicCounters();

			var payloadBytes = _payloadBytesIn > 0 ? _payloadBytesIn : _payloadBytesOut;
			var energy = _energy.EnergyJoules(TimeSpan.FromSeconds(cpu));

			return new ResourceSample(
				ElapsedSeconds: elapsed,
				MessagesSoFar: _messageCount,
				CpuSeconds: cpu,
				CpuPercentOfOneCore: elapsed > 0 ? cpu / elapsed * 100.0 : 0,
				WorkingSetMb: _process.WorkingSet64 / 1_048_576.0,
				ManagedHeapMb: GC.GetTotalMemory(false) / 1_048_576.0,
				AllocatedMb: (GC.GetTotalAllocatedBytes(false) - _allocatedAtStart) / 1_048_576.0,
				Gen0Collections: GC.CollectionCount(0) - _gen0AtStart,
				EnergyJoules: energy,
				AverageWatts: energy.HasValue && elapsed > 0 ? energy.Value / elapsed : null,
				NicBytesSent: nicSent - _nicSentAtStart,
				NicBytesReceived: nicRecv - _nicRecvAtStart,
				PayloadMb: payloadBytes / 1_048_576.0,
				ThroughputMbps: elapsed > 0 ? payloadBytes * 8.0 / elapsed / 1_000_000.0 : 0,
				LatencyMeanMs: _latenciesMs.Count > 0 ? _latenciesMs.Average() : 0,
				Backlog: _lastBacklog);
		}

		/// <summary>A message arrived but could not be parsed - tracked so loss stays visible.</summary>
		public void RecordMalformed()
		{
			lock (_gate)
			{
				_malformedCount++;
			}
		}

		/// <summary>
		/// Sample the pending backlog: unread rows for buffering, ready messages for queuing.
		/// Shows whether the fog node keeps up, and how deep the queue got during an outage.
		/// </summary>
		public void RecordBacklog(int depth)
		{
			lock (_gate)
			{
				_lastBacklog = depth;

				if (depth > _peakBacklog)
				{
					_peakBacklog = depth;
				}
			}
		}

		/// <param name="completed">
		/// False when the run was interrupted. Recorded in the summary so a truncated run can
		/// never be mistaken for a finished one - a 300-message partial and a 4096-message
		/// complete run otherwise look identical once they are a row in a table.
		/// </param>
		public RunSummary Snapshot(bool completed = true)
		{
			lock (_gate)
			{
				_process.Refresh();

				var wallSeconds = _wall.Elapsed.TotalSeconds;
				var cpuTime = _process.TotalProcessorTime - _cpuAtStart;
				var (nicSent, nicRecv) = ReadNicCounters();

				var latencies = Sorted(_latenciesMs);
				var payloadBytes = _payloadBytesIn > 0 ? _payloadBytesIn : _payloadBytesOut;
				var energyJoules = _energy.EnergyJoules(cpuTime);

				// Time spent actually absorbing messages, as opposed to waiting for them. In the
				// off-net arm this separates "the link was down" from "the backlog took N seconds
				// to clear once it came back" - the recovery cost, which is the thing the queue is
				// supposed to be buying you.
				var drainSeconds = _firstMessageUtc.HasValue && _lastMessageUtc.HasValue
					? (_lastMessageUtc.Value - _firstMessageUtc.Value).TotalSeconds
					: 0;

				// Ground truth for "how many should have arrived" comes from the DATA - the highest
				// sequence number actually observed - not from the configured batch size. Trusting
				// config here silently reports nonsense the moment the consumer spans more than one
				// producer batch, or the user API returns fewer records than requested.
				//
				// Known limitation, and it belongs in the Methods section: messages lost at the very
				// TAIL of a run are undetectable this way, because nothing later arrives to reveal
				// that they ever existed. Loss is therefore a lower bound.
				var expected = _highestSeqSeen > 0 ? _highestSeqSeen : _messageCount;
				var unique = _seenSeq.Count;

				// Final sample, so the curve reaches the end of the run rather than stopping at the
				// last multiple of SampleEvery.
				var timeline = new List<ResourceSample>(_timeline);

				if (_messageCount > 0)
				{
					timeline.Add(SampleResources());
				}
				var avgWatts = energyJoules.HasValue && wallSeconds > 0
					? energyJoules.Value / wallSeconds
					: (double?)null;

				return new RunSummary
				{
					Program = Program,
					Db = AppConfig.Db,
					NetMode = AppConfig.NetMode,
					BatchSize = expected,
					RunLabel = AppConfig.RunLabel,
					Machine = Environment.MachineName,
					ProcessorCount = Environment.ProcessorCount,
					Completed = completed,
					Timeline = timeline,

					// This machine's clock error against the shared reference. The analyzer pairs
					// the producer's with the consumer's and subtracts the difference out of the
					// measured latency. NaN means unknown - and unknown is NOT zero.
					ClockOffsetMs = _clockOffset?.OffsetMs ?? double.NaN,
					ClockUncertaintyMs = _clockOffset?.UncertaintyMs ?? double.NaN,
					ClockReference = _clockOffset?.Reference ?? "UNKNOWN - not measured",

					StartedUtc = StartedUtc,
					EndedUtc = DateTime.UtcNow,
					WallClockSeconds = wallSeconds,
					DrainSeconds = drainSeconds,
					DrainRateMessagesPerSecond = drainSeconds > 0 ? _messageCount / drainSeconds : 0,

					OutageSeconds = _connectivity?.TotalOutage.TotalSeconds ?? 0,
					OutageCount = _connectivity?.OutageCount ?? 0,
					LongestOutageSeconds = _connectivity?.LongestOutage.TotalSeconds ?? 0,

					MessageCount = _messageCount,
					MalformedCount = _malformedCount,
					UniqueMessages = unique,
					DuplicateCount = _duplicateCount,
					OutOfOrderCount = _outOfOrderCount,
					ExpectedMessages = expected,

					PayloadBytesSent = _payloadBytesOut,
					PayloadBytesReceived = _payloadBytesIn,
					MeanMessageBytes = _messageCount > 0 ? (double)payloadBytes / _messageCount : 0,

					LatencyMeanMs = Mean(latencies),
					LatencyMinMs = latencies.Length > 0 ? latencies[0] : 0,
					LatencyMaxMs = latencies.Length > 0 ? latencies[^1] : 0,
					LatencyP50Ms = Percentile(latencies, 0.50),
					LatencyP95Ms = Percentile(latencies, 0.95),
					LatencyP99Ms = Percentile(latencies, 0.99),
					LatencyStdDevMs = StdDev(latencies),
					LatencyCi95Ms = Ci95(latencies),

					IngestMeanMs = Mean(Sorted(_ingestMs)),
					DwellMeanMs = Mean(Sorted(_dwellMs)),
					DwellP95Ms = Percentile(Sorted(_dwellMs), 0.95),
					DeliveryMeanMs = Mean(Sorted(_deliveryMs)),

					JitterRfc3550Ms = _rfc3550Jitter,
					MeanAbsIpdvMs = _ipdvSamples > 0 ? _absIpdvSum / _ipdvSamples : 0,

					PeakBacklog = _peakBacklog,
					FinalBacklog = _lastBacklog,

					ThroughputMbps = wallSeconds > 0 ? payloadBytes * 8.0 / wallSeconds / 1_000_000.0 : 0,
					GoodputMbps = drainSeconds > 0 ? payloadBytes * 8.0 / drainSeconds / 1_000_000.0 : 0,
					MessagesPerSecond = wallSeconds > 0 ? _messageCount / wallSeconds : 0,

					CpuSeconds = cpuTime.TotalSeconds,
					CpuPercentOfOneCore = wallSeconds > 0 ? cpuTime.TotalSeconds / wallSeconds * 100.0 : 0,
					CpuPercentOfMachine = wallSeconds > 0
						? cpuTime.TotalSeconds / (wallSeconds * Environment.ProcessorCount) * 100.0
						: 0,
					CpuMillisecondsPerMessage = _messageCount > 0
						? cpuTime.TotalMilliseconds / _messageCount
						: 0,
					CpuMillisecondsPerKilobyte = payloadBytes > 0
						? cpuTime.TotalMilliseconds / (payloadBytes / 1024.0)
						: 0,
					GcPauseMs = (GC.GetTotalPauseDuration() - _gcPauseAtStart).TotalMilliseconds,
					ThreadCount = _process.Threads.Count,

					WorkingSetDeltaBytes = _process.WorkingSet64 - _workingSetAtStart,
					PeakWorkingSetBytes = _process.PeakWorkingSet64,
					ManagedHeapDeltaBytes = GC.GetTotalMemory(false) - _managedHeapAtStart,
					TotalAllocatedBytes = GC.GetTotalAllocatedBytes(false) - _allocatedAtStart,
					BytesAllocatedPerMessage = _messageCount > 0
						? (double)(GC.GetTotalAllocatedBytes(false) - _allocatedAtStart) / _messageCount
						: 0,
					Gen0Collections = GC.CollectionCount(0) - _gen0AtStart,
					Gen1Collections = GC.CollectionCount(1) - _gen1AtStart,
					Gen2Collections = GC.CollectionCount(2) - _gen2AtStart,

					NicBytesSent = nicSent - _nicSentAtStart,
					NicBytesReceived = nicRecv - _nicRecvAtStart,

					EnergyJoules = energyJoules,
					AverageWatts = avgWatts,
					EnergyMillijoulesPerMessage = energyJoules.HasValue && _messageCount > 0
						? energyJoules.Value * 1000.0 / _messageCount
						: null,
					EnergyJoulesPerMegabyte = energyJoules.HasValue && payloadBytes > 0
						? energyJoules.Value / (payloadBytes / 1_048_576.0)
						: null,
					MbpsPerWatt = avgWatts is > 0 && wallSeconds > 0
						? payloadBytes * 8.0 / wallSeconds / 1_000_000.0 / avgWatts.Value
						: null,
					EnergySource = _energy.SourceDescription,
					AssumedCpuWatts = AppConfig.CpuTdpWatts
				};
			}
		}

		private static double[] Sorted(List<double> values)
		{
			var copy = values.ToArray();
			Array.Sort(copy);
			return copy;
		}

		private static double Mean(double[] values) => values.Length > 0 ? values.Average() : 0;

		private static double Percentile(double[] sorted, double p)
		{
			if (sorted.Length == 0)
			{
				return 0;
			}

			// Nearest-rank. Simple, and defensible to state in a Methods section.
			var rank = (int)Math.Ceiling(p * sorted.Length) - 1;
			return sorted[Math.Clamp(rank, 0, sorted.Length - 1)];
		}

		private static double StdDev(double[] values)
		{
			if (values.Length < 2)
			{
				return 0;
			}

			var mean = values.Average();
			var sumSq = values.Sum(v => (v - mean) * (v - mean));

			// Sample standard deviation (n-1).
			return Math.Sqrt(sumSq / (values.Length - 1));
		}

		/// <summary>
		/// Half-width of the 95% confidence interval on the mean (1.96 * SE, normal approximation).
		/// Report the mean as "mean +/- this". A results table with no interval invites the
		/// question of whether the difference between two conditions is real at all.
		/// </summary>
		private static double Ci95(double[] values)
		{
			if (values.Length < 2)
			{
				return 0;
			}

			return 1.96 * StdDev(values) / Math.Sqrt(values.Length);
		}

		/// <summary>
		/// Machine-wide NIC byte counters.
		///
		/// CAVEAT worth stating in the paper: these count ALL traffic on the host, not just this
		/// process. Treat the delta as an upper bound on the run's network load, and keep the box
		/// otherwise idle if you intend to quote it. The PayloadBytes figures are exact.
		/// </summary>
		private static (long Sent, long Received) ReadNicCounters()
		{
			long sent = 0, received = 0;

			try
			{
				foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
				{
					if (nic.OperationalStatus != OperationalStatus.Up ||
						nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
					{
						continue;
					}

					var stats = nic.GetIPStatistics();
					sent += stats.BytesSent;
					received += stats.BytesReceived;
				}
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"NIC counters unavailable: {ex.Message}");
			}

			return (sent, received);
		}
	}
}
