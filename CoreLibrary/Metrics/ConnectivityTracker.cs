using System.Diagnostics;
using System.Net.Sockets;
using Microsoft.Data.SqlClient;

namespace CoreLibrary.Metrics
{
	/// <summary>
	/// Tracks how long the fog was actually cut off from the CLOUD.
	///
	/// It probes the cloud endpoints themselves - the SQL server and the RabbitMQ broker - not
	/// 8.8.8.8. That matters for two reasons. First, "can I reach Google's DNS?" was never the
	/// question; "can I reach the cloud?" is. Second, the off-net arm of the experiment cuts the
	/// cloud link specifically (a firewall block on those two endpoints, leaving the rest of the
	/// machine's networking alone), and a probe aimed at 8.8.8.8 would cheerfully report "online"
	/// throughout an outage - so the programs would never wait, and the outage would never be
	/// recorded.
	///
	/// The outage duration is accumulated and reported. The old code computed it, printed it, and
	/// threw it away - yet off-net latency is dominated by it, so a result that omits it cannot be
	/// compared across runs or reproduced.
	/// </summary>
	public sealed class ConnectivityTracker
	{
		private const int ProbeTimeoutMs = 3000;

		private readonly object _gate = new();
		private readonly Stopwatch _outage = new();
		private readonly string _sqlHost;
		private readonly int _sqlPort;
		private readonly string _mqHost;
		private readonly int _mqPort;

		private TimeSpan _totalOutage;
		private int _outageCount;

		public ConnectivityTracker()
		{
			(_sqlHost, _sqlPort) = ParseSqlEndpoint(AppConfig.SqlConnectionString);

			var mq = AppConfig.RabbitMq;
			_mqHost = mq.HostName;
			_mqPort = mq.Port;
		}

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
		/// True only when BOTH cloud endpoints answer. Either one being unreachable means this fog
		/// node cannot do its job, which is what "off-net" means here.
		/// </summary>
		public bool IsOnline() => CanReach(_sqlHost, _sqlPort) && CanReach(_mqHost, _mqPort);

		/// <summary>
		/// Blocks until the cloud is reachable, accumulating the outage.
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
				Console.WriteLine($"Cloud unreachable (down for {_outage.Elapsed:hh\\:mm\\:ss}). Retrying...");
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

			Console.WriteLine($"Cloud reachable again after {elapsed:hh\\:mm\\:ss}.");
			return elapsed;
		}

		private static bool CanReach(string host, int port)
		{
			if (string.IsNullOrWhiteSpace(host))
			{
				return true;   // nothing configured to probe
			}

			try
			{
				using var tcp = new TcpClient();
				var connect = tcp.ConnectAsync(host, port);

				return connect.Wait(ProbeTimeoutMs) && tcp.Connected;
			}
			catch
			{
				return false;
			}
		}

		/// <summary>Pulls host and port out of the SQL connection string ("tcp:host,1433").</summary>
		private static (string Host, int Port) ParseSqlEndpoint(string connectionString)
		{
			try
			{
				var source = new SqlConnectionStringBuilder(connectionString).DataSource;

				if (source.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
				{
					source = source[4..];
				}

				var parts = source.Split(',', 2);
				var port = parts.Length > 1 && int.TryParse(parts[1], out var p) ? p : 1433;

				return (parts[0].Trim(), port);
			}
			catch
			{
				return ("", 1433);
			}
		}
	}
}
