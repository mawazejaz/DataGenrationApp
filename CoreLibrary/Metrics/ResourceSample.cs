namespace CoreLibrary.Metrics
{
	/// <summary>
	/// A periodic snapshot of CPU, memory, power and network DURING a run, so the resource cost can
	/// be plotted against time rather than only totalled at the end.
	///
	/// Sampled every N messages, not every message, on purpose: reading the process counters costs
	/// a syscall, and doing that per message would add measurable overhead to the very latency the
	/// harness exists to measure. Every N keeps the perturbation negligible while still giving a
	/// curve - which is what shows a memory leak, a CPU ramp, or a throughput collapse partway
	/// through a run, none of which a single total can reveal.
	/// </summary>
	public readonly record struct ResourceSample(
		double ElapsedSeconds,
		int MessagesSoFar,
		double CpuSeconds,
		double CpuPercentOfOneCore,
		double WorkingSetMb,
		double ManagedHeapMb,
		double AllocatedMb,
		int Gen0Collections,
		double? EnergyJoules,
		double? AverageWatts,
		long NicBytesSent,
		long NicBytesReceived,
		double PayloadMb,
		double ThroughputMbps,
		double LatencyMeanMs,
		int Backlog);
}
