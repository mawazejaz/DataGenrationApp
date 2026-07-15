using System.Diagnostics;
using System.Net;
using CoreLibrary;
using Microsoft.Data.SqlClient;

namespace ExperimentRunner
{
	/// <summary>
	/// Cuts the cloud link for the off-net arm, by adding Windows Firewall rules that block
	/// outbound traffic to the Azure SQL host and the RabbitMQ broker - and nothing else. General
	/// internet on the machine stays up; only the cloud endpoints this experiment depends on go
	/// dark. That is a real disconnection, so timeouts, retries and reconnects are all exercised.
	///
	/// SAFETY. These rules block YOUR OWN access to the database and broker while they are in
	/// place, so leaving one behind would look exactly like a broken machine. Every exit path
	/// removes them: normal completion, an exception, Ctrl+C, and process exit. The rules also
	/// carry a fixed, recognisable name so a stale one can always be found and cleared by hand:
	///
	///     netsh advfirewall firewall delete rule name="EXP_BLOCK_CLOUD"
	///
	/// or run:  dotnet run --project ExperimentRunner -- unblock
	///
	/// Requires an ELEVATED (Administrator) terminal. Without it, netsh refuses and the runner
	/// says so rather than silently producing on-net data labelled off-net.
	/// </summary>
	public sealed class CloudLinkBreaker : IDisposable
	{
		public const string RuleName = "EXP_BLOCK_CLOUD";

		private readonly string[] _ips;
		private bool _blocked;

		private CloudLinkBreaker(string[] ips)
		{
			_ips = ips;

			// Belt and braces: if this process dies in any way while a block is in place, take the
			// rule with it. A machine left unable to reach its own database is not an acceptable
			// failure mode.
			AppDomain.CurrentDomain.ProcessExit += (_, _) => Unblock();
			Console.CancelKeyPress += (_, _) => Unblock();
		}

		public static CloudLinkBreaker Create()
		{
			var hosts = new List<string>();

			try
			{
				var source = new SqlConnectionStringBuilder(AppConfig.SqlConnectionString).DataSource;

				if (source.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
				{
					source = source[4..];
				}

				hosts.Add(source.Split(',')[0].Trim());
			}
			catch
			{
				// no SQL endpoint resolvable
			}

			hosts.Add(AppConfig.RabbitMq.HostName);

			var ips = new List<string>();

			foreach (var host in hosts.Where(h => !string.IsNullOrWhiteSpace(h)))
			{
				if (IPAddress.TryParse(host, out var literal))
				{
					ips.Add(literal.ToString());
					continue;
				}

				try
				{
					foreach (var addr in Dns.GetHostAddresses(host)
											.Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork))
					{
						ips.Add(addr.ToString());
					}
				}
				catch (Exception ex)
				{
					Console.Error.WriteLine($"Could not resolve {host}: {ex.Message}");
				}
			}

			var distinct = ips.Distinct().ToArray();

			if (distinct.Length == 0)
			{
				throw new InvalidOperationException(
					"Could not resolve any cloud endpoint to block. Refusing to run the off-net arm, " +
					"because a failed block would silently produce ON-NET data labelled off-net.");
			}

			Console.WriteLine($"Cloud endpoints to cut: {string.Join(", ", distinct)}");
			return new CloudLinkBreaker(distinct);
		}

		public void Block()
		{
			if (_blocked)
			{
				return;
			}

			Unblock();   // clear any stale rule first

			var ips = string.Join(",", _ips);
			var rc = Netsh($"advfirewall firewall add rule name=\"{RuleName}\" dir=out action=block " +
						   $"remoteip={ips} protocol=any");

			if (rc != 0)
			{
				throw new InvalidOperationException(
					"Failed to add the firewall rule. Run this from an ELEVATED (Administrator) " +
					"terminal. Refusing to continue: without the block, the off-net runs would be " +
					"on-net runs wearing an off-net label.");
			}

			_blocked = true;
			Console.WriteLine($"  [outage] cloud link CUT ({ips})");
		}

		public void Unblock()
		{
			// Always attempt the delete, even if we do not think we blocked - a rule left behind by
			// a previous crashed run must not survive.
			Netsh($"advfirewall firewall delete rule name=\"{RuleName}\"");

			if (_blocked)
			{
				Console.WriteLine("  [outage] cloud link RESTORED");
			}

			_blocked = false;
		}

		/// <summary>Removes any stale rule without needing an instance. For the `unblock` command.</summary>
		public static void ForceUnblock()
		{
			Netsh($"advfirewall firewall delete rule name=\"{RuleName}\"");
			Console.WriteLine($"Removed any '{RuleName}' firewall rule. Cloud link is open.");
		}

		public static bool IsElevated()
		{
			try
			{
				using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
				var principal = new System.Security.Principal.WindowsPrincipal(identity);
				return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
			}
			catch
			{
				return false;
			}
		}

		private static int Netsh(string arguments)
		{
			var psi = new ProcessStartInfo("netsh", arguments)
			{
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				UseShellExecute = false,
				CreateNoWindow = true
			};

			using var p = Process.Start(psi)!;
			p.StandardOutput.ReadToEnd();
			p.StandardError.ReadToEnd();
			p.WaitForExit();

			return p.ExitCode;
		}

		public void Dispose() => Unblock();
	}
}
