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

			// The producer's own cost (CPU, memory, energy, bytes emitted, per-message emit time)
			// was never recorded. It is half of the cloud-to-fog story, so it now collects the same
			// parameter set as the two receivers and writes its own run log.
			var connectivity = new ConnectivityTracker();
			await connectivity.WaitForConnectivityAsync(AppConfig.OfflineRetryDelay);

			// The fog runs on a different machine, so this machine's clock error goes straight into
			// every latency it stamps. Measure it against a clock both machines can see.
			var clock = ClockProbe.MeasureAgainstSqlServer(AppConfig.SqlConnectionString);
			ClockProbe.Report(clock);

			// Each message costs a round trip to Azure, so a 4096-message run takes many minutes.
			// The session makes it interruptible: Ctrl+C writes the summary for whatever was sent
			// so far and marks the run PARTIAL, instead of throwing the whole run away.
			using var session = RunSession.Start(
				"Sending", FileName.SendingFileName(), connectivity, clock);

			var metrics = session.Metrics;
			var runLog = session.Log;

			var no = 1;

			Console.WriteLine("################################################################");
			Console.WriteLine("Count---- Number   --               User                      --  Size");
			Console.WriteLine("-----------------------------------------------------------------");

			var seq = 0;

			foreach (var user in users)
			{
				if (session.Token.IsCancellationRequested)
				{
					Console.WriteLine($"Stopped after {seq} of {users.Count} message(s).");
					break;
				}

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

				// The producer measures its own per-message emit cost, split into the two things
				// it actually does. The SQL insert time is worth watching: in the old code the
				// queue message was timestamped AFTER this await completed while the SQL row was
				// timestamped before it, so precisely this quantity was being added to buffering's
				// measured latency and withheld from queuing's. Now it is a number you can read.
				var emitStart = DateTime.UtcNow;

				await _dataService.InsertDataAsync(new DataQueuing
				{
					Number = user.Number,
					Info = serializedMessage,
					Size = size
				});

				var afterInsert = DateTime.UtcNow;

				_rabbitMQService.SendMessage(serializedMessage, size);

				var emitEnd = DateTime.UtcNow;

				var insertMs = (afterInsert - emitStart).TotalMilliseconds;
				var publishMs = (emitEnd - afterInsert).TotalMilliseconds;

				metrics.Record(new MessageObservation(
					Seq: user.Seq,
					SentBytes: size,
					ReceivedBytes: size,
					SentUtc: emitStart,
					ReceivedUtc: emitEnd,        // "latency" here = total emit cost per message
					IngestMs: insertMs,          // -> cloud SQL insert
					DeliveryMs: publishMs));     // -> RabbitMQ publish

				runLog.Append(user.Number, user.Email, sentBytes: size, receivedBytes: size,
							  latencyMs: (emitEnd - emitStart).TotalMilliseconds);

				Console.WriteLine($"{no++} ---- {user.Number}  --               {user.Email}                      --  {size}");
				Console.WriteLine("-----------------------------------------------------------------");
			}

			session.Finish(completed: !session.Token.IsCancellationRequested);

			return seq;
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
