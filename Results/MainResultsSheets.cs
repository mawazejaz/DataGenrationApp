using OfficeOpenXml;
using OfficeOpenXml.Style;

namespace Results
{
	/// <summary>
	/// Writes the two sheets the paper is actually built from:
	///
	///   RunData     - one row per run log, every metric. In the default (snapshot) mode these are
	///                 VALUES read off disk; in linked mode each measurement cell is a LIVE external
	///                 formula that reads the source workbook directly (see LinkedResultsWorkbook).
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
		/// <summary>How a RunData column is filled.</summary>
		private enum Kind
		{
			/// <summary>Run identity (net mode, batch, program, status, file). Always a literal - the
			/// aggregation's COUNTIFS/AVERAGEIFS filter on these, and they never change per run.</summary>
			Id,

			/// <summary>A measured number. Literal in snapshot mode; a live VLOOKUP in linked mode.</summary>
			Num,

			/// <summary>A measured text value (e.g. energy source). Literal or live, like Num.</summary>
			Txt
		}

		/// <summary>
		/// One RunData column: its header, the Summary metric it maps to (for the linked VLOOKUP),
		/// how it is filled, and how to read it as a literal value from a RunRecord.
		/// </summary>
		private sealed record Column(string Header, string? Metric, Kind Kind, Func<RunRecord, object?> Value);

		/// <summary>RunData columns, in fixed order. MainResults' formulas depend on this order.</summary>
		private static readonly Column[] Columns =
		{
			new("NetMode",          "Network mode",                     Kind.Id,  r => r.NetMode),
			new("BatchSize",        "Batch size",                       Kind.Id,  r => r.BatchSize),
			new("Program",          "Program",                          Kind.Id,  r => r.Program),
			new("Rep",              null,                               Kind.Id,  r => RepOf(r)),
			new("RunStatus",        "Run status",                       Kind.Id,  r => r.Text("Run status")),
			new("Messages",         "Messages processed",               Kind.Num, r => r.Number("Messages processed")),

			new("LatencyMean_ms",   "Latency mean",                     Kind.Num, r => r.Number("Latency mean")),
			new("LatencyP50_ms",    "Latency p50 (median)",             Kind.Num, r => r.Number("Latency p50 (median)")),
			new("LatencyP95_ms",    "Latency p95",                      Kind.Num, r => r.Number("Latency p95")),
			new("LatencyP99_ms",    "Latency p99",                      Kind.Num, r => r.Number("Latency p99")),
			new("LatencySD_ms",     "Latency std dev",                  Kind.Num, r => r.Number("Latency std dev")),
			new("LatencyCI95_ms",   "Latency 95% CI (+/-)",             Kind.Num, r => r.Number("Latency 95% CI (+/-)")),
			new("Jitter_ms",        "Jitter (RFC 3550, skew-free)",     Kind.Num, r => r.Number("Jitter (RFC 3550, skew-free)")),
			new("Dwell_ms",         "Dwell: in cloud DB (skew-free)",   Kind.Num, r => r.Number("Dwell: in cloud DB (skew-free)")),

			new("Throughput_Mbps",  "Throughput (wall clock)",          Kind.Num, r => r.Number("Throughput (wall clock)")),
			new("Goodput_Mbps",     "Goodput (while draining)",         Kind.Num, r => r.Number("Goodput (while draining)")),
			new("MsgPerSec",        "Message rate",                     Kind.Num, r => r.Number("Message rate")),

			new("SentBytes",        "Data sent (payload)",              Kind.Num, r => r.Number("Data sent (payload)")),
			new("RecvBytes",        "Data received (payload)",          Kind.Num, r => r.Number("Data received (payload)")),
			new("ByteDiff",         "Byte difference (sent - received)",Kind.Num, r => r.Number("Byte difference (sent - received)")),
			new("MeanMsgBytes",     "Mean message size",                Kind.Num, r => r.Number("Mean message size")),

			new("CPU_s",            "CPU time",                         Kind.Num, r => r.Number("CPU time")),
			new("CPU_ms_per_msg",   "CPU cost per message",             Kind.Num, r => r.Number("CPU cost per message")),
			new("CPU_pct_core",     "CPU utilisation (of 1 core)",      Kind.Num, r => r.Number("CPU utilisation (of 1 core)")),
			new("GCPause_ms",       "GC pause total",                   Kind.Num, r => r.Number("GC pause total")),

			new("PeakWS_B",         "Peak working set",                 Kind.Num, r => r.Number("Peak working set")),
			new("WSDelta_B",        "Working set delta",                Kind.Num, r => r.Number("Working set delta")),
			new("Alloc_B_per_msg",  "Allocated per message",            Kind.Num, r => r.Number("Allocated per message")),

			new("Energy_J",         "Energy",                           Kind.Num, r => r.Number("Energy")),
			new("Energy_mJ_per_msg","Energy per message",               Kind.Num, r => r.Number("Energy per message")),
			new("AvgPower_W",       "Average power",                    Kind.Num, r => r.Number("Average power")),
			new("EnergySource",     "Energy source",                    Kind.Txt, r => r.Text("Energy source")),

			new("NIC_sent_B",       "NIC bytes sent (host-wide)",       Kind.Num, r => r.Number("NIC bytes sent (host-wide)")),
			new("NIC_recv_B",       "NIC bytes received (host-wide)",   Kind.Num, r => r.Number("NIC bytes received (host-wide)")),
			new("PayloadEff_pct",   "Payload efficiency",               Kind.Num, r => r.Number("Payload efficiency")),

			new("Lost",             "Lost messages (lower bound)",      Kind.Num, r => r.Number("Lost messages (lower bound)")),
			new("Duplicates",       "Duplicates",                       Kind.Num, r => r.Number("Duplicates")),
			new("OutOfOrder",       "Out of order",                     Kind.Num, r => r.Number("Out of order")),
			new("DeliveryRatio_pct","Delivery ratio",                   Kind.Num, r => r.Number("Delivery ratio")),

			new("Outage_s",         "Outage total",                     Kind.Num, r => r.Number("Outage total")),
			new("PeakBacklog",      "Peak backlog",                     Kind.Num, r => r.Number("Peak backlog")),
			new("Drain_s",          "Drain time (first->last msg)",     Kind.Num, r => r.Number("Drain time (first->last msg)")),
			new("ClockOffset_ms",   "Clock offset vs reference",        Kind.Num, r => r.Number("Clock offset vs reference")),
			new("File",             null,                               Kind.Id,  r => r.FileName)
		};

