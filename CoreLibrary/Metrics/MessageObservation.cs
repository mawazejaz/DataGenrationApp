namespace CoreLibrary.Metrics
{
	/// <summary>
	/// One delivered message, as observed at the fog node.
	///
	/// The optional stage timings decompose end-to-end latency into WHERE the time actually went.
	/// On the buffering path all three are available, because the row already carries the
	/// producer's Sendtime, the database's SourceTime and the claim time DBTime:
	///
	///   Sendtime ---- ingest ----> SourceTime ---- dwell ----> DBTime ---- delivery ----> now
	///   (producer)                 (row lands            (fog claims          (fog has
	///                               in cloud DB)          the row)             the data)
	///
	/// End-to-end latency alone cannot distinguish "the network was slow" from "the data sat in
	/// the cloud queue for 10 minutes because the fog worker was behind". That distinction is the
	/// interesting part of a cloud-to-fog result.
	/// </summary>
	public readonly record struct MessageObservation(
		int Seq,
		int SentBytes,
		int ReceivedBytes,
		DateTime SentUtc,
		DateTime ReceivedUtc,
		double? IngestMs = null,
		double? DwellMs = null,
		double? DeliveryMs = null)
	{
		/// <summary>End-to-end: producer stamp to fog arrival.</summary>
		public double LatencyMs => (ReceivedUtc - SentUtc).TotalMilliseconds;

		public int ByteDifference => SentBytes > 0 ? SentBytes - ReceivedBytes : 0;
	}
}
