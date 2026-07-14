using System.Text;
using CoreLibrary;
using CoreLibrary.Metrics;
using CoreLibrary.Models;
using Dapper;
using Newtonsoft.Json;

namespace DataAccessLayer
{
	public interface IDataService
	{
		/// <summary>
		/// Claims and processes one batch of unread rows.
		/// Returns how many rows were processed - 0 means the queue is currently drained.
		/// </summary>
		Task<int> ReadBatchAsync(ExcelRunLog runLog, RunMetrics metrics, int startNo);
	}

	public class DataService : IDataService
	{
		// Claims a batch and marks it read in a single atomic statement, so two buffering
		// instances can't hand out the same row twice.
		private const string ClaimBatchQuery = @"
			WITH CTE AS (
				SELECT TOP (@BatchSize)
					ID,
					Info,
					ISRead,
					DBTime,
					SourceTime
				FROM DataQueuing
				WHERE ISRead = 'False'
				ORDER BY SourceTime
			)
			UPDATE DataQueuing
			SET
				ISRead = 'True',
				DBTime = GETUTCDATE()
			OUTPUT inserted.ID, inserted.Number, inserted.Info, inserted.ISRead,
				   inserted.Size, inserted.SourceTime, inserted.DBTime
			FROM CTE
			WHERE DataQueuing.ID = CTE.ID;";

		private readonly IDbConnectionFactory _dbConnectionFactory;

		public DataService(IDbConnectionFactory dbConnectionFactory)
		{
			_dbConnectionFactory = dbConnectionFactory;
		}

		public async Task<int> ReadBatchAsync(ExcelRunLog runLog, RunMetrics metrics, int startNo)
		{
			using var connection = _dbConnectionFactory.CreateConnection();

			try
			{
				var items = (await connection.QueryAsync<DataQueuing>(
					ClaimBatchQuery, new { BatchSize = AppConfig.BatchSize })).ToList();

				var no = startNo;

				foreach (var item in items)
				{
					var data = JsonConvert.DeserializeObject<Result>(item.Info);

					if (data is null)
					{
						Console.Error.WriteLine($"Row {item.ID} does not contain a valid Result payload; skipping.");
						metrics.RecordMalformed();
						continue;
					}

					// Size as the producer measured it, straight off the row, vs. what actually
					// came back out of the database.
					var sentBytes = item.Size;
					var receivedBytes = Encoding.UTF8.GetByteCount(item.Info);

					// Both ends stamp UTC. See the note in Receive.cs - the previous code compared
					// local clocks and forced the result positive, which masked clock skew.
					var latencyMs = (DateTime.UtcNow - data.Sendtime).TotalMilliseconds;

					Console.WriteLine($"{no++} -- {data.Number} -- {data.Email} -- {sentBytes} -- {receivedBytes} -- {latencyMs:F1}");

					metrics.RecordMessage(sentBytes, receivedBytes, latencyMs);
					runLog.Append(data.Number, data.Email, sentBytes, receivedBytes, latencyMs);
				}

				return items.Count;
			}
			catch (Exception ex)
			{
				// Was silently swallowed with the logging commented out, so a broken query or a
				// dropped connection was indistinguishable from an empty queue.
				Console.Error.WriteLine($"Failed to read batch: {ex.Message}");
				return 0;
			}
		}
	}
}
