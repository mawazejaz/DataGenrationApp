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
		/// <summary>Every metric emitted by RunSummary, in the order it should appear.</summary>
		private static readonly string[] AllMetrics =
		{
			"Clock offset vs reference", "Clock uncertainty (+/-)", "Clock reference",

			"Wall clock", "Drain time (first->last msg)", "Drain rate",
			"Outage total", "Outage count", "Longest outage",

			"Messages processed", "Expected (highest seq seen)", "Unique messages",
			"Lost messages (lower bound)", "Delivery ratio", "Duplicates", "Out of order",
			"Out of order rate", "Malformed messages",

			"Data sent (payload)", "Data received (payload)", "Byte difference (sent - received)",
			"Mean message size",

			"Latency mean", "Latency 95% CI (+/-)", "Latency p50 (median)", "Latency p95",
			"Latency p99", "Latency min", "Latency max", "Latency std dev",
			"Latency coeff. of variation",

			"Ingest: send -> cloud DB", "Dwell: in cloud DB (skew-free)", "Dwell p95",
			"Delivery: DB claim -> fog", "Dwell share of latency",
			"Emit: cloud SQL insert", "Emit: queue publish",

			"Jitter (RFC 3550, skew-free)", "Mean |IPDV|",

			"Peak backlog", "Final backlog",

			"Throughput (wall clock)", "Goodput (while draining)", "Message rate",

			"CPU time", "CPU utilisation (of 1 core)", "CPU utilisation (of machine)",
			"CPU cost per message", "CPU cost per KB", "GC pause total", "Threads",

			"Working set delta", "Peak working set", "Managed heap delta", "Total allocated",
			"Allocated per message", "GC collections (gen0)", "GC collections (gen1)",
			"GC collections (gen2)",

			"NIC bytes sent (host-wide)", "NIC bytes received (host-wide)", "Protocol overhead",
			"Payload efficiency",

			"Energy", "Average power", "Energy per message", "Energy per MB", "Efficiency",
			"Energy source", "Assumed CPU power (if estimated)"
		};

		public static void Write(
			string outputPath,
			List<ConditionResult> conditions,
			List<RunRecord> records,
			List<string> skipped)
		{
			ExcelPackage.LicenseContext = LicenseContext.NonCommercial;

			using var package = new ExcelPackage();

			WriteTable1(package, conditions);
			WriteAllMetrics(package, conditions);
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
		/// Every metric, for every program, in every condition. One column per run; this is the
		/// sheet to pull any figure from that Table 1 does not carry.
		/// </summary>
		private static void WriteAllMetrics(ExcelPackage package, List<ConditionResult> conditions)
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

			foreach (var metric in AllMetrics)
			{
				sheet.Cells[row, 1].Value = metric;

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
