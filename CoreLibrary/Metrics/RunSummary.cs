namespace CoreLibrary.Metrics
{
	/// <summary>
	/// The per-run result row. One of these per program, per experiment condition - this is what
	/// a results table in the paper is built from.
	/// </summary>
	public sealed class RunSummary
	{
		// --- Experiment condition (what was varied) ---
		public string Program { get; init; } = "";
		public string Db { get; init; } = "";
		public string NetMode { get; init; } = "";
		public int BatchSize { get; init; }
		public string RunLabel { get; init; } = "";
		public string Machine { get; init; } = "";
		public int ProcessorCount { get; init; }

		// --- Wall clock ---
		public DateTime StartedUtc { get; init; }
		public DateTime EndedUtc { get; init; }
		public double WallClockSeconds { get; init; }

		// --- Volume / integrity ---
		public int MessageCount { get; init; }
		public int MalformedCount { get; init; }
		public long PayloadBytesSent { get; init; }
		public long PayloadBytesReceived { get; init; }
		public double MeanMessageBytes { get; init; }

		/// <summary>
		/// Sent minus received, over the whole run. Non-zero means the payload did not survive the
		/// transport byte-for-byte (the paper's "byte difference" column).
		/// </summary>
		public long ByteDifference => PayloadBytesSent > 0 ? PayloadBytesSent - PayloadBytesReceived : 0;

		// --- Latency distribution (ms) ---
		public double LatencyMeanMs { get; init; }
		public double LatencyP50Ms { get; init; }
		public double LatencyP95Ms { get; init; }
		public double LatencyP99Ms { get; init; }
		public double LatencyMinMs { get; init; }
		public double LatencyMaxMs { get; init; }
		public double LatencyStdDevMs { get; init; }

		// --- Throughput ---
		public double ThroughputMbps { get; init; }
		public double MessagesPerSecond { get; init; }

		// --- Computation ---
		public double CpuSeconds { get; init; }
		public double CpuPercentOfOneCore { get; init; }
		public double CpuPercentOfMachine { get; init; }
		public double CpuMillisecondsPerMessage { get; init; }
		public int ThreadCount { get; init; }

		// --- Memory ---
		public long WorkingSetDeltaBytes { get; init; }
		public long PeakWorkingSetBytes { get; init; }
		public long ManagedHeapDeltaBytes { get; init; }
		public long TotalAllocatedBytes { get; init; }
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

		// --- Energy (read EnergySource before quoting these) ---
		public double? EnergyJoules { get; init; }
		public double? EnergyMillijoulesPerMessage { get; init; }

		/// <summary>Provenance. Either a measured RAPL counter or an explicitly-flagged model.</summary>
		public string EnergySource { get; init; } = "";
		public double AssumedCpuWatts { get; init; }

		/// <summary>Ordered key/value rows for the Summary sheet of the run log.</summary>
		public IEnumerable<(string Metric, object? Value, string Unit)> ToRows()
		{
			yield return ("Program", Program, "");
			yield return ("Database", Db, "Cloud|Edge");
			yield return ("Network mode", NetMode, "OnNet|OffNet");
			yield return ("Batch size", BatchSize, "messages");
			yield return ("Run label", RunLabel, "");
			yield return ("Machine", Machine, "");
			yield return ("Logical processors", ProcessorCount, "cores");

			yield return ("Started (UTC)", StartedUtc.ToString("O"), "");
			yield return ("Ended (UTC)", EndedUtc.ToString("O"), "");
			yield return ("Wall clock", WallClockSeconds, "s");

			yield return ("Messages processed", MessageCount, "count");
			yield return ("Malformed messages", MalformedCount, "count");
			yield return ("Data sent (payload)", PayloadBytesSent, "B");
			yield return ("Data received (payload)", PayloadBytesReceived, "B");
			yield return ("Byte difference (sent - received)", ByteDifference, "B");
			yield return ("Mean message size", MeanMessageBytes, "B");

			yield return ("Latency mean", LatencyMeanMs, "ms");
			yield return ("Latency p50 (median)", LatencyP50Ms, "ms");
			yield return ("Latency p95", LatencyP95Ms, "ms");
			yield return ("Latency p99", LatencyP99Ms, "ms");
			yield return ("Latency min", LatencyMinMs, "ms");
			yield return ("Latency max", LatencyMaxMs, "ms");
			yield return ("Latency std dev", LatencyStdDevMs, "ms");

			yield return ("Throughput", ThroughputMbps, "Mbps");
			yield return ("Message rate", MessagesPerSecond, "msg/s");

			yield return ("CPU time", CpuSeconds, "s");
			yield return ("CPU utilisation (of 1 core)", CpuPercentOfOneCore, "%");
			yield return ("CPU utilisation (of machine)", CpuPercentOfMachine, "%");
			yield return ("CPU cost per message", CpuMillisecondsPerMessage, "ms/msg");
			yield return ("Threads", ThreadCount, "count");

			yield return ("Working set delta", WorkingSetDeltaBytes, "B");
			yield return ("Peak working set", PeakWorkingSetBytes, "B");
			yield return ("Managed heap delta", ManagedHeapDeltaBytes, "B");
			yield return ("Total allocated", TotalAllocatedBytes, "B");
			yield return ("GC collections (gen0)", Gen0Collections, "count");
			yield return ("GC collections (gen1)", Gen1Collections, "count");
			yield return ("GC collections (gen2)", Gen2Collections, "count");

			yield return ("NIC bytes sent (host-wide)", NicBytesSent, "B");
			yield return ("NIC bytes received (host-wide)", NicBytesReceived, "B");
			yield return ("Protocol overhead", ProtocolOverheadBytes, "B");
			yield return ("Payload efficiency", PayloadEfficiencyPercent, "%");

			yield return ("Energy", EnergyJoules, "J");
			yield return ("Energy per message", EnergyMillijoulesPerMessage, "mJ/msg");
			yield return ("Energy source", EnergySource, "");
			yield return ("Assumed CPU power (if estimated)", AssumedCpuWatts, "W");
		}
	}
}
