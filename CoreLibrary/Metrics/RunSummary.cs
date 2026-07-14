namespace CoreLibrary.Metrics
{
	/// <summary>
	/// The per-run result row: one of these per program, per experiment condition. This is what a
	/// results table in the paper is built from.
	/// </summary>
	public sealed class RunSummary
	{
		// --- Experiment condition (what was varied) ---
		public string Program { get; init; } = "";

		/// <summary>
		/// The producer. Its "latency" is the per-message emit cost (SQL insert + queue publish),
		/// NOT a transit time - the stage labels below reflect that.
		/// </summary>
		public bool IsProducer => Program.Equals("Sending", StringComparison.OrdinalIgnoreCase);

		public string Db { get; init; } = "";
		public string NetMode { get; init; } = "";
		public int BatchSize { get; init; }
		public string RunLabel { get; init; } = "";
		public string Machine { get; init; } = "";
		public int ProcessorCount { get; init; }

		/// <summary>
		/// False when the run was interrupted before finishing. A partial run is still worth
		/// keeping, but it must never be silently compared against a complete one.
		/// </summary>
		public bool Completed { get; init; } = true;

		public string RunStatus => Completed ? "COMPLETE" : "PARTIAL (interrupted)";

		/// <summary>
		/// CPU / memory / power / network sampled periodically through the run, so the resource
		/// cost can be plotted over time instead of only totalled at the end.
		/// </summary>
		public IReadOnlyList<ResourceSample> Timeline { get; init; } = Array.Empty<ResourceSample>();

		// --- Clock ---
		// The datagen and the fog run on DIFFERENT machines, so end-to-end latency carries the
		// difference between their clocks. Each program measures its own offset against a clock
		// both can see (the SQL server) and records it here; the Results analyzer subtracts the
		// difference back out. NaN means the offset is unknown - which is not the same as zero.

		/// <summary>local UTC minus reference UTC. Positive = this machine's clock runs ahead.</summary>
		public double ClockOffsetMs { get; init; } = double.NaN;

		/// <summary>Half the best round-trip: the residual error we cannot resolve.</summary>
		public double ClockUncertaintyMs { get; init; } = double.NaN;

		public string ClockReference { get; init; } = "";

		// --- Wall clock / recovery ---
		public DateTime StartedUtc { get; init; }
		public DateTime EndedUtc { get; init; }
		public double WallClockSeconds { get; init; }

		/// <summary>First to last message: time spent absorbing data, not waiting for it.</summary>
		public double DrainSeconds { get; init; }
		public double DrainRateMessagesPerSecond { get; init; }

		// --- Connectivity (the off-net arm's actual independent variable) ---
		public double OutageSeconds { get; init; }
		public int OutageCount { get; init; }
		public double LongestOutageSeconds { get; init; }

		// --- Volume / integrity ---
		public int MessageCount { get; init; }
		public int ExpectedMessages { get; init; }
		public int UniqueMessages { get; init; }
		public int MalformedCount { get; init; }
		public int DuplicateCount { get; init; }
		public int OutOfOrderCount { get; init; }

		/// <summary>Fraction of what the producer sent that actually arrived, exactly once.</summary>
		public double DeliveryRatioPercent =>
			ExpectedMessages > 0 ? UniqueMessages * 100.0 / ExpectedMessages : 0;

		/// <summary>
		/// Gaps in the observed sequence. A LOWER BOUND: messages lost at the tail of a run leave
		/// no trace, because nothing later arrives to reveal that they were ever sent.
		/// </summary>
		public int LostMessages => Math.Max(0, ExpectedMessages - UniqueMessages);

		public double OutOfOrderPercent =>
			MessageCount > 0 ? OutOfOrderCount * 100.0 / MessageCount : 0;

		public long PayloadBytesSent { get; init; }
		public long PayloadBytesReceived { get; init; }
		public double MeanMessageBytes { get; init; }

		/// <summary>The paper's "byte difference" column, over the whole run.</summary>
		public long ByteDifference => PayloadBytesSent > 0 ? PayloadBytesSent - PayloadBytesReceived : 0;

		// --- Latency: end to end (ms) ---
		public double LatencyMeanMs { get; init; }
		public double LatencyP50Ms { get; init; }
		public double LatencyP95Ms { get; init; }
		public double LatencyP99Ms { get; init; }
		public double LatencyMinMs { get; init; }
		public double LatencyMaxMs { get; init; }
		public double LatencyStdDevMs { get; init; }

		/// <summary>Half-width of the 95% CI on the mean. Report as "mean +/- this".</summary>
		public double LatencyCi95Ms { get; init; }

		/// <summary>Std dev / mean. &gt;1 means the mean is not describing the data well.</summary>
		public double LatencyCoefficientOfVariation =>
			LatencyMeanMs > 0 ? LatencyStdDevMs / LatencyMeanMs : 0;

		// --- Latency: decomposed (buffering path, where the stage timestamps exist) ---

		/// <summary>Producer stamp -> row lands in the cloud DB.</summary>
		public double IngestMeanMs { get; init; }

		/// <summary>
		/// Row sits in the cloud DB until the fog claims it. Computed as DBTime - SourceTime,
		/// BOTH from the SQL server's own clock - so this figure is immune to clock skew between
		/// the producer and the fog node, unlike end-to-end latency.
		/// </summary>
		public double DwellMeanMs { get; init; }
		public double DwellP95Ms { get; init; }

		/// <summary>Fog claims the row -> fog has the data in hand.</summary>
		public double DeliveryMeanMs { get; init; }

		/// <summary>How much of end-to-end latency was just queue residence.</summary>
		public double DwellShareOfLatencyPercent =>
			LatencyMeanMs > 0 ? DwellMeanMs * 100.0 / LatencyMeanMs : 0;

		// --- Jitter ---

		/// <summary>
		/// RFC 3550 smoothed jitter. A difference of differences, so a constant clock offset
		/// between producer and fog cancels out - valid even when absolute latency is not.
		/// </summary>
		public double JitterRfc3550Ms { get; init; }
		public double MeanAbsIpdvMs { get; init; }

		// --- Backlog ---
		public int PeakBacklog { get; init; }
		public int FinalBacklog { get; init; }

		// --- Throughput ---
		public double ThroughputMbps { get; init; }

		/// <summary>Payload per second while actually draining (excludes idle waiting).</summary>
		public double GoodputMbps { get; init; }
		public double MessagesPerSecond { get; init; }

		// --- Computation ---
		public double CpuSeconds { get; init; }
		public double CpuPercentOfOneCore { get; init; }
		public double CpuPercentOfMachine { get; init; }
		public double CpuMillisecondsPerMessage { get; init; }
		public double CpuMillisecondsPerKilobyte { get; init; }
		public double GcPauseMs { get; init; }
		public int ThreadCount { get; init; }

		// --- Memory ---
		public long WorkingSetDeltaBytes { get; init; }
		public long PeakWorkingSetBytes { get; init; }
		public long ManagedHeapDeltaBytes { get; init; }
		public long TotalAllocatedBytes { get; init; }
		public double BytesAllocatedPerMessage { get; init; }
		public int Gen0Collections { get; init; }
		public int Gen1Collections { get; init; }
		public int Gen2Collections { get; init; }

		// --- Network load ---
		public long NicBytesSent { get; init; }
		public long NicBytesReceived { get; init; }

		/// <summary>
		/// Bytes the NIC moved beyond the application payload: TCP/IP, TLS, AMQP or TDS framing,
		/// retransmits - and, since the counters are host-wide, any other traffic on the box.
		/// </summary>
		public long ProtocolOverheadBytes =>
			Math.Max(0, NicBytesReceived - Math.Max(PayloadBytesReceived, PayloadBytesSent));

		public double PayloadEfficiencyPercent =>
			NicBytesReceived > 0
				? Math.Max(PayloadBytesReceived, PayloadBytesSent) * 100.0 / NicBytesReceived
				: 0;

		// --- Energy (check EnergySource before quoting any of these) ---
		public double? EnergyJoules { get; init; }
		public double? AverageWatts { get; init; }
		public double? EnergyMillijoulesPerMessage { get; init; }
		public double? EnergyJoulesPerMegabyte { get; init; }

		/// <summary>Energy efficiency of the transport: Mbps delivered per watt.</summary>
		public double? MbpsPerWatt { get; init; }

		/// <summary>Provenance. Either a measured RAPL counter or an explicitly-flagged model.</summary>
		public string EnergySource { get; init; } = "";
		public double AssumedCpuWatts { get; init; }

		/// <summary>Ordered key/value rows for the Summary sheet of the run log.</summary>
		public IEnumerable<(string Metric, object? Value, string Unit)> ToRows()
		{
			yield return ("-- CONDITION --", null, "");
			yield return ("Run status", RunStatus, "");
			yield return ("Program", Program, "");
			yield return ("Database", Db, "Cloud|Edge");
			yield return ("Network mode", NetMode, "OnNet|OffNet");
			yield return ("Batch size", BatchSize, "messages");
			yield return ("Run label", RunLabel, "");
			yield return ("Machine", Machine, "");
			yield return ("Logical processors", ProcessorCount, "cores");
			yield return ("Started (UTC)", StartedUtc.ToString("O"), "");
			yield return ("Ended (UTC)", EndedUtc.ToString("O"), "");

			yield return ("-- CLOCK --", null, "");
			yield return ("Clock offset vs reference", ClockOffsetMs, "ms");
			yield return ("Clock uncertainty (+/-)", ClockUncertaintyMs, "ms");
			yield return ("Clock reference", ClockReference, "");

			yield return ("-- TIME / RECOVERY --", null, "");
			yield return ("Wall clock", WallClockSeconds, "s");
			yield return ("Drain time (first->last msg)", DrainSeconds, "s");
			yield return ("Drain rate", DrainRateMessagesPerSecond, "msg/s");
			yield return ("Outage total", OutageSeconds, "s");
			yield return ("Outage count", OutageCount, "count");
			yield return ("Longest outage", LongestOutageSeconds, "s");

			yield return ("-- DELIVERY / INTEGRITY --", null, "");
			yield return ("Messages processed", MessageCount, "count");
			yield return ("Expected (highest seq seen)", ExpectedMessages, "count");
			yield return ("Unique messages", UniqueMessages, "count");
			yield return ("Lost messages (lower bound)", LostMessages, "count");
			yield return ("Delivery ratio", DeliveryRatioPercent, "%");
			yield return ("Duplicates", DuplicateCount, "count");
			yield return ("Out of order", OutOfOrderCount, "count");
			yield return ("Out of order rate", OutOfOrderPercent, "%");
			yield return ("Malformed messages", MalformedCount, "count");

			yield return ("-- DATA SIZE --", null, "");
			yield return ("Data sent (payload)", PayloadBytesSent, "B");
			yield return ("Data received (payload)", PayloadBytesReceived, "B");
			yield return ("Byte difference (sent - received)", ByteDifference, "B");
			yield return ("Mean message size", MeanMessageBytes, "B");

			yield return ("-- LATENCY (end to end) --", null, "");
			yield return ("Latency mean", LatencyMeanMs, "ms");
			yield return ("Latency 95% CI (+/-)", LatencyCi95Ms, "ms");
			yield return ("Latency p50 (median)", LatencyP50Ms, "ms");
			yield return ("Latency p95", LatencyP95Ms, "ms");
			yield return ("Latency p99", LatencyP99Ms, "ms");
			yield return ("Latency min", LatencyMinMs, "ms");
			yield return ("Latency max", LatencyMaxMs, "ms");
			yield return ("Latency std dev", LatencyStdDevMs, "ms");
			yield return ("Latency coeff. of variation", LatencyCoefficientOfVariation, "ratio");

			yield return ("-- LATENCY (decomposed) --", null, "");

			if (IsProducer)
			{
				// On the producer the two stages are what it actually does, and "latency" above is
				// the per-message emit cost, not a transit time. Labelled distinctly so the two
				// cannot be confused when the sheets are read side by side.
				yield return ("Emit: cloud SQL insert", IngestMeanMs, "ms");
				yield return ("Emit: queue publish", DeliveryMeanMs, "ms");
			}
			else
			{
				yield return ("Ingest: send -> cloud DB", IngestMeanMs, "ms");
				yield return ("Dwell: in cloud DB (skew-free)", DwellMeanMs, "ms");
				yield return ("Dwell p95", DwellP95Ms, "ms");
				yield return ("Delivery: DB claim -> fog", DeliveryMeanMs, "ms");
				yield return ("Dwell share of latency", DwellShareOfLatencyPercent, "%");
			}

			yield return ("-- JITTER --", null, "");
			yield return ("Jitter (RFC 3550, skew-free)", JitterRfc3550Ms, "ms");
			yield return ("Mean |IPDV|", MeanAbsIpdvMs, "ms");

			yield return ("-- BACKLOG --", null, "");
			yield return ("Peak backlog", PeakBacklog, "messages");
			yield return ("Final backlog", FinalBacklog, "messages");

			yield return ("-- THROUGHPUT --", null, "");
			yield return ("Throughput (wall clock)", ThroughputMbps, "Mbps");
			yield return ("Goodput (while draining)", GoodputMbps, "Mbps");
			yield return ("Message rate", MessagesPerSecond, "msg/s");

			yield return ("-- COMPUTATION --", null, "");
			yield return ("CPU time", CpuSeconds, "s");
			yield return ("CPU utilisation (of 1 core)", CpuPercentOfOneCore, "%");
			yield return ("CPU utilisation (of machine)", CpuPercentOfMachine, "%");
			yield return ("CPU cost per message", CpuMillisecondsPerMessage, "ms/msg");
			yield return ("CPU cost per KB", CpuMillisecondsPerKilobyte, "ms/KB");
			yield return ("GC pause total", GcPauseMs, "ms");
			yield return ("Threads", ThreadCount, "count");

			yield return ("-- MEMORY --", null, "");
			yield return ("Working set delta", WorkingSetDeltaBytes, "B");
			yield return ("Peak working set", PeakWorkingSetBytes, "B");
			yield return ("Managed heap delta", ManagedHeapDeltaBytes, "B");
			yield return ("Total allocated", TotalAllocatedBytes, "B");
			yield return ("Allocated per message", BytesAllocatedPerMessage, "B/msg");
			yield return ("GC collections (gen0)", Gen0Collections, "count");
			yield return ("GC collections (gen1)", Gen1Collections, "count");
			yield return ("GC collections (gen2)", Gen2Collections, "count");

			yield return ("-- NETWORK LOAD --", null, "");
			yield return ("NIC bytes sent (host-wide)", NicBytesSent, "B");
			yield return ("NIC bytes received (host-wide)", NicBytesReceived, "B");
			yield return ("Protocol overhead", ProtocolOverheadBytes, "B");
			yield return ("Payload efficiency", PayloadEfficiencyPercent, "%");

			yield return ("-- ENERGY --", null, "");
			yield return ("Energy", EnergyJoules, "J");
			yield return ("Average power", AverageWatts, "W");
			yield return ("Energy per message", EnergyMillijoulesPerMessage, "mJ/msg");
			yield return ("Energy per MB", EnergyJoulesPerMegabyte, "J/MB");
			yield return ("Efficiency", MbpsPerWatt, "Mbps/W");
			yield return ("Energy source", EnergySource, "");
			yield return ("Assumed CPU power (if estimated)", AssumedCpuWatts, "W");
		}
	}
}
