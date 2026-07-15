using CoreLibrary.Metrics;
using OfficeOpenXml;
using OfficeOpenXml.Style;

namespace Results
{
	/// <summary>
	/// Writes the consolidated results workbook: every run log in the folder, reduced to the
	/// tables the paper actually needs.
	/// </summary>
	public static class ResultsWorkbook
	{
		/// <summary>
		/// Every metric, in RunSummary's own order, derived FROM RunSummary rather than restated
		/// here.
		///
		/// This used to be a hand-written list, which meant every parameter added to RunSummary had
		/// to be remembered in a second place - and anything forgotten silently vanished from the
		/// results workbook while still being collected. Asking RunSummary itself makes that class
		/// of omission impossible.
		///
		/// Both the producer and the consumer shapes are walked, because ToRows() varies by program
		/// (the producer reports emit stages, the consumers report dwell stages).
		/// </summary>
		private static List<(string Metric, bool IsSection)> MetricOrder(IEnumerable<RunRecord> records)
		{
			var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var order = new List<(string, bool)>();

			foreach (var program in new[] { "Buffering", "Sending" })
			{
				var template = new RunSummary { Program = program };

				foreach (var (metric, value, unit) in template.ToRows())
				{
					var isSection = value is null && unit.Length == 0 &&
									metric.StartsWith("--", StringComparison.Ordinal);

					if (seen.Add(metric))
					{
						order.Add((metric, isSection));
					}
				}
			}

			// Anything present in the files but unknown to the current RunSummary - e.g. a log
			// written by an older or newer build. Appended rather than dropped: a metric that was
			// measured should never disappear just because this binary does not recognise it.
			var extras = records
				.SelectMany(r => r.Metrics)
				.Where(m => !seen.Contains(m))
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
				.ToList();

			if (extras.Count > 0)
			{
				order.Add(("-- UNRECOGNISED (from other builds) --", true));
				order.AddRange(extras.Select(m => (m, false)));
			}

			return order;
		}

		public static void Write(
			string outputPath,
			List<ConditionResult> conditions,
			List<RunRecord> records,
			List<string> skipped)
		{
			ExcelPackage.LicenseContext = LicenseContext.NonCommercial;

			using var package = new ExcelPackage();

			// MainResults + RunData first: they are the sheets the paper is built from, and the
			// only ones whose figures are live formulas rather than baked-in constants.
			MainResultsSheets.Write(package, records);

			WriteTable1(package, conditions);
			WriteResources(package, conditions);
			WriteAllMetrics(package, conditions, records);
			WriteRunIndex(package, records, skipped);

			package.SaveAs(new FileInfo(outputPath));
		}

