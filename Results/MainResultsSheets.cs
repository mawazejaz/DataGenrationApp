using OfficeOpenXml;
using OfficeOpenXml.Style;

namespace Results
{
	/// <summary>
	/// Writes the two sheets the paper is actually built from:
	///
	///   RunData     - one row per run log, every metric, as VALUES. The raw table.
	///   MainResults - one row per (NetMode x BatchSize) cell, as LIVE EXCEL FORMULAS that read
	///                 RunData and aggregate the repetitions.
	///
	/// The aggregation is deliberately left as formulas rather than baked-in numbers. Anyone -
	/// a co-author, a reviewer, you in six months - can click a cell and see exactly how a figure
	/// was produced, change the aggregation, or add a run and watch every result update. A results
	/// table of opaque constants asks to be trusted; one made of formulas can be checked.
	/// </summary>
	public static class MainResultsSheets
	{
		/// <summary>RunData columns, in fixed order. MainResults' formulas depend on this order.</summary>
		private static readonly (string Header, Func<RunRecord, object?> Value)[] Columns =
		{
			("NetMode",          r => r.NetMode),
			("BatchSize",        r => r.BatchSize),
			("Program",          r => r.Program),
			("Rep",              r => RepOf(r)),
			("RunStatus",        r => r.Text("Run status")),
			("Messages",         r => r.Number("Messages processed")),

			("LatencyMean_ms",   r => r.Number("Latency mean")),
			("LatencyP50_ms",    r => r.Number("Latency p50 (median)")),
			("LatencyP95_ms",    r => r.Number("Latency p95")),
			("LatencyP99_ms",    r => r.Number("Latency p99")),
			("LatencySD_ms",     r => r.Number("Latency std dev")),
			("LatencyCI95_ms",   r => r.Number("Latency 95% CI (+/-)")),
			("Jitter_ms",        r => r.Number("Jitter (RFC 3550, skew-free)")),
			("Dwell_ms",         r => r.Number("Dwell: in cloud DB (skew-free)")),

			("Throughput_Mbps",  r => r.Number("Throughput (wall clock)")),
			("Goodput_Mbps",     r => r.Number("Goodput (while draining)")),
			("MsgPerSec",        r => r.Number("Message rate")),

			("SentBytes",        r => r.Number("Data sent (payload)")),
			("RecvBytes",        r => r.Number("Data received (payload)")),
			("ByteDiff",         r => r.Number("Byte difference (sent - received)")),
			("MeanMsgBytes",     r => r.Number("Mean message size")),

			("CPU_s",            r => r.Number("CPU time")),
			("CPU_ms_per_msg",   r => r.Number("CPU cost per message")),
			("CPU_pct_core",     r => r.Number("CPU utilisation (of 1 core)")),
			("GCPause_ms",       r => r.Number("GC pause total")),

			("PeakWS_B",         r => r.Number("Peak working set")),
			("WSDelta_B",        r => r.Number("Working set delta")),
			("Alloc_B_per_msg",  r => r.Number("Allocated per message")),

			("Energy_J",         r => r.Number("Energy")),
			("Energy_mJ_per_msg",r => r.Number("Energy per message")),
			("AvgPower_W",       r => r.Number("Average power")),
			("EnergySource",     r => r.Text("Energy source")),

			("NIC_sent_B",       r => r.Number("NIC bytes sent (host-wide)")),
			("NIC_recv_B",       r => r.Number("NIC bytes received (host-wide)")),
			("PayloadEff_pct",   r => r.Number("Payload efficiency")),

			("Lost",             r => r.Number("Lost messages (lower bound)")),
			("Duplicates",       r => r.Number("Duplicates")),
			("OutOfOrder",       r => r.Number("Out of order")),
			("DeliveryRatio_pct",r => r.Number("Delivery ratio")),

			("Outage_s",         r => r.Number("Outage total")),
			("PeakBacklog",      r => r.Number("Peak backlog")),
			("Drain_s",          r => r.Number("Drain time (first->last msg)")),
			("ClockOffset_ms",   r => r.Number("Clock offset vs reference")),
			("File",             r => r.FileName)
		};

		private const string Data = "RunData";

		public static void Write(ExcelPackage package, List<RunRecord> records)
		{
			WriteRunData(package, records);
			WriteMainResults(package, records);
		}

