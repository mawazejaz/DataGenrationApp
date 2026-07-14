namespace CoreLibrary.Models
{
	/// <summary>
	/// A row of the DataQueuing table - the SQL side of the pipeline.
	///
	/// NOTE: ISRead is a string ('True'/'False') rather than a bit because that is what the
	/// existing table stores and the queries in DataBuffering compare against. Changing it to
	/// a bit would need a schema migration.
	/// </summary>
	public class DataQueuing
	{
		public int ID { get; set; }

		/// <summary>Correlation id, matches Result.Number on the serialized payload.</summary>
		public string Number { get; set; } = string.Empty;

		/// <summary>The serialized <see cref="Result"/> JSON.</summary>
		public string Info { get; set; } = string.Empty;

		public string ISRead { get; set; } = "False";

		/// <summary>Size of <see cref="Info"/> in UTF-8 bytes.</summary>
		public int Size { get; set; }

		/// <summary>When the producer wrote the row (UTC).</summary>
		public DateTime SourceTime { get; set; }

		/// <summary>When the buffering consumer picked the row up.</summary>
		public DateTime DBTime { get; set; }
	}
}