		/// <summary>
		/// The paper's Table 1: batch size vs latency, byte difference, gain and throughput,
		/// grouped by network mode.
		/// </summary>
		private static void WriteTable1(ExcelPackage package, List<ConditionResult> conditions)
		{
			var sheet = package.Workbook.Worksheets.Add("Table1");

			// Every byte column is PER MESSAGE, and receive/diff are split per mechanism - the
			// paper's finding is that the byte delta appears only in queuing, which a single
			// merged "Diff" column cannot express.
			string[] headers =
			{
				"DB", "Net", "Batch Size",
				"Sent (B/msg)",
				"Buf Recv (B/msg)", "Buf Diff (B/msg)",
				"Queue Recv (B/msg)", "Queue Diff (B/msg)",
				"Buf. Lat. (s)", "Queue Lat. (s)", "Gain (s)", "Gain (%)",
				"Clock skew (s)", "Buf. Lat. CORR (s)", "Queue Lat. CORR (s)",
				"Gain CORR (s)", "Gain CORR (%)",
				"Thr. Buf (Mbps)", "Thr. Queue (Mbps)", "Significance"
			};

			for (var i = 0; i < headers.Length; i++)
			{
				sheet.Cells[1, i + 1].Value = headers[i];
			}

			sheet.Cells[1, 1, 1, headers.Length].Style.Font.Bold = true;
			sheet.Cells[1, 1, 1, headers.Length].Style.Fill.PatternType = ExcelFillStyle.Solid;
			sheet.Cells[1, 1, 1, headers.Length].Style.Fill.BackgroundColor.SetColor(
				System.Drawing.Color.LightGray);

			var row = 2;

			foreach (var c in conditions)
			{
				sheet.Cells[row, 1].Value = c.Db;
				sheet.Cells[row, 2].Value = c.NetMode;
				sheet.Cells[row, 3].Value = c.BatchSize;

				if (c.IsIncomplete)
				{
					// A condition missing one of its two mechanisms must not silently render as a
					// row of blanks that reads like a measurement.
					sheet.Cells[row, 4].Value = $"INCOMPLETE - no {c.MissingWhat} run found";
					sheet.Cells[row, 4, row, headers.Length].Style.Font.Color.SetColor(
						System.Drawing.Color.Red);
					row++;
					continue;
				}

				Put(sheet, row, 4, c.SentBytesPerMessage);
				Put(sheet, row, 5, c.BufferingReceivedBytesPerMessage);
				Put(sheet, row, 6, c.BufferingByteDiffPerMessage);
				Put(sheet, row, 7, c.QueuingReceivedBytesPerMessage);
				Put(sheet, row, 8, c.QueuingByteDiffPerMessage);
				Put(sheet, row, 9, c.BufferingLatencyS);
				Put(sheet, row, 10, c.QueuingLatencyS);
				Put(sheet, row, 11, c.LatencyGainS);
				Put(sheet, row, 12, c.LatencyGainPercent);

				Put(sheet, row, 13, c.ClockSkewS);
				Put(sheet, row, 14, c.BufferingLatencyCorrectedS);
				Put(sheet, row, 15, c.QueuingLatencyCorrectedS);
				Put(sheet, row, 16, c.LatencyGainCorrectedS);
				Put(sheet, row, 17, c.LatencyGainCorrectedPercent);

				// Flag the case where the two machines' clocks were far enough apart to matter
				// against the latency being measured. Quoting the uncorrected column then is
				// quoting clock error as though it were transport delay.
				if (c.SkewIsMaterial)
				{
					sheet.Cells[row, 13].Style.Font.Bold = true;
					sheet.Cells[row, 13].Style.Font.Color.SetColor(System.Drawing.Color.Red);
					sheet.Cells[row, 9, row, 12].Style.Font.Color.SetColor(System.Drawing.Color.Gray);
				}

				Put(sheet, row, 18, c.BufferingThroughputMbps);
				Put(sheet, row, 19, c.QueuingThroughputMbps);

				sheet.Cells[row, 20].Value = c.Separation;

				if (c.Separation.StartsWith("OVERLAPPING", StringComparison.Ordinal))
				{
					sheet.Cells[row, 20].Style.Font.Color.SetColor(System.Drawing.Color.DarkOrange);
				}

				sheet.Cells[row, 4, row, 8].Style.Numberformat.Format = "0.00";
				sheet.Cells[row, 9, row, 17].Style.Numberformat.Format = "0.000";
				sheet.Cells[row, 18, row, 19].Style.Numberformat.Format = "0.000";
				row++;
			}

			sheet.Cells[1, 1, Math.Max(1, row - 1), headers.Length].AutoFitColumns();
		}

