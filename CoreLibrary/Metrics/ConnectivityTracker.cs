using System.Diagnostics;
using System.Net.NetworkInformation;

namespace CoreLibrary.Metrics
{
	/// <summary>
	/// Tracks how long the fog node was actually cut off from the cloud.
	///
	/// The old code computed exactly this ("Internet connection was down for: ...") and then
	/// discarded it. In the off-net arm of the experiment the outage duration is not incidental -
	/// it is very nearly the independent variable, and the off-net latencies (hundreds of seconds)
	/// are dominated by it. Reporting off-net latency without reporting the outage that produced
	/// it makes the numbers impossible to compare across runs, or to reproduce.
	/// </summary>
	public sealed class ConnectivityTracker
	{
		private readonly object _gate = new();
		private readonly Stopwatch _outage = new();

		private TimeSpan _totalOutage;
		private int _outageCount;

		public TimeSpan TotalOutage
		{
			get
			{
				lock (_gate)
				{
					return _outage.IsRunning ? _totalOutage + _outage.Elapsed : _totalOutage;
				}
			}
		}

		public int OutageCount
		{
			get
			{
				lock (_gate)
				{
					return _outageCount;
				}
			}
		}

		public TimeSpan LongestOutage { get; private set; }

		/// <summary>
		/// Blocks until connectivity is available, accumulating the outage.
		/// Returns the duration of this particular outage (Zero if the link was already up).
		/// </summary>
		public async Task<TimeSpan> WaitForConnectivityAsync(
			TimeSpan retryDelay,
			CancellationToken cancellationToken = default)
		{
			if (IsOnline())
			{
				return TimeSpan.Zero;
			}

			lock (_gate)
			{
				_outageCount++;
				_outage.Restart();
			}

			while (!IsOnline() && !cancellationToken.IsCancellationRequested)
			{
				Console.WriteLine($"Cloud unreachable (down for {_outage.Elapsed}). Retrying...");
				await Task.Delay(retryDelay, cancellationToken);
			}

			TimeSpan elapsed;

			lock (_gate)
			{
				_outage.Stop();
				elapsed = _outage.Elapsed;
				_totalOutage += elapsed;

				if (elapsed > LongestOutage)
				{
					LongestOutage = elapsed;
				}
			}

			Console.WriteLine($"Cloud reachable again after {elapsed}.");
			return elapsed;
		}

		public static bool IsOnline()
		{
			try
			{
				using var ping = new Ping();
				return ping.Send("8.8.8.8", 3000).Status == IPStatus.Success;
			}
			catch
			{
				return false;
			}
		}
	}
}
