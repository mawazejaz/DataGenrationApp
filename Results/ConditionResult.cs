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

		/// <summary>As measured, uncorrected. Carries the datagen-vs-fog clock error.</summary>
		public double BufferingLatencyS => Buffering?.Seconds("Latency mean") ?? double.NaN;
		public double QueuingLatencyS => Queuing?.Seconds("Latency mean") ?? double.NaN;

		/// <summary>
		/// Clock-corrected latency.
		///
		/// The datagen and the fog are different machines. Latency is measured as
		/// (fog clock at arrival) - (datagen clock at send), so the difference between the two
		/// machines' clock errors is added to every measurement:
		///
		///     measured = true + (offset_fog - offset_datagen)
		///
		/// Both offsets were measured against the same reference (the SQL server), so subtracting
		/// their difference recovers the true latency. Returns NaN when either offset is missing -
		/// an unmeasured offset is unknown, not zero, and pretending otherwise is what produced
		/// the original numbers.
		/// </summary>
		public double BufferingLatencyCorrectedS => Correct(Buffering);
		public double QueuingLatencyCorrectedS => Correct(Queuing);

		private double Correct(RunRecord? consumer)
		{
			if (consumer is null || Sending is null)
			{
				return double.NaN;
			}

			var measuredMs = consumer.Number("Latency mean");
			var fogOffset = consumer.Number("Clock offset vs reference");
			var datagenOffset = Sending.Number("Clock offset vs reference");

			if (double.IsNaN(measuredMs) || double.IsNaN(fogOffset) || double.IsNaN(datagenOffset))
			{
				return double.NaN;
			}

			return (measuredMs - (fogOffset - datagenOffset)) / 1000.0;
		}

		/// <summary>
		/// How much clock skew was distorting the measurement, in seconds. This is the correction
		/// itself: offset_fog - offset_datagen.
		/// </summary>
		public double ClockSkewS
		{
			get
			{
				if (Sending is null)
				{
					return double.NaN;
				}

				var consumer = Buffering ?? Queuing;

				if (consumer is null)
				{
					return double.NaN;
				}

				var fogOffset = consumer.Number("Clock offset vs reference");
				var datagenOffset = Sending.Number("Clock offset vs reference");

				return (fogOffset - datagenOffset) / 1000.0;
			}
		}

		/// <summary>
		/// True when the clock error is big enough to matter against the latency being measured.
		/// A 1 s skew is noise against a 500 s off-net latency and is the whole signal against a
		/// 0.5 s on-net one - so the test is relative, not absolute.
		/// </summary>
		public bool SkewIsMaterial
		{
			get
			{
				var skew = Math.Abs(ClockSkewS);

				if (double.IsNaN(skew))
				{
					return false;
				}

				// A NEGATIVE measured latency means a message appeared to arrive before it was
				// sent. That is impossible, and it is the one unambiguous signature of clock skew.
				// It is definitively material - and it is exactly the case the old abs() erased,
				// by flipping the sign and reporting the clock error as though it were delay.
				if (BufferingLatencyS < 0 || QueuingLatencyS < 0)
				{
					return true;
				}

				// Otherwise judge the skew against the size of what is being measured: 1 s of skew
				// is noise against a 500 s off-net latency and is the entire signal against a
				// 0.5 s on-net one.
				var reference = Math.Min(BufferingLatencyCorrectedS, QueuingLatencyCorrectedS);

				if (double.IsNaN(reference) || reference <= 0)
				{
					reference = Math.Min(BufferingLatencyS, QueuingLatencyS);
				}

				return reference > 0 && skew > reference * 0.05;   // >5% of the measurement
			}
		}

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

		/// <summary>
		/// Gain computed from clock-corrected latencies.
		///
		/// Note the asymmetry between the two gain figures. If buffering and queuing ran on the
		/// SAME fog machine, the clock error is a constant added to both, so it cancels out of the
		/// gain in SECONDS - but not out of the gain in PERCENT, because it inflates the L_b in the
		/// denominator. So the percentage is the more skew-sensitive of the two, and it is the one
		/// the paper quotes.
		/// </summary>
		public double LatencyGainCorrectedS => BufferingLatencyCorrectedS - QueuingLatencyCorrectedS;

		public double LatencyGainCorrectedPercent =>
			BufferingLatencyCorrectedS > 0
				? (BufferingLatencyCorrectedS - QueuingLatencyCorrectedS) / BufferingLatencyCorrectedS * 100.0
				: double.NaN;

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
