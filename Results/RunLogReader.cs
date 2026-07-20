using System.Globalization;
using OfficeOpenXml;

namespace Results
{
	/// <summary>
	/// One run log, read back off disk. Keyed by the metric names that
	/// <see cref="CoreLibrary.Metrics.RunSummary.ToRows"/> writes.
	/// </summary>
	public sealed class RunRecord
	{
		private readonly Dictionary<string, string> _values;

		public RunRecord(string filePath, Dictionary<string, string> values)
		{
			FilePath = filePath;
			_values = values;
		}

		public string FilePath { get; }
		public string FileName => Path.GetFileName(FilePath);

		/// <summary>Every metric name this file actually carries.</summary>
		public IEnumerable<string> Metrics => _values.Keys;

		public string Program => Text("Program");
		public string Db => Text("Database");
		public string NetMode => Text("Network mode");
		public int BatchSize => (int)Number("Batch size");

		/// <summary>The experiment cell this run belongs to.</summary>
		public (string Db, string NetMode, int BatchSize) Condition => (Db, NetMode, BatchSize);

		public string Text(string metric) => _values.TryGetValue(metric, out var v) ? v : "";

		/// <summary>Returns NaN when the metric is absent, so gaps stay visible rather than reading as 0.</summary>
		public double Number(string metric)
		{
			if (!_values.TryGetValue(metric, out var raw) || string.IsNullOrWhiteSpace(raw))
			{
				return double.NaN;
			}

			return double.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var d)
				? d
				: double.NaN;
		}

		/// <summary>Latency metrics are stored in ms; the paper's tables are in seconds.</summary>
		public double Seconds(string metric) => Number(metric) / 1000.0;
	}

	public static class RunLogReader
	{
		/// <summary>
		/// Reads every run log in <paramref name="folder"/> that carries a Summary sheet.
		/// Files without one (logs from before the metrics work) are skipped and reported, not
		/// silently dropped - a missing condition should never look like a present one.
		/// </summary>
		public static List<RunRecord> ReadFolder(string folder, out List<string> skipped)
		{
			ExcelPackage.LicenseContext = LicenseContext.NonCommercial;

			var records = new List<RunRecord>();
			skipped = new List<string>();

			var files = Directory
				.EnumerateFiles(folder, "*.xlsx", SearchOption.TopDirectoryOnly)
				.Where(f => !Path.GetFileName(f).StartsWith("~$", StringComparison.Ordinal))  // Excel lock files
				.Where(f => !Path.GetFileName(f).StartsWith("Results_", StringComparison.Ordinal))  // snapshot output
				.Where(f => !Path.GetFileName(f).Equals("Results.xlsx", StringComparison.OrdinalIgnoreCase))  // linked master
				.OrderBy(f => f);

			foreach (var file in files)
			{
				try
				{
					var record = Read(file);

					if (record is null)
					{
						skipped.Add($"{Path.GetFileName(file)} - no Summary sheet");
						continue;
					}

					records.Add(record);
				}
				catch (Exception ex)
				{
					skipped.Add($"{Path.GetFileName(file)} - {ex.Message}");
				}
			}

			return records;
		}

		private static RunRecord? Read(string file)
		{
			using var package = new ExcelPackage(new FileInfo(file));
			var sheet = package.Workbook.Worksheets["Summary"];

			if (sheet?.Dimension is null)
			{
				return null;
			}

			var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

			for (var row = 2; row <= sheet.Dimension.Rows; row++)
			{
				var metric = sheet.Cells[row, 1].Value?.ToString();

				if (string.IsNullOrWhiteSpace(metric) || metric.StartsWith("--", StringComparison.Ordinal))
				{
					continue;  // section header
				}

				var value = sheet.Cells[row, 2].Value;

				values[metric] = value switch
				{
					null => "",
					double d => d.ToString("R", CultureInfo.InvariantCulture),
					_ => value.ToString() ?? ""
				};
			}

			return values.Count > 0 ? new RunRecord(file, values) : null;
		}
	}
}
