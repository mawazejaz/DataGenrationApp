using System.Text;
using CoreLibrary;
using CoreLibrary.Metrics;
using CoreLibrary.Models;
using DataAccessLayer;
using Newtonsoft.Json;
using RabbitMQNameSpce;
using RandomUser;

namespace DataGenrationApp
{
	public interface IDBWrapper
	{
		Task<int> Execute(int count);
	}

	public class DBWrapper : IDBWrapper
	{
		private const string Alphanumeric = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

		private readonly IRabbitMQService _rabbitMQService;
		private readonly IUserService _userService;
		private readonly IDataService _dataService;

		public DBWrapper(IRabbitMQService rabbitMQService, IUserService userService, IDataService dataService)
		{
			_rabbitMQService = rabbitMQService;
			_userService = userService;
			_dataService = dataService;
		}

		public async Task<int> Execute(int count = 5000)
		{
			var users = await _userService.GetUsersAsync(count);

			// The producer's own cost (CPU, memory, energy, bytes emitted) was never recorded.
			// It is half of the cloud-to-fog story, so it gets a run log like the consumers do.
			var metrics = new RunMetrics("Sending");
			using var runLog = new ExcelRunLog(FileName.SendingFileName());

			var no = 1;

			Console.WriteLine("################################################################");
			Console.WriteLine("Count---- Number   --               User                      --  Size");
			Console.WriteLine("-----------------------------------------------------------------");

			var seq = 0;

			foreach (var user in users)
			{
				user.Number = GenerateRandomAlphanumericString();

				// Monotonic sequence, so the fog node can detect loss, duplicates and reordering.
				user.Seq = ++seq;

				// UTC, not local time: the consumers subtract this from their own clock to measure
				// latency, and they may well run on another machine or in another timezone.
				user.Sendtime = DateTime.UtcNow;

				// Serialize exactly ONCE, and use the same payload - and therefore the same
				// Sendtime - for both transports.
				//
				// The old code serialized twice and re-stamped Sendtime in between, AFTER awaiting
				// the Azure SQL insert. The SQL row (read by the buffering consumer) carried the
				// earlier stamp and the queue message (read by the queuing consumer) carried the
				// later one, so buffering's measured latency included the cloud insert round-trip
				// and queuing's did not. That difference is not a property of the transports; it
				// was an artefact of where the two timestamps were taken, and it biased the
				// buffering-vs-queuing comparison in favour of queuing.
				var serializedMessage = JsonConvert.SerializeObject(user);
				var size = Encoding.UTF8.GetByteCount(serializedMessage);

				await _dataService.InsertDataAsync(new DataQueuing
				{
					Number = user.Number,
					Info = serializedMessage,
					Size = size
				});

				_rabbitMQService.SendMessage(serializedMessage, size);

				metrics.RecordSent(size);
				runLog.Append(user.Number, user.Email, sentBytes: size, receivedBytes: size, latencyMs: 0);

				Console.WriteLine($"{no++} ---- {user.Number}  --               {user.Email}                      --  {size}");
				Console.WriteLine("-----------------------------------------------------------------");
			}

			var summary = metrics.Snapshot();
			runLog.WriteSummary(summary);
			MetricsConsole.Print(summary);

			return users.Count;
		}

		/// <summary>
		/// Correlation id for a message.
		///
		/// Uses Random.Shared rather than `new Random()`. A fresh Random is seeded from the clock,
		/// so constructing one per call inside this loop meant consecutive calls could land on the
		/// same seed and emit identical "random" ids for different users.
		/// </summary>
		private static string GenerateRandomAlphanumericString(int length = 5)
		{
			return string.Create(length, length, static (span, _) =>
			{
				for (var i = 0; i < span.Length; i++)
				{
					span[i] = Alphanumeric[Random.Shared.Next(Alphanumeric.Length)];
				}
			});
		}
	}
}
