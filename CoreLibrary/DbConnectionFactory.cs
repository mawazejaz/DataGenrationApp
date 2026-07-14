using Microsoft.Data.SqlClient;

namespace CoreLibrary
{
	public interface IDbConnectionFactory
	{
		SqlConnection CreateConnection();
	}

	/// <summary>
	/// Hands out SQL connections. Single shared definition - RandomUser and DataBuffering each
	/// used to carry an identical copy of this file.
	/// </summary>
	public class DbConnectionFactory : IDbConnectionFactory
	{
		private readonly string _connectionString;

		public DbConnectionFactory(string connectionString)
		{
			_connectionString = connectionString;
		}

		public SqlConnection CreateConnection() => new SqlConnection(_connectionString);
	}
}
