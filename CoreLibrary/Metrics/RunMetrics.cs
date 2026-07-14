using System.Diagnostics;
using System.Net.NetworkInformation;

namespace CoreLibrary.Metrics
{
	/// <summary>
	/// Collects the per-run performance parameters for one program (Sending / Queuing / Buffering)
	/// under one experiment condition, and reduces them to a summary at the end of the run.
	///
	/// Everything here is either a direct counter read or an arithmetic reduction of one. The only
	/// modelled value is energy when RAPL is unavailable, and that carries its provenance with it
	/// (see <see cref="EnergyReader"/>).
	/// </summary>
	public sealed class RunMetrics
	{
		private readonly object _gate = new();
		private readonly Process _process = Process.GetCurrentProcess();
		private readonly Stopwatch _wall = new();
		private readonly EnergyReader _energy;

		// One entry per message. Kept so we can report the distribution, not just a mean:
		// the off-net latencies span orders of magnitude, where a mean alone is close to useless.
		private readonly List<double> _latenciesMs = new();

		private readonly TimeSpan _cpuAtStart;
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

		public RunMetrics(string program)
		{
			Program = program;
			StartedUtc = DateTime.UtcNow;

			_energy = new EnergyReader(AppConfig.CpuTdpWatts);

			_process.Refresh();
			_cpuAtStart = _process.TotalProcessorTime;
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

		/// <summary>
		/// Record one successfully processed message.
		/// </summary>
		/// <param name="sentBytes">
		/// Size as the producer measured it - from the AMQP header on the queuing path, or the
		/// row's Size column on the buffering path. 0 when unknown.
		/// </param>
		/// <param name="receivedBytes">Size as measured on arrival.</param>
		public void RecordMessage(int sentBytes, int receivedBytes, double latencyMs)
		{
			lock (_gate)
			{
				_messageCount++;
				_payloadBytesOut += sentBytes;
				_payloadBytesIn += receivedBytes;
				_latenciesMs.Add(latencyMs);
			}
		}

		/// <summary>Record bytes emitted by a producer.</summary>
		public void RecordSent(int payloadBytes)
		{
			lock (_gate)
			{
				_messageCount++;
				_payloadBytesOut += payloadBytes;
			}
		}

		/// <summary>A message arrived but could not be parsed - tracked so loss is visible.</summary>
		public void RecordMalformed()
		{
			lock (_gate)
			{
				_malformedCount++;
			}
		}

		public RunSummary Snapshot()
		{
			lock (_gate)
			{
				_process.Refresh();

				var wallSeconds = _wall.Elapsed.TotalSeconds;
				var cpuTime = _process.TotalProcessorTime - _cpuAtStart;
				var (nicSent, nicRecv) = ReadNicCounters();

				var latencies = _latenciesMs.ToArray();
				Array.Sort(latencies);

				var payloadBytes = _payloadBytesIn > 0 ? _payloadBytesIn : _payloadBytesOut;
				var energyJoules = _energy.EnergyJoules(cpuTime);

				return new RunSummary
				{
					Program = Program,
					Db = AppConfig.Db,
					NetMode = AppConfig.NetMode,
					BatchSize = AppConfig.BatchSize,
					RunLabel = AppConfig.RunLabel,
					Machine = Environment.MachineName,
					ProcessorCount = Environment.ProcessorCount,

					StartedUtc = StartedUtc,
					EndedUtc = DateTime.UtcNow,
					WallClockSeconds = wallSeconds,

					MessageCount = _messageCount,
					MalformedCount = _malformedCount,
					PayloadBytesReceived = _payloadBytesIn,
					PayloadBytesSent = _payloadBytesOut,
					MeanMessageBytes = _messageCount > 0 ? (double)payloadBytes / _messageCount : 0,

					LatencyMeanMs = latencies.Length > 0 ? latencies.Average() : 0,
					LatencyMinMs = latencies.Length > 0 ? latencies[0] : 0,
					LatencyMaxMs = latencies.Length > 0 ? latencies[^1] : 0,
					LatencyP50Ms = Percentile(latencies, 0.50),
					LatencyP95Ms = Percentile(latencies, 0.95),
					LatencyP99Ms = Percentile(latencies, 0.99),
					LatencyStdDevMs = StdDev(latencies),

					ThroughputMbps = wallSeconds > 0 ? payloadBytes * 8.0 / wallSeconds / 1_000_000.0 : 0,
					MessagesPerSecond = wallSeconds > 0 ? _messageCount / wallSeconds : 0,

					CpuSeconds = cpuTime.TotalSeconds,
					CpuPercentOfOneCore = wallSeconds > 0 ? cpuTime.TotalSeconds / wallSeconds * 100.0 : 0,
					CpuPercentOfMachine = wallSeconds > 0
						? cpuTime.TotalSeconds / (wallSeconds * Environment.ProcessorCount) * 100.0
						: 0,
					CpuMillisecondsPerMessage = _messageCount > 0
						? cpuTime.TotalMilliseconds / _messageCount
						: 0,

					WorkingSetDeltaBytes = _process.WorkingSet64 - _workingSetAtStart,
					PeakWorkingSetBytes = _process.PeakWorkingSet64,
					ManagedHeapDeltaBytes = GC.GetTotalMemory(false) - _managedHeapAtStart,
					TotalAllocatedBytes = GC.GetTotalAllocatedBytes(false) - _allocatedAtStart,
					Gen0Collections = GC.CollectionCount(0) - _gen0AtStart,
					Gen1Collections = GC.CollectionCount(1) - _gen1AtStart,
					Gen2Collections = GC.CollectionCount(2) - _gen2AtStart,
					ThreadCount = _process.Threads.Count,

					NicBytesSent = nicSent - _nicSentAtStart,
					NicBytesReceived = nicRecv - _nicRecvAtStart,

					EnergyJoules = energyJoules,
					EnergySource = _energy.SourceDescription,
					EnergyMillijoulesPerMessage = energyJoules.HasValue && _messageCount > 0
						? energyJoules.Value * 1000.0 / _messageCount
						: null,
					AssumedCpuWatts = AppConfig.CpuTdpWatts
				};
			}
		}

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
		/// Machine-wide NIC byte counters.
		///
		/// CAVEAT worth stating in the paper: these count ALL traffic on the host, not just this
		/// process. Treat the delta as an upper bound on the run's network load, and keep the box
		/// otherwise idle if you intend to quote it. PayloadBytes* below are exact.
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
