using Microsoft.Data.SqlClient;

public interface IDbConnectionFactory
{
    SqlConnection CreateConnection();
    void OpenConnection(SqlConnection connection);
    void CloseConnection(SqlConnection connection);
    bool IsConnectionOpen(SqlConnection connection);
}

public class DbConnectionFactory : IDbConnectionFactory
{
    private readonly string _connectionString;

    public DbConnectionFactory(string connectionString)
    {
        _connectionString = connectionString;
    }

    public SqlConnection CreateConnection()
    {
        return new SqlConnection(_connectionString);
    }

    public void OpenConnection(SqlConnection connection)
    {
        if (connection.State != System.Data.ConnectionState.Open)
        {
            connection.Open();
        }
    }

    public void CloseConnection(SqlConnection connection)
    {
        if (connection.State != System.Data.ConnectionState.Closed)
        {
            connection.Close();
        }
    }

    public bool IsConnectionOpen(SqlConnection connection)
    {
        return connection.State == System.Data.ConnectionState.Open;
    }
}