		private static void WriteRunData(ExcelPackage package, List<RunRecord> records)
		{
			var sheet = package.Workbook.Worksheets.Add(Data);

			for (var i = 0; i < Columns.Length; i++)
			{
				sheet.Cells[1, i + 1].Value = Columns[i].Header;
			}

			sheet.Cells[1, 1, 1, Columns.Length].Style.Font.Bold = true;
			sheet.Cells[1, 1, 1, Columns.Length].Style.Fill.PatternType = ExcelFillStyle.Solid;
			sheet.Cells[1, 1, 1, Columns.Length].Style.Fill.BackgroundColor
				.SetColor(System.Drawing.Color.LightGray);

			var row = 2;

			foreach (var r in records.OrderBy(r => r.NetMode)
									 .ThenBy(r => r.BatchSize)
									 .ThenBy(r => r.Program)
									 .ThenBy(RepOf))
			{
				for (var i = 0; i < Columns.Length; i++)
				{
					var v = Columns[i].Value(r);

					// NaN would poison every AVERAGEIFS downstream. A missing metric is left BLANK,
					// which Excel's statistical functions ignore - as they should: absent is not zero.
					if (v is double d && double.IsNaN(d))
					{
						continue;
					}

					sheet.Cells[row, i + 1].Value = v;
				}

				// A partial run is still written, but tinted, so it is visible at a glance that it
				// is in the pool. Its RunStatus column is what the formulas filter on.
				if (!r.Text("Run status").StartsWith("COMPLETE", StringComparison.OrdinalIgnoreCase))
				{
					sheet.Cells[row, 1, row, Columns.Length].Style.Font.Color
						.SetColor(System.Drawing.Color.DarkOrange);
				}

				row++;
			}

			sheet.View.FreezePanes(2, 1);
			sheet.Cells[1, 1, row - 1, Columns.Length].AutoFitColumns();
		}

