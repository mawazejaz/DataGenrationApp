namespace CoreLibrary.Models
{
	/// <summary>
	/// Shape of the payload returned by https://randomuser.me, plus the two fields this
	/// solution stamps onto it (<see cref="Result.Number"/> and <see cref="Result.Sendtime"/>).
	///
	/// This is the single definition shared by the producer (RandomUser/DataGenrationApp) and
	/// both consumers (Receive, DataBuffering) - it used to be copy-pasted into all three.
	/// </summary>
	public class Result
	{
		/// <summary>Correlation id stamped by the producer so a message can be traced end to end.</summary>
		public string Number { get; set; } = string.Empty;

		/// <summary>
		/// Monotonic 1..N sequence number stamped by the producer. Lets the fog node detect loss
		/// (a gap), duplicates (a repeat) and reordering (a message overtaking an earlier one) -
		/// none of which were observable before, so a dropped message was simply invisible.
		/// </summary>
		public int Seq { get; set; }

		/// <summary>When the producer emitted this record. Always UTC - see DBWrapper.</summary>
		public DateTime Sendtime { get; set; }

		public string Gender { get; set; } = string.Empty;
		public Name? Name { get; set; }
		public Location? Location { get; set; }
		public string Email { get; set; } = string.Empty;
		public Login? Login { get; set; }
		public Dob? Dob { get; set; }
		public Registered? Registered { get; set; }
		public string Phone { get; set; } = string.Empty;
		public string Cell { get; set; } = string.Empty;
		public Id? Id { get; set; }
		public Picture? Picture { get; set; }
		public string Nat { get; set; } = string.Empty;
	}

	public class Name
	{
		public string Title { get; set; } = string.Empty;
		public string First { get; set; } = string.Empty;
		public string Last { get; set; } = string.Empty;
	}

	public class Street
	{
		public int Number { get; set; }
		public string Name { get; set; } = string.Empty;
	}

	public class Coordinates
	{
		public string Latitude { get; set; } = string.Empty;
		public string Longitude { get; set; } = string.Empty;
	}

	public class Timezone
	{
		public string Offset { get; set; } = string.Empty;
		public string Description { get; set; } = string.Empty;
	}

	public class Location
	{
		public Street? Street { get; set; }
		public string City { get; set; } = string.Empty;
		public string State { get; set; } = string.Empty;
		public string Country { get; set; } = string.Empty;
		public string Postcode { get; set; } = string.Empty;
		public Coordinates? Coordinates { get; set; }
		public Timezone? Timezone { get; set; }
	}

	public class Login
	{
		public string Uuid { get; set; } = string.Empty;
		public string Username { get; set; } = string.Empty;
		public string Password { get; set; } = string.Empty;
		public string Salt { get; set; } = string.Empty;
		public string Md5 { get; set; } = string.Empty;
		public string Sha1 { get; set; } = string.Empty;
		public string Sha256 { get; set; } = string.Empty;
	}

	public class Dob
	{
		public DateTime Date { get; set; }
		public int Age { get; set; }
	}

	public class Registered
	{
		public DateTime Date { get; set; }
		public int Age { get; set; }
	}

	public class Picture
	{
		public string Large { get; set; } = string.Empty;
		public string Medium { get; set; } = string.Empty;
		public string Thumbnail { get; set; } = string.Empty;
	}

	public class Id
	{
		public string Name { get; set; } = string.Empty;
		public string Value { get; set; } = string.Empty;
	}

	public class Info
	{
		public string Seed { get; set; } = string.Empty;
		public int Results { get; set; }
		public int Page { get; set; }
		public string Version { get; set; } = string.Empty;
	}

	public class Root
	{
		public List<Result> Results { get; set; } = new();
		public Info? Info { get; set; }
	}
}