		/// <summary>
		/// The resource cost of each mechanism: CPU, memory, power and network load, one row per
		/// program per condition.
		///
		/// This is the "what did it cost?" table, as opposed to Table 1's "how fast was it?".
		/// Latency alone cannot answer whether queuing wins because it is genuinely better or
		/// because it burns more CPU and energy to get there.
		/// </summary>
		private static void WriteResources(ExcelPackage package, List<ConditionResult> conditions)
		{
			var sheet = package.Workbook.Worksheets.Add("Resources");

			string[] headers =
			{
				"DB", "Net", "Batch", "Program",
				// CPU
				"CPU (s)", "CPU % (1 core)", "CPU ms/msg", "CPU ms/KB", "GC pause (ms)", "Threads",
				// Memory
				"Working set delta (MB)", "Peak working set (MB)", "Managed heap delta (MB)",
				"Total allocated (MB)", "Alloc/msg (B)", "GC gen0", "GC gen1", "GC gen2",
				// Power
				"Energy (J)", "Avg power (W)", "Energy/msg (mJ)", "Energy/MB (J)", "Mbps per W",
				"Energy source",
				// Network
				"NIC sent (MB)", "NIC recv (MB)", "Payload (MB)", "Protocol overhead (MB)",
				"Payload efficiency (%)", "Throughput (Mbps)", "Goodput (Mbps)"
			};

			for (var i = 0; i < headers.Length; i++)
			{
				sheet.Cells[1, i + 1].Value = headers[i];
			}

			sheet.Cells[1, 1, 1, headers.Length].Style.Font.Bold = true;
			sheet.Cells[1, 1, 1, headers.Length].Style.Fill.PatternType = ExcelFillStyle.Solid;
			sheet.Cells[1, 1, 1, headers.Length].Style.Fill.BackgroundColor.SetColor(
				System.Drawing.Color.LightGray);
			sheet.Cells[1, 1, 1, headers.Length].Style.WrapText = true;

			var row = 2;

			foreach (var c in conditions)
			{
				foreach (var (program, r) in new[]
						 {
							 ("Sending", c.Sending),
							 ("Queuing", c.Queuing),
							 ("Buffering", c.Buffering)
						 })
				{
					sheet.Cells[row, 1].Value = c.Db;
					sheet.Cells[row, 2].Value = c.NetMode;
					sheet.Cells[row, 3].Value = c.BatchSize;
					sheet.Cells[row, 4].Value = program;

					if (r is null)
					{
						sheet.Cells[row, 5].Value = "no run";
						sheet.Cells[row, 5].Style.Font.Color.SetColor(System.Drawing.Color.Red);
						row++;
						continue;
					}

					// CPU
					Put(sheet, row, 5, r.Number("CPU time"));
					Put(sheet, row, 6, r.Number("CPU utilisation (of 1 core)"));
					Put(sheet, row, 7, r.Number("CPU cost per message"));
					Put(sheet, row, 8, r.Number("CPU cost per KB"));
					Put(sheet, row, 9, r.Number("GC pause total"));
					Put(sheet, row, 10, r.Number("Threads"));

					// Memory - reported in MB; bytes are unreadable at this scale.
					Put(sheet, row, 11, Mb(r.Number("Working set delta")));
					Put(sheet, row, 12, Mb(r.Number("Peak working set")));
					Put(sheet, row, 13, Mb(r.Number("Managed heap delta")));
					Put(sheet, row, 14, Mb(r.Number("Total allocated")));
					Put(sheet, row, 15, r.Number("Allocated per message"));
					Put(sheet, row, 16, r.Number("GC collections (gen0)"));
					Put(sheet, row, 17, r.Number("GC collections (gen1)"));
					Put(sheet, row, 18, r.Number("GC collections (gen2)"));

					// Power
					Put(sheet, row, 19, r.Number("Energy"));
					Put(sheet, row, 20, r.Number("Average power"));
					Put(sheet, row, 21, r.Number("Energy per message"));
					Put(sheet, row, 22, r.Number("Energy per MB"));
					Put(sheet, row, 23, r.Number("Efficiency"));

					// Provenance travels WITH the number, in the same row. An energy figure that is
					// a CPU-time x TDP model must never be read as measured power, and the only
					// reliable way to prevent that is to make the caveat impossible to miss.
					var source = r.Text("Energy source");
					sheet.Cells[row, 24].Value = source;

					if (source.StartsWith("ESTIMATE", StringComparison.OrdinalIgnoreCase))
					{
						sheet.Cells[row, 19, row, 24].Style.Font.Color.SetColor(
							System.Drawing.Color.DarkOrange);
						sheet.Cells[row, 19, row, 24].Style.Font.Italic = true;
					}

					// Network
					Put(sheet, row, 25, Mb(r.Number("NIC bytes sent (host-wide)")));
					Put(sheet, row, 26, Mb(r.Number("NIC bytes received (host-wide)")));
					Put(sheet, row, 27, Mb(Math.Max(r.Number("Data received (payload)"),
												   r.Number("Data sent (payload)"))));
					Put(sheet, row, 28, Mb(r.Number("Protocol overhead")));
					Put(sheet, row, 29, r.Number("Payload efficiency"));
					Put(sheet, row, 30, r.Number("Throughput (wall clock)"));
					Put(sheet, row, 31, r.Number("Goodput (while draining)"));

					sheet.Cells[row, 5, row, 31].Style.Numberformat.Format = "0.###";
					row++;
				}
			}

			sheet.Cells[1, 1, Math.Max(1, row - 1), headers.Length].AutoFitColumns();
			sheet.View.FreezePanes(2, 5);

			// The two caveats that decide whether these columns can be quoted at all.
			row++;
			sheet.Cells[row, 1].Value =
				"POWER: rows in orange are a MODEL (CPU-time x assumed TDP), not a measurement. " +
				"Only rows whose Energy source says MEASURED come from the CPU's own RAPL counter.";
			sheet.Cells[row, 1].Style.Font.Italic = true;
			sheet.Cells[row, 1].Style.Font.Color.SetColor(System.Drawing.Color.DarkOrange);
			row++;
			sheet.Cells[row, 1].Value =
				"NETWORK: NIC counters are HOST-WIDE, not per-process - they bound this run's " +
				"network load rather than isolate it. Keep the machine otherwise idle if you quote " +
				"them. The Payload columns are exact.";
			sheet.Cells[row, 1].Style.Font.Italic = true;
		}

		private static double Mb(double bytes) =>
			double.IsNaN(bytes) ? double.NaN : bytes / 1_048_576.0;

