using OfficeOpenXml;

namespace Results
{
	/// <summary>
	/// Builds one master workbook - "Results.xlsx" - that COMBINES every run log in a folder and
	/// reads them LIVE. Each measured value on the RunData sheet is an external-reference formula
	/// pointing straight at the source workbook, so the master is not a snapshot: re-run an
	/// experiment, reopen Results.xlsx, and its numbers move with the file it came from. MainResults
	/// then aggregates those live values into the paper's per-condition table.
	///
	/// The master must live in the SAME folder as the run logs it links to - the links are stored as
	/// bare filenames (relative), which is what keeps them working if the whole folder is moved or
	/// copied together.
	/// </summary>
	public static class LinkedResultsWorkbook
	{
		public const string FileName = "Results.xlsx";

		public sealed record Result(string OutputPath, int Linked, List<string> Skipped);

		public static Result Write(string folder)
		{
			ExcelPackage.LicenseContext = LicenseContext.NonCommercial;

			var records = RunLogReader.ReadFolder(folder, out var skipped)
				// Never link the master to itself, or to a previous master left in the folder.
				.Where(r => !r.FileName.Equals(FileName, StringComparison.OrdinalIgnoreCase))
				.ToList();

			if (records.Count == 0)
			{
				return new Result(Path.Combine(folder, FileName), 0, skipped);
			}

			using var package = new ExcelPackage();

			// Register every source workbook as an external link. This creates the externalLinks part
			// and caches each file's contents, so the VLOOKUPs resolve - and carry a cached value into
			// the saved file - even before Excel is asked to refresh the links.
			foreach (var r in records)
			{
				package.Workbook.ExternalLinks.AddExternalWorkbook(new FileInfo(r.FilePath));
			}

			// Linked mode: every measured cell in RunData is a live VLOOKUP into the file it came from.
			MainResultsSheets.Write(package, records, r => r.FileName);

			// Calculate now so the saved file already holds each formula's value. Without this the
			// cells would be blank until Excel recalculated on open (and blank while links are
			// disabled). EPPlus resolves the whole chain - external VLOOKUP -> RunData -> MainResults
			// aggregates - against the cached source contents.
			package.Workbook.Calculate();

			var output = Path.Combine(folder, FileName);
			package.SaveAs(new FileInfo(output));

			return new Result(output, records.Count, skipped);
		}
	}
}
