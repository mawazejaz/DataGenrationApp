using CoreLibrary.Metrics;
using OfficeOpenXml;

namespace CoreLibrary
{
	/// <summary>
	/// The run log for one program under one experiment condition.
	///
	/// Produces two sheets:
	///   "Sheet1"  - one row per message (the raw observations).
	///   "Summary" - the per-run performance parameters (latency distribution, throughput,
	///               CPU, memory, network load, energy). This is what a results table is built
	///               from; it is written once, at the end of the run.
	///
	/// The workbook is opened once and flushed every <see cref="FlushEvery"/> rows. The previous
	/// implementation re-opened and re-saved the entire workbook per message, so the logger's own
	/// cost grew with the row count - and therefore with batch size, the independent variable.
	///
	/// Thread-safe: RabbitMQ delivers on its own dispatch thread.
	/// </summary>
	public sealed class ExcelRunLog : IDisposable
	{
		// A run of 4096 messages against Azure takes many minutes, and interrupting one is normal.
		// Flush often enough that an interrupted run still leaves usable data behind: at 25 rows,
		// the worst case is 24 lost observations rather than 199.
		private const int FlushEvery = 25;

		private readonly object _gate = new();
		private readonly ExcelPackage _package;
		private readonly ExcelWorksheet _messages;

		private int _nextRow;
		private int _unflushed;
		private bool _disposed;

		public ExcelRunLog(string filePath)
		{
			ExcelPackage.LicenseContext = LicenseContext.NonCommercial;

			FilePath = filePath;

			_package = new ExcelPackage(new FileInfo(filePath));
			_messages = _package.Workbook.Worksheets["Sheet1"] ?? _package.Workbook.Worksheets.Add("Sheet1");
			_nextRow = (_messages.Dimension?.Rows ?? 0) + 1;

			if (_nextRow == 1)
			{
				WriteHeader();
				_nextRow = 2;
			}

			// Write the file NOW, before a single message arrives. Previously the workbook only
			// reached disk on the first flush, so a run that was interrupted early - or one that
			// received nothing at all - produced no file whatsoever, and looked indistinguishable
			// from never having been started.
			_package.Save();
		}

		public string FilePath { get; }

		private void WriteHeader()
		{
			_messages.Cells[1, 1].Value = "No";
			_messages.Cells[1, 2].Value = "Number";
			_messages.Cells[1, 3].Value = "Email";
			_messages.Cells[1, 4].Value = "Sent (Bytes)";
			_messages.Cells[1, 5].Value = "Received (Bytes)";
			_messages.Cells[1, 6].Value = "Byte Diff";

			// Both units are emitted on purpose. The nanosecond column is what the original code
			// wrote (TimeSpan.Ticks * 100 == nanoseconds), so existing analyses that divide by 1e9
			// to get seconds keep working against new run logs. The millisecond column is the
			// readable one. They are the same measurement, not two measurements.
			_messages.Cells[1, 7].Value = "Latency (ns)";
			_messages.Cells[1, 8].Value = "Latency (ms)";

			_messages.Cells[1, 9].Value = "Received (UTC)";
			_messages.Cells[1, 1, 1, 9].Style.Font.Bold = true;
		}

		/// <param name="sentBytes">Payload size as recorded by the producer. 0 if unknown.</param>
		/// <param name="receivedBytes">Payload size as measured on arrival.</param>
		public void Append(string number, string email, int sentBytes, int receivedBytes, double latencyMs)
		{
			lock (_gate)
			{
				ObjectDisposedException.ThrowIf(_disposed, this);

				var row = _nextRow;

				_messages.Cells[row, 1].Value = row - 1;
				_messages.Cells[row, 2].Value = number;
				_messages.Cells[row, 3].Value = email;
				_messages.Cells[row, 4].Value = sentBytes;
				_messages.Cells[row, 5].Value = receivedBytes;
				_messages.Cells[row, 6].Value = sentBytes > 0 ? sentBytes - receivedBytes : 0;
				_messages.Cells[row, 7].Value = latencyMs * 1_000_000.0;  // ns
				_messages.Cells[row, 8].Value = latencyMs;
				_messages.Cells[row, 9].Value = DateTime.UtcNow.ToString("O");

				_nextRow++;

				if (++_unflushed >= FlushEvery)
				{
					FlushCore();
				}
			}
		}

