using System.Text;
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
			var no = 1;

			Console.WriteLine("################################################################");
			Console.WriteLine("Count---- Number   --               User                      --  Size");
			Console.WriteLine("-----------------------------------------------------------------");

			foreach (var user in users)
			{
				user.Number = GenerateRandomAlphanumericString();

				// UTC, not local time: the consumers subtract this from their own clock to measure
				// latency, and they may well run on another machine or in another timezone.
				user.Sendtime = DateTime.UtcNow;

				// Serialize exactly once. The old code serialized twice with two different
				// Sendtime stamps, so the row stored in SQL and the message put on the queue
				// described the same user with different payloads - and the size it printed was
				// measured against the wrong one of the two.
				var serializedMessage = JsonConvert.SerializeObject(user);
				var size = Encoding.UTF8.GetByteCount(serializedMessage);

				await _dataService.InsertDataAsync(new DataQueuing
				{
					Number = user.Number,
					Info = serializedMessage,
					Size = size
				});

				_rabbitMQService.SendMessage(serializedMessage);

				Console.WriteLine($"{no++} ---- {user.Number}  --               {user.Email}                      --  {size}");
				Console.WriteLine("-----------------------------------------------------------------");
			}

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
