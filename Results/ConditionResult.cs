namespace Results
{
	/// <summary>
	/// One cell of the experiment grid: a (Db, NetMode, BatchSize) condition, with the buffering
	/// and queuing runs paired up and the derived comparisons calculated.
	///
	/// This is one row of the paper's Table 1.
	/// </summary>
	public sealed class ConditionResult
	{
		public required string Db { get; init; }
		public required string NetMode { get; init; }
		public required int BatchSize { get; init; }

		public RunRecord? Buffering { get; init; }
		public RunRecord? Queuing { get; init; }
		public RunRecord? Sending { get; init; }

		/// <summary>True when a condition is missing one of the two mechanisms it compares.</summary>
		public bool IsIncomplete => Buffering is null || Queuing is null;

		public string MissingWhat => (Buffering, Queuing) switch
		{
			(null, null) => "buffering and queuing",
			(null, _) => "buffering",
			(_, null) => "queuing",
			_ => ""
		};

		// --- Latency (seconds, to match the paper's tables) ---
		public double BufferingLatencyS => Buffering?.Seconds("Latency mean") ?? double.NaN;
		public double QueuingLatencyS => Queuing?.Seconds("Latency mean") ?? double.NaN;

		/// <summary>
		/// Latency gain, L_b - L_q. Paper Eq. (1).
		///
		/// NOTE: this comparison is only meaningful if both mechanisms measured from the SAME
		/// producer timestamp. Run logs written before commit 30c680a did not - the producer
		/// stamped the SQL row before the cloud insert and the queue message after it, so the
		/// insert round-trip landed inside buffering's latency and outside queuing's, inflating
		/// this gain by an amount that has nothing to do with the transports.
		/// </summary>
		public double LatencyGainS => BufferingLatencyS - QueuingLatencyS;

		public double LatencyGainPercent =>
			BufferingLatencyS > 0 ? (BufferingLatencyS - QueuingLatencyS) / BufferingLatencyS * 100.0 : double.NaN;

		// --- Data size (all PER MESSAGE, so they sit consistently beside each other) ---

		/// <summary>Mean bytes the producer emitted per message.</summary>
		public double SentBytesPerMessage => Sending?.Number("Mean message size") ?? double.NaN;

		public double BufferingReceivedBytesPerMessage =>
			Buffering?.Number("Mean message size") ?? double.NaN;

		public double QueuingReceivedBytesPerMessage =>
			Queuing?.Number("Mean message size") ?? double.NaN;

		/// <summary>
		/// Byte difference PER MESSAGE. The run log stores the whole-run total, so it is divided
		/// back down by the message count - a per-run total sitting in a column of per-message
		/// means is how a wrong number ends up in a table.
		/// </summary>
		public double BufferingByteDiffPerMessage => PerMessageDiff(Buffering);
		public double QueuingByteDiffPerMessage => PerMessageDiff(Queuing);

		private static double PerMessageDiff(RunRecord? r)
		{
			if (r is null)
			{
				return double.NaN;
			}

			var total = r.Number("Byte difference (sent - received)");
			var count = r.Number("Messages processed");

			return count > 0 ? total / count : double.NaN;
		}

		// --- Throughput ---
		public double BufferingThroughputMbps => Buffering?.Number("Throughput (wall clock)") ?? double.NaN;
		public double QueuingThroughputMbps => Queuing?.Number("Throughput (wall clock)") ?? double.NaN;

		/// <summary>
		/// Do the two mechanisms' latencies actually differ, or is the gap inside the noise?
		/// Non-overlapping 95% CIs is a conservative "yes". A results table that claims a 51%
		/// improvement should be able to answer this.
		/// </summary>
		public string Separation
		{
			get
			{
				if (Buffering is null || Queuing is null)
				{
					return "n/a";
				}

				var bMean = Buffering.Number("Latency mean");
				var bCi = Buffering.Number("Latency 95% CI (+/-)");
				var qMean = Queuing.Number("Latency mean");
				var qCi = Queuing.Number("Latency 95% CI (+/-)");

				if (double.IsNaN(bMean) || double.IsNaN(qMean) || double.IsNaN(bCi) || double.IsNaN(qCi))
				{
					return "unknown (no CI)";
				}

				// Do [bMean +/- bCi] and [qMean +/- qCi] overlap?
				var overlap = bMean - bCi <= qMean + qCi && qMean - qCi <= bMean + bCi;

				return overlap
					? "OVERLAPPING 95% CIs - difference not established"
					: "separated at 95% CI";
			}
		}

		public static List<ConditionResult> Build(IEnumerable<RunRecord> records)
		{
			return records
				.GroupBy(r => r.Condition)
				.Select(g => new ConditionResult
				{
					Db = g.Key.Db,
					NetMode = g.Key.NetMode,
					BatchSize = g.Key.BatchSize,
					Buffering = Pick(g, "Buffering"),
					Queuing = Pick(g, "Queuing"),
					Sending = Pick(g, "Sending")
				})
				.OrderBy(c => c.Db)
				.ThenByDescending(c => c.NetMode)   // OnNet before OffNet
				.ThenBy(c => c.BatchSize)
				.ToList();
		}

		/// <summary>
		/// Most recent run wins when a condition was run more than once. Repeats are reported
		/// rather than quietly collapsed - see Program.cs.
		/// </summary>
		private static RunRecord? Pick(IEnumerable<RunRecord> group, string program) =>
			group.Where(r => string.Equals(r.Program, program, StringComparison.OrdinalIgnoreCase))
				 .OrderBy(r => r.FileName)
				 .LastOrDefault();
	}
}