		/// <summary>
		/// Writes the per-run summary sheet. Call once, at the end of the run.
		/// </summary>
		public void WriteSummary(RunSummary summary)
		{
			lock (_gate)
			{
				ObjectDisposedException.ThrowIf(_disposed, this);

				var sheet = _package.Workbook.Worksheets["Summary"]
							?? _package.Workbook.Worksheets.Add("Summary");

				sheet.Cells[1, 1].Value = "Metric";
				sheet.Cells[1, 2].Value = "Value";
				sheet.Cells[1, 3].Value = "Unit";
				sheet.Cells[1, 1, 1, 3].Style.Font.Bold = true;

				var row = 2;

				foreach (var (metric, value, unit) in summary.ToRows())
				{
					sheet.Cells[row, 1].Value = metric;
					sheet.Cells[row, 2].Value = value;
					sheet.Cells[row, 3].Value = unit;
					row++;
				}

				sheet.Cells[1, 1, row - 1, 3].AutoFitColumns();

				WriteTimeline(summary);

				_unflushed++;
				FlushCore();
			}
		}

		/// <summary>
		/// CPU / memory / power / network sampled through the run, one row per sample.
		///
		/// The Summary sheet gives the totals; this gives the curve. A single total cannot show a
		/// memory leak, a CPU ramp, or throughput collapsing partway through a run - all of which
		/// change what the latency numbers mean.
		/// </summary>
		private void WriteTimeline(RunSummary summary)
		{
			if (summary.Timeline.Count == 0)
			{
				return;
			}

			var sheet = _package.Workbook.Worksheets["Timeline"]
						?? _package.Workbook.Worksheets.Add("Timeline");

			string[] headers =
			{
				"Elapsed (s)", "Messages", "CPU (s)", "CPU % (1 core)",
				"Working set (MB)", "Managed heap (MB)", "Allocated (MB)", "GC gen0",
				"Energy (J)", "Avg power (W)",
				"NIC sent (B)", "NIC recv (B)", "Payload (MB)", "Throughput (Mbps)",
				"Latency mean so far (ms)", "Backlog"
			};

			for (var i = 0; i < headers.Length; i++)
			{
				sheet.Cells[1, i + 1].Value = headers[i];
			}

			sheet.Cells[1, 1, 1, headers.Length].Style.Font.Bold = true;

			var row = 2;

			foreach (var s in summary.Timeline)
			{
				sheet.Cells[row, 1].Value = s.ElapsedSeconds;
				sheet.Cells[row, 2].Value = s.MessagesSoFar;
				sheet.Cells[row, 3].Value = s.CpuSeconds;
				sheet.Cells[row, 4].Value = s.CpuPercentOfOneCore;
				sheet.Cells[row, 5].Value = s.WorkingSetMb;
				sheet.Cells[row, 6].Value = s.ManagedHeapMb;
				sheet.Cells[row, 7].Value = s.AllocatedMb;
				sheet.Cells[row, 8].Value = s.Gen0Collections;
				sheet.Cells[row, 9].Value = s.EnergyJoules;
				sheet.Cells[row, 10].Value = s.AverageWatts;
				sheet.Cells[row, 11].Value = s.NicBytesSent;
				sheet.Cells[row, 12].Value = s.NicBytesReceived;
				sheet.Cells[row, 13].Value = s.PayloadMb;
				sheet.Cells[row, 14].Value = s.ThroughputMbps;
				sheet.Cells[row, 15].Value = s.LatencyMeanMs;
				sheet.Cells[row, 16].Value = s.Backlog;

				sheet.Cells[row, 1, row, headers.Length].Style.Numberformat.Format = "0.###";
				row++;
			}

			sheet.Cells[1, 1, row - 1, headers.Length].AutoFitColumns();
		}

		public void Flush()
		{
			lock (_gate)
			{
				if (!_disposed)
				{
					FlushCore();
				}
			}
		}

		private void FlushCore()
		{
			if (_unflushed == 0)
			{
				return;
			}

			_package.Save();
			_unflushed = 0;
		}

		public void Dispose()
		{
			lock (_gate)
			{
				if (_disposed)
				{
					return;
				}

				FlushCore();
				_package.Dispose();
				_disposed = true;
			}
		}
	}
}
