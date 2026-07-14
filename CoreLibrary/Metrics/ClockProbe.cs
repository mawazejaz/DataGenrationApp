using System.Diagnostics;
using Microsoft.Data.SqlClient;

namespace CoreLibrary.Metrics
{
	/// <summary>
	/// This machine's clock offset against a shared reference clock, with an uncertainty.
	/// </summary>
	/// <param name="OffsetMs">
	/// local UTC minus reference UTC. Positive = this machine's clock is AHEAD of the reference.
	/// </param>
	/// <param name="UncertaintyMs">Half the round-trip time of the best sample - the residual we cannot resolve.</param>
	public readonly record struct ClockOffset(double OffsetMs, double UncertaintyMs, string Reference)
	{
		public override string ToString() =>
			$"{OffsetMs:+0.0;-0.0;0.0} ms +/- {UncertaintyMs:F1} ms vs {Reference}";
	}

	/// <summary>
	/// Measures this machine's clock offset against the SQL server's clock.
	///
	/// WHY THIS EXISTS. The datagen and the fog run on different machines. Latency is computed as
	/// (fog's clock at arrival) - (datagen's clock at send), so ANY disagreement between the two
	/// clocks is added to every single measurement. Windows' default time service is typically
	/// only good to a second or two, which is the same order as the on-net latencies being
	/// measured. The old code made this invisible twice over: it used local time rather than UTC,
	/// and it took the absolute value of the result, so a negative latency - the one unambiguous
	/// signature of clock skew - was silently flipped positive and reported as data.
	///
	/// The SQL server is a clock BOTH machines can see, so each program measures its own offset
	/// against it. The offsets are recorded in the run logs, and the Results analyzer subtracts
	/// them to recover the true latency:
	///
	///     true_latency = measured_latency - (offset_fog - offset_datagen)
	///
	/// A common offset cancels; only the DIFFERENCE between the two machines' errors matters, and
	/// that difference is now a measured quantity instead of an unknown.
	///
	/// Method is NTP's: timestamp locally either side of the query and keep the sample with the
	/// smallest round trip, since that is the one where the network delay could hide the least.
	/// </summary>
	public static class ClockProbe
	{
		private const string ServerUtcQuery = "SELECT SYSUTCDATETIME();";

		public static ClockOffset? MeasureAgainstSqlServer(string connectionString, int samples = 5)
		{
			ClockOffset? best = null;

			try
			{
				using var connection = new SqlConnection(connectionString);
				connection.Open();

				for (var i = 0; i < samples; i++)
				{
					using var command = new SqlCommand(ServerUtcQuery, connection);

					var sw = Stopwatch.StartNew();
					var before = DateTime.UtcNow;
					var serverUtc = (DateTime)command.ExecuteScalar();
					var after = DateTime.UtcNow;
					sw.Stop();

					var rttMs = (after - before).TotalMilliseconds;

					// The server read its clock at some instant between `before` and `after`.
					// Our best estimate of the local time at that instant is the midpoint.
					var localMid = before.AddMilliseconds(rttMs / 2.0);
					var offsetMs = (localMid - serverUtc).TotalMilliseconds;

					// Smallest round trip wins: it bounds the error most tightly.
					if (best is null || rttMs / 2.0 < best.Value.UncertaintyMs)
					{
						best = new ClockOffset(offsetMs, rttMs / 2.0, "SQL server (SYSUTCDATETIME)");
					}
				}
			}
			catch (Exception ex)
			{
				// No reference clock available. Report nothing rather than assume zero offset -
				// assuming zero is exactly the mistake that produced the original numbers.
				Console.Error.WriteLine($"Clock probe failed, offset unknown: {ex.Message}");
				return null;
			}

			return best;
		}

		/// <summary>
		/// A warning to print at startup when the machines are clearly out of step. Silence is not
		/// reassurance - it only means the offset is small relative to what is being measured.
		/// </summary>
		public static void Report(ClockOffset? offset)
		{
			if (offset is null)
			{
				Console.WriteLine("Clock offset: UNKNOWN (no reference clock reachable).");
				Console.WriteLine("  Latency figures from this run cannot be corrected for skew.");
				return;
			}

			var o = offset.Value;
			Console.WriteLine($"Clock offset: {o}");

			if (Math.Abs(o.OffsetMs) > 100)
			{
				Console.WriteLine($"  WARNING: this machine's clock is {Math.Abs(o.OffsetMs):F0} ms " +
								  $"{(o.OffsetMs > 0 ? "AHEAD of" : "BEHIND")} the reference.");
				Console.WriteLine("  End-to-end latency across machines carries this error until the");
				Console.WriteLine("  Results analyzer subtracts it. Sync the clocks (w32tm /resync)");
				Console.WriteLine("  before a run if you want it small at source.");
			}
		}
	}
}