		/// <summary>
		/// Every metric, for every program, in every condition. One column per run; this is the
		/// sheet to pull any figure from that Table 1 does not carry.
		/// </summary>
		private static void WriteAllMetrics(
			ExcelPackage package, List<ConditionResult> conditions, List<RunRecord> records)
		{
			var sheet = package.Workbook.Worksheets.Add("AllMetrics");

			// Header: three columns per condition (Sending / Queuing / Buffering).
			sheet.Cells[1, 1].Value = "Metric";
			sheet.Cells[2, 1].Value = "";

			var col = 2;
			var columns = new List<(int Col, RunRecord? Record)>();

			foreach (var c in conditions)
			{
				foreach (var (program, record) in new[]
						 {
							 ("Sending", c.Sending),
							 ("Queuing", c.Queuing),
							 ("Buffering", c.Buffering)
						 })
				{
					sheet.Cells[1, col].Value = $"{c.Db}/{c.NetMode}/{c.BatchSize}";
					sheet.Cells[2, col].Value = program;
					columns.Add((col, record));
					col++;
				}
			}

			sheet.Cells[1, 1, 2, Math.Max(1, col - 1)].Style.Font.Bold = true;

			var row = 3;

			foreach (var (metric, isSection) in MetricOrder(records))
			{
				sheet.Cells[row, 1].Value = metric;

				if (isSection)
				{
					sheet.Cells[row, 1, row, Math.Max(1, col - 1)].Style.Font.Bold = true;
					sheet.Cells[row, 1, row, Math.Max(1, col - 1)].Style.Fill.PatternType =
						ExcelFillStyle.Solid;
					sheet.Cells[row, 1, row, Math.Max(1, col - 1)].Style.Fill.BackgroundColor
						.SetColor(System.Drawing.Color.Gainsboro);
					row++;
					continue;
				}

				foreach (var (c, record) in columns)
				{
					if (record is null)
					{
						sheet.Cells[row, c].Value = "-";
						continue;
					}

					var text = record.Text(metric);

					if (string.IsNullOrEmpty(text))
					{
						// Metric genuinely not applicable to this program (e.g. dwell on the
						// producer). Left blank rather than zero - a zero would be a claim.
						sheet.Cells[row, c].Value = "";
						continue;
					}

					var number = record.Number(metric);

					if (double.IsNaN(number))
					{
						sheet.Cells[row, c].Value = text;         // e.g. the Energy source string
					}
					else
					{
						sheet.Cells[row, c].Value = number;
						sheet.Cells[row, c].Style.Numberformat.Format = "0.###";
					}
				}

				row++;
			}

			sheet.Cells[1, 1, row - 1, Math.Max(1, col - 1)].AutoFitColumns();
			sheet.View.FreezePanes(3, 2);
		}

		/// <summary>What was read, and what was not. Skipped files are stated, never swallowed.</summary>
		private static void WriteRunIndex(
			ExcelPackage package, List<RunRecord> records, List<string> skipped)
		{
			var sheet = package.Workbook.Worksheets.Add("Runs");

			sheet.Cells[1, 1].Value = "File";
			sheet.Cells[1, 2].Value = "Program";
			sheet.Cells[1, 3].Value = "DB";
			sheet.Cells[1, 4].Value = "Net";
			sheet.Cells[1, 5].Value = "Batch";
			sheet.Cells[1, 6].Value = "Machine";
			sheet.Cells[1, 7].Value = "Started (UTC)";
			sheet.Cells[1, 8].Value = "Messages";
			sheet.Cells[1, 1, 1, 8].Style.Font.Bold = true;

			var row = 2;

			foreach (var r in records)
			{
				sheet.Cells[row, 1].Value = r.FileName;
				sheet.Cells[row, 2].Value = r.Program;
				sheet.Cells[row, 3].Value = r.Db;
				sheet.Cells[row, 4].Value = r.NetMode;
				sheet.Cells[row, 5].Value = r.BatchSize;
				sheet.Cells[row, 6].Value = r.Text("Machine");
				sheet.Cells[row, 7].Value = r.Text("Started (UTC)");
				sheet.Cells[row, 8].Value = r.Number("Messages processed");
				row++;
			}

			if (skipped.Count > 0)
			{
				row++;
				sheet.Cells[row, 1].Value = "SKIPPED FILES";
				sheet.Cells[row, 1].Style.Font.Bold = true;
				sheet.Cells[row, 1].Style.Font.Color.SetColor(System.Drawing.Color.Red);
				row++;

				foreach (var s in skipped)
				{
					sheet.Cells[row++, 1].Value = s;
				}
			}

			sheet.Cells[1, 1, Math.Max(1, row - 1), 8].AutoFitColumns();
		}

		private static void Put(ExcelWorksheet sheet, int row, int col, double value)
		{
			if (double.IsNaN(value))
			{
				sheet.Cells[row, col].Value = "n/a";
			}
			else
			{
				sheet.Cells[row, col].Value = value;
			}
		}
	}
}
