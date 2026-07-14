using OfficeOpenXml;

namespace CoreLibrary
{
	/// <summary>
	/// Appends one row per processed message to an .xlsx run log.
	///
	/// The workbook is opened once and held for the lifetime of the run; rows are flushed to
	/// disk every <see cref="FlushEvery"/> appends and again on dispose. The previous code
	/// re-opened and re-saved the *entire* workbook for every single message, which made a
	/// 4096-message run quadratic in disk I/O and dominated the measured latency it was
	/// supposed to be recording.
	///
	/// Thread-safe: RabbitMQ delivers on its own dispatch thread.
	/// </summary>
	public sealed class ExcelRunLog : IDisposable
	{
		private const int FlushEvery = 200;

		private readonly object _gate = new();
		private readonly ExcelPackage _package;
		private readonly ExcelWorksheet _worksheet;

		private int _nextRow;
		private int _unflushed;
		private bool _disposed;

		public ExcelRunLog(string filePath)
		{
			ExcelPackage.LicenseContext = LicenseContext.NonCommercial;

			_package = new ExcelPackage(new FileInfo(filePath));
			_worksheet = _package.Workbook.Worksheets["Sheet1"] ?? _package.Workbook.Worksheets.Add("Sheet1");
			_nextRow = (_worksheet.Dimension?.Rows ?? 0) + 1;

			if (_nextRow == 1)
			{
				_worksheet.Cells[1, 1].Value = "Number";
				_worksheet.Cells[1, 2].Value = "Email";
				_worksheet.Cells[1, 3].Value = "Size (Bytes)";
				_worksheet.Cells[1, 4].Value = "Latency (ms)";
				_nextRow = 2;
			}
		}

		public void Append(string number, string email, int sizeBytes, double latencyMs)
		{
			lock (_gate)
			{
				ObjectDisposedException.ThrowIf(_disposed, this);

				_worksheet.Cells[_nextRow, 1].Value = number;
				_worksheet.Cells[_nextRow, 2].Value = email;
				_worksheet.Cells[_nextRow, 3].Value = sizeBytes;
				_worksheet.Cells[_nextRow, 4].Value = latencyMs;
				_nextRow++;

				if (++_unflushed >= FlushEvery)
				{
					FlushCore();
				}
			}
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
