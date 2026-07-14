using CoreLibrary.Models;
using Newtonsoft.Json;

namespace RandomUser
{
	/// <summary>
	/// Fetches sample users from https://randomuser.me.
	/// </summary>
	public interface IUserService
	{
		Task<List<Result>> GetUsersAsync(int take = 1, CancellationToken cancellationToken = default);
	}

	public class UserService : IUserService
	{
		// One HttpClient for the process. Also replaces WebClient, which is obsolete (SYSLIB0014).
		private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

		public async Task<List<Result>> GetUsersAsync(int take = 1, CancellationToken cancellationToken = default)
		{
			var url = $"https://randomuser.me/api/?results={take}";

			try
			{
				var json = await Http.GetStringAsync(url, cancellationToken);
				var root = JsonConvert.DeserializeObject<Root>(json);

				return root?.Results ?? new List<Result>();
			}
			catch (Exception ex)
			{
				// Previously swallowed silently, which made an API outage look like "no users".
				Console.Error.WriteLine($"Failed to fetch users from {url}: {ex.Message}");
				return new List<Result>();
			}
		}
	}
}