		private static void WriteMainResults(ExcelPackage package, List<RunRecord> records)
		{
			var sheet = package.Workbook.Worksheets.Add("MainResults");
			var lastRow = records.Count + 1;

			var cells = records
				.Select(r => (r.NetMode, r.BatchSize))
				.Distinct()
				.OrderByDescending(c => c.NetMode)   // OnNet before OffNet
				.ThenBy(c => c.BatchSize)
				.ToList();

			string[] headers =
			{
				"Net", "Batch", "Reps",
				"Buf Lat (s)", "Buf SD (s)", "Buf CI95 (s)",
				"Queue Lat (s)", "Queue SD (s)", "Queue CI95 (s)",
				"Gain (s)", "Gain (%)", "Significant?",
				"Buf Thr (Mbps)", "Queue Thr (Mbps)",
				"Buf p95 (s)", "Queue p95 (s)",
				"Buf Jitter (ms)", "Queue Jitter (ms)",
				"Buf CPU/msg (ms)", "Queue CPU/msg (ms)",
				"Buf PeakWS (MB)", "Queue PeakWS (MB)",
				"Buf Energy/msg (mJ)", "Queue Energy/msg (mJ)",
				"Buf Lost", "Queue Lost",
				"Byte Diff/msg (B)",
				"Outage (s)"
			};

			for (var i = 0; i < headers.Length; i++)
			{
				sheet.Cells[1, i + 1].Value = headers[i];
			}

			sheet.Cells[1, 1, 1, headers.Length].Style.Font.Bold = true;
			sheet.Cells[1, 1, 1, headers.Length].Style.Fill.PatternType = ExcelFillStyle.Solid;
			sheet.Cells[1, 1, 1, headers.Length].Style.Fill.BackgroundColor
				.SetColor(System.Drawing.Color.LightGray);
			sheet.Cells[1, 1, 1, headers.Length].Style.WrapText = true;

			var row = 2;

			foreach (var (netMode, batch) in cells)
			{
				sheet.Cells[row, 1].Value = netMode;
				sheet.Cells[row, 2].Value = batch;

				var net = $"$A{row}";
				var bat = $"$B{row}";

				// Every figure below is a FORMULA over RunData, filtered to this cell, this program,
				// and RunStatus=COMPLETE - so a partial run sitting in RunData never silently enters
				// an average.
				sheet.Cells[row, 3].Formula = CountIfs(lastRow, net, bat, "Buffering");

				// Latency, ms -> s.
				sheet.Cells[row, 4].Formula = $"{AvgIfs(lastRow, net, bat, "Buffering", "LatencyMean_ms")}/1000";
				sheet.Cells[row, 5].Formula = $"{StdevIfs(lastRow, net, bat, "Buffering", "LatencyMean_ms")}/1000";
				sheet.Cells[row, 6].Formula = $"IF(C{row}>1,1.96*E{row}/SQRT(C{row}),0)";

				sheet.Cells[row, 7].Formula = $"{AvgIfs(lastRow, net, bat, "Queuing", "LatencyMean_ms")}/1000";
				sheet.Cells[row, 8].Formula = $"{StdevIfs(lastRow, net, bat, "Queuing", "LatencyMean_ms")}/1000";
				sheet.Cells[row, 9].Formula = $"IF(C{row}>1,1.96*H{row}/SQRT(C{row}),0)";

				// Latency gain - the paper's Eq. (1).
				sheet.Cells[row, 10].Formula = $"D{row}-G{row}";
				sheet.Cells[row, 11].Formula = $"IF(D{row}>0,(D{row}-G{row})/D{row}*100,\"\")";

				// Do the two mechanisms' confidence intervals overlap? If they do, the gain in the
				// column to the left is not distinguishable from noise, and saying so here is much
				// harder to ignore than a footnote.
				sheet.Cells[row, 12].Formula =
					$"IF(OR(C{row}<2,D{row}=0),\"too few reps\"," +
					$"IF(AND(D{row}-F{row}<=G{row}+I{row},G{row}-I{row}<=D{row}+F{row}),\"NO - CIs overlap\",\"yes\"))";

				sheet.Cells[row, 13].Formula = AvgIfs(lastRow, net, bat, "Buffering", "Throughput_Mbps");
				sheet.Cells[row, 14].Formula = AvgIfs(lastRow, net, bat, "Queuing", "Throughput_Mbps");

				sheet.Cells[row, 15].Formula = $"{AvgIfs(lastRow, net, bat, "Buffering", "LatencyP95_ms")}/1000";
				sheet.Cells[row, 16].Formula = $"{AvgIfs(lastRow, net, bat, "Queuing", "LatencyP95_ms")}/1000";

				sheet.Cells[row, 17].Formula = AvgIfs(lastRow, net, bat, "Buffering", "Jitter_ms");
				sheet.Cells[row, 18].Formula = AvgIfs(lastRow, net, bat, "Queuing", "Jitter_ms");

				sheet.Cells[row, 19].Formula = AvgIfs(lastRow, net, bat, "Buffering", "CPU_ms_per_msg");
				sheet.Cells[row, 20].Formula = AvgIfs(lastRow, net, bat, "Queuing", "CPU_ms_per_msg");

				sheet.Cells[row, 21].Formula = $"{AvgIfs(lastRow, net, bat, "Buffering", "PeakWS_B")}/1048576";
				sheet.Cells[row, 22].Formula = $"{AvgIfs(lastRow, net, bat, "Queuing", "PeakWS_B")}/1048576";

				sheet.Cells[row, 23].Formula = AvgIfs(lastRow, net, bat, "Buffering", "Energy_mJ_per_msg");
				sheet.Cells[row, 24].Formula = AvgIfs(lastRow, net, bat, "Queuing", "Energy_mJ_per_msg");

				sheet.Cells[row, 25].Formula = AvgIfs(lastRow, net, bat, "Buffering", "Lost");
				sheet.Cells[row, 26].Formula = AvgIfs(lastRow, net, bat, "Queuing", "Lost");

				// Byte difference per message, from the queuing path (where it appears).
				sheet.Cells[row, 27].Formula =
					$"IFERROR({AvgIfs(lastRow, net, bat, "Queuing", "ByteDiff")}/" +
					$"{AvgIfs(lastRow, net, bat, "Queuing", "Messages")},\"\")";

				sheet.Cells[row, 28].Formula = AvgIfs(lastRow, net, bat, "Buffering", "Outage_s");

				sheet.Cells[row, 4, row, 11].Style.Numberformat.Format = "0.000";
				sheet.Cells[row, 13, row, 28].Style.Numberformat.Format = "0.###";
				row++;
			}

			sheet.View.FreezePanes(2, 3);
			sheet.Cells[1, 1, row - 1, headers.Length].AutoFitColumns();

			row++;
			sheet.Cells[row, 1].Value =
				"Every number on this sheet is a LIVE FORMULA over the RunData sheet - click a cell to see it. " +
				"Add or re-run experiments, refresh RunData, and every result here updates.";
			sheet.Cells[row, 1].Style.Font.Italic = true;
			row++;
			sheet.Cells[row, 1].Value =
				"Only runs with RunStatus=COMPLETE are averaged; PARTIAL (interrupted) runs are kept in " +
				"RunData, tinted orange, but excluded from every figure here.";
			sheet.Cells[row, 1].Style.Font.Italic = true;
			row++;
			sheet.Cells[row, 1].Value =
				"\"Significant?\" compares the two mechanisms' 95% confidence intervals. If it says " +
				"\"NO - CIs overlap\", the Gain to its left is not distinguishable from noise.";
			sheet.Cells[row, 1].Style.Font.Italic = true;
			sheet.Cells[row, 1].Style.Font.Color.SetColor(System.Drawing.Color.DarkOrange);
		}