		private const string Data = "RunData";

		/// <summary>
		/// Writes RunData and MainResults.
		/// </summary>
		/// <param name="externalNameOf">
		/// Snapshot mode (default): pass null - RunData holds the values read off disk.
		/// Linked mode: return the bracket file name (e.g. "Cloud_1024_Buffering....xlsx") that this
		/// run's workbook is registered under, and every measurement cell becomes a live VLOOKUP into
		/// that file's Summary sheet. The file must have been added via
		/// <c>package.Workbook.ExternalLinks.AddExternalWorkbook</c> first.
		/// </param>
		public static void Write(ExcelPackage package, List<RunRecord> records,
			Func<RunRecord, string?>? externalNameOf = null)
		{
			WriteRunData(package, records, externalNameOf);
			WriteMainResults(package, records);
		}

		private static void WriteRunData(ExcelPackage package, List<RunRecord> records,
			Func<RunRecord, string?>? externalNameOf)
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
				var external = externalNameOf?.Invoke(r);

				for (var i = 0; i < Columns.Length; i++)
				{
					var col = Columns[i];

					// Linked mode: measured columns read the source file live, by metric name (so a
					// producer log and a consumer log, which order their Summary rows differently,
					// both resolve correctly). Identity columns stay literal - the aggregation filters
					// on them, and they must be present even if a source file is temporarily missing.
					if (external is not null && col.Kind != Kind.Id && col.Metric is not null)
					{
						sheet.Cells[row, i + 1].Formula = Vlookup(external, col.Metric);
						continue;
					}

					var v = col.Value(r);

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

		/// <summary>
		/// A live cross-workbook lookup of one metric by NAME. Reading by name rather than by cell
		/// address is what lets one formula work against every source file regardless of how its
		/// Summary rows are ordered. IFERROR keeps a metric a given file does not carry (a producer
		/// log has no dwell, say) from poisoning the averages downstream - it reads as blank, which
		/// Excel's statistics ignore.
		/// </summary>
		private static string Vlookup(string externalFile, string metric) =>
			$"IFERROR(VLOOKUP(\"{metric}\",'[{externalFile}]Summary'!$A:$B,2,FALSE),\"\")";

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

				// Latency, ms -> s. The /1000 lives INSIDE the IFERROR: a condition missing this
				// program matches no rows, and "" / 1000 would otherwise be #VALUE!.
				sheet.Cells[row, 4].Formula = AvgIfs(lastRow, net, bat, "Buffering", "LatencyMean_ms", 1000);
				sheet.Cells[row, 5].Formula = StdevIfs(lastRow, net, bat, "Buffering", "LatencyMean_ms", 1000);
				sheet.Cells[row, 6].Formula = $"IFERROR(IF(C{row}>1,1.96*E{row}/SQRT(C{row}),0),\"\")";

				sheet.Cells[row, 7].Formula = AvgIfs(lastRow, net, bat, "Queuing", "LatencyMean_ms", 1000);
				sheet.Cells[row, 8].Formula = StdevIfs(lastRow, net, bat, "Queuing", "LatencyMean_ms", 1000);
				sheet.Cells[row, 9].Formula = $"IFERROR(IF(C{row}>1,1.96*H{row}/SQRT(C{row}),0),\"\")";

				// Latency gain - the paper's Eq. (1). Blank (not #VALUE!) when a mechanism is absent.
				sheet.Cells[row, 10].Formula = $"IFERROR(D{row}-G{row},\"\")";
				sheet.Cells[row, 11].Formula = $"IFERROR(IF(D{row}>0,(D{row}-G{row})/D{row}*100,\"\"),\"\")";

				// Do the two mechanisms' confidence intervals overlap? If they do, the gain in the
				// column to the left is not distinguishable from noise, and saying so here is much
				// harder to ignore than a footnote. A cell missing one mechanism has no comparison
				// to make - it reads "n/a" rather than erroring.
				sheet.Cells[row, 12].Formula =
					$"IFERROR(IF(OR(C{row}<2,D{row}=\"\",G{row}=\"\",D{row}=0),\"too few reps\"," +
					$"IF(AND(D{row}-F{row}<=G{row}+I{row},G{row}-I{row}<=D{row}+F{row}),\"NO - CIs overlap\",\"yes\")),\"n/a\")";

				sheet.Cells[row, 13].Formula = AvgIfs(lastRow, net, bat, "Buffering", "Throughput_Mbps");
				sheet.Cells[row, 14].Formula = AvgIfs(lastRow, net, bat, "Queuing", "Throughput_Mbps");

				sheet.Cells[row, 15].Formula = AvgIfs(lastRow, net, bat, "Buffering", "LatencyP95_ms", 1000);
				sheet.Cells[row, 16].Formula = AvgIfs(lastRow, net, bat, "Queuing", "LatencyP95_ms", 1000);

				sheet.Cells[row, 17].Formula = AvgIfs(lastRow, net, bat, "Buffering", "Jitter_ms");
				sheet.Cells[row, 18].Formula = AvgIfs(lastRow, net, bat, "Queuing", "Jitter_ms");

				sheet.Cells[row, 19].Formula = AvgIfs(lastRow, net, bat, "Buffering", "CPU_ms_per_msg");
				sheet.Cells[row, 20].Formula = AvgIfs(lastRow, net, bat, "Queuing", "CPU_ms_per_msg");

				sheet.Cells[row, 21].Formula = AvgIfs(lastRow, net, bat, "Buffering", "PeakWS_B", 1048576);
				sheet.Cells[row, 22].Formula = AvgIfs(lastRow, net, bat, "Queuing", "PeakWS_B", 1048576);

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

		/// <param name="divisor">
		/// Unit conversion applied INSIDE the IFERROR (e.g. 1000 for ms->s, 1048576 for B->MB).
		/// It must be inside: a condition missing this program matches no rows, AVERAGEIFS errors,
		/// and scaling the "" that IFERROR would return (""/1000) is itself a #VALUE!.
		/// </param>
		private static string AvgIfs(int lastRow, string net, string batch, string program, string metric,
			int divisor = 1)
		{
			var range = $"{Data}!${Col(metric)}$2:${Col(metric)}${lastRow}";
			var avg = $"AVERAGEIFS({range},{Criteria(lastRow, net, batch, program)})";
			var scaled = divisor == 1 ? avg : $"{avg}/{divisor}";
			return $"IFERROR({scaled},\"\")";
		}

		/// <summary>
		/// Sample standard deviation across the repetitions of one cell.
		///
		/// Excel has no STDEVIFS, and the array-formula version needs Ctrl+Shift+Enter to work in
		/// older Excel. SUMPRODUCT does the same job as an ordinary formula that anyone can open,
		/// read and edit without knowing that.
		/// </summary>
		private static string StdevIfs(int lastRow, string net, string batch, string program, string metric,
			int divisor = 1)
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
			var sd = $"SQRT(SUMPRODUCT({mask}*({m}-({mean}))^2)/({n}-1))";
			var scaled = divisor == 1 ? sd : $"({sd})/{divisor}";

			return $"IFERROR(IF({n}>1,{scaled},0),\"\")";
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
