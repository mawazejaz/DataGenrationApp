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
		Task<int> ReadBatchAsync(ExcelRunLog runLog, RunMetrics metrics, int startNo, ClockOffset? clock);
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

		// Rows still waiting to be picked up - the buffering equivalent of queue depth.
		private const string BacklogQuery =
			"SELECT COUNT(*) FROM DataQueuing WHERE ISRead = 'False';";

		private readonly IDbConnectionFactory _dbConnectionFactory;

		public DataService(IDbConnectionFactory dbConnectionFactory)
		{
			_dbConnectionFactory = dbConnectionFactory;
		}

		public async Task<int> ReadBatchAsync(
			ExcelRunLog runLog, RunMetrics metrics, int startNo, ClockOffset? clock)
		{
			// SourceTime and DBTime come from the SQL SERVER's clock; Sendtime and "now" come from
			// THIS machine's. Those two clocks disagree - measured, not assumed - so the stage
			// timings must be brought into one clock domain before they are subtracted.
			//
			//   offset = local - server   =>   local_equivalent(serverTime) = serverTime + offset
			//
			// Without this, a machine running 730 ms behind the server reports ingest 730 ms too
			// high and delivery 730 ms too low (often negative). Dwell is immune either way, since
			// both of its stamps are the server's.
			var offsetMs = clock?.OffsetMs ?? 0.0;

			using var connection = _dbConnectionFactory.CreateConnection();

			try
			{
				// Sample the backlog before claiming, so peak depth during an outage is visible.
				metrics.RecordBacklog(await connection.ExecuteScalarAsync<int>(BacklogQuery));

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
					var receivedUtc = DateTime.UtcNow;

					// Decompose the end-to-end latency using the timestamps the row already
					// carries. These three existed all along and were never read.
					//
					//   Sendtime --ingest--> SourceTime --dwell--> DBTime --delivery--> now
					//
					// Dwell is the interesting one: it is DBTime - SourceTime, and BOTH come from
					// the SQL server's own clock, so it is immune to any clock skew between the
					// producer and this machine. Where end-to-end latency is only as trustworthy
					// as the two clocks, dwell is trustworthy unconditionally.
					// Server stamps, shifted into this machine's clock domain.
					var sourceLocal = item.SourceTime.AddMilliseconds(offsetMs);
					var dbLocal = item.DBTime.AddMilliseconds(offsetMs);

					var ingestMs = (sourceLocal - data.Sendtime).TotalMilliseconds;
					var dwellMs = (item.DBTime - item.SourceTime).TotalMilliseconds;   // server-only: skew-free
					var deliveryMs = (receivedUtc - dbLocal).TotalMilliseconds;

					// Both ends stamp UTC. See the note in Receive.cs - the previous code compared
					// local clocks and forced the result positive, which masked clock skew.
					var latencyMs = (receivedUtc - data.Sendtime).TotalMilliseconds;

					Console.WriteLine($"{no++} -- {data.Number} -- {data.Email} -- {sentBytes} -- {receivedBytes} -- {latencyMs:F1} (dwell {dwellMs:F1})");

					metrics.Record(new MessageObservation(
						Seq: data.Seq,
						SentBytes: sentBytes,
						ReceivedBytes: receivedBytes,
						SentUtc: data.Sendtime,
						ReceivedUtc: receivedUtc,
						IngestMs: ingestMs,
						DwellMs: dwellMs,
						DeliveryMs: deliveryMs));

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