		// --- formula builders -------------------------------------------------------------

		private static string Col(string header)
		{
			var index = Array.FindIndex(Columns, c => c.Header == header);

			if (index < 0)
			{
				throw new ArgumentException($"Unknown RunData column '{header}'");
			}

			return Letter(index + 1);
		}

		private static string Letter(int column)
		{
			var name = "";

			while (column > 0)
			{
				var m = (column - 1) % 26;
				name = (char)('A' + m) + name;
				column = (column - m - 1) / 26;
			}

			return name;
		}

		/// <summary>The filter shared by every aggregate: this cell, this program, completed only.</summary>
		private static string Criteria(int lastRow, string net, string batch, string program) =>
			$"{Data}!${Col("NetMode")}$2:${Col("NetMode")}${lastRow},{net}," +
			$"{Data}!${Col("BatchSize")}$2:${Col("BatchSize")}${lastRow},{batch}," +
			$"{Data}!${Col("Program")}$2:${Col("Program")}${lastRow},\"{program}\"," +
			$"{Data}!${Col("RunStatus")}$2:${Col("RunStatus")}${lastRow},\"COMPLETE*\"";

		private static string CountIfs(int lastRow, string net, string batch, string program) =>
			$"COUNTIFS({Criteria(lastRow, net, batch, program)})";

		private static string AvgIfs(int lastRow, string net, string batch, string program, string metric)
		{
			var range = $"{Data}!${Col(metric)}$2:${Col(metric)}${lastRow}";
			return $"IFERROR(AVERAGEIFS({range},{Criteria(lastRow, net, batch, program)}),\"\")";
		}

		/// <summary>
		/// Sample standard deviation across the repetitions of one cell.
		///
		/// Excel has no STDEVIFS, and the array-formula version needs Ctrl+Shift+Enter to work in
		/// older Excel. SUMPRODUCT does the same job as an ordinary formula that anyone can open,
		/// read and edit without knowing that.
		/// </summary>
		private static string StdevIfs(int lastRow, string net, string batch, string program, string metric)
		{
			var m = $"{Data}!${Col(metric)}$2:${Col(metric)}${lastRow}";
			var mask =
				$"({Data}!${Col("NetMode")}$2:${Col("NetMode")}${lastRow}={net})*" +
				$"({Data}!${Col("BatchSize")}$2:${Col("BatchSize")}${lastRow}={batch})*" +
				$"({Data}!${Col("Program")}$2:${Col("Program")}${lastRow}=\"{program}\")*" +
				$"(LEFT({Data}!${Col("RunStatus")}$2:${Col("RunStatus")}${lastRow},8)=\"COMPLETE\")*" +
				$"({m}<>\"\")";

			var n = $"SUMPRODUCT({mask})";
			var mean = $"SUMPRODUCT({mask}*{m})/{n}";

			return $"IFERROR(IF({n}>1,SQRT(SUMPRODUCT({mask}*({m}-({mean}))^2)/({n}-1)),0),\"\")";
		}

		/// <summary>Repetition number, parsed out of the run label baked into the filename.</summary>
		private static int RepOf(RunRecord r)
		{
			var label = r.Text("Run label");
			var i = label.IndexOf("rep", StringComparison.OrdinalIgnoreCase);

			if (i >= 0 && int.TryParse(new string(label[(i + 3)..].TakeWhile(char.IsDigit).ToArray()), out var rep))
			{
				return rep;
			}

			return 0;
		}
	}
}
