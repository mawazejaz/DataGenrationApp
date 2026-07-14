using CoreLibrary;
using CoreLibrary.Models;
using Dapper;

namespace DataAccessLayer
{
	public interface IDataService
	{
		Task<bool> InsertDataAsync(DataQueuing data);
	}

	public class DataService : IDataService
	{
		private const string InsertQuery = @"
			INSERT INTO DataQueuing (Number, Info, ISRead, Size, SourceTime)
			VALUES (@Number, @Info, @ISRead, @Size, @SourceTime);";

		private readonly IDbConnectionFactory _dbConnectionFactory;

		public DataService(IDbConnectionFactory dbConnectionFactory)
		{
			_dbConnectionFactory = dbConnectionFactory;
		}

		public async Task<bool> InsertDataAsync(DataQueuing data)
		{
			// SqlConnection is disposed by the using block, which closes it - the old explicit
			// Close()/finally dance was redundant.
			using var connection = _dbConnectionFactory.CreateConnection();

			try
			{
				var rows = await connection.ExecuteAsync(InsertQuery, new
				{
					data.Number,
					data.Info,
					ISRead = "False",
					data.Size,
					SourceTime = DateTime.UtcNow
				});

				return rows > 0;
			}
			catch (Exception ex)
			{
				Console.Error.WriteLine($"Failed to insert row {data.Number}: {ex.Message}");
				return false;
			}
		}
	}
}
