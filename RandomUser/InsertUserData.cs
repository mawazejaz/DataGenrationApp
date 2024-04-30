using Dapper;
using Microsoft.Data.SqlClient;
using RandomUser;
using System;
using System.Threading.Tasks;

namespace DataAccessLayer
{
    public interface IDataService
    {
        Task<bool> InsertDataAsync(DataQueuing data);
        Task<List<DataQueuing>> ReadDataAsync();
    }

    public class DataService : IDataService
    {
        private readonly IDbConnectionFactory _dbConnectionFactory;
        public DataService(IDbConnectionFactory dbConnectionFactory)
        {
            _dbConnectionFactory = dbConnectionFactory;
        }

        public async Task<bool> InsertDataAsync(DataQueuing data)
        {
            try
            {
                var connection = _dbConnectionFactory.CreateConnection();
              //  _dbConnectionFactory.OpenConnection(connection);
				connection.Open();

				string insertQuery = "INSERT INTO DataQueuing (Info, ISRead , Size ,SourceTime) VALUES (@Info, @IsRead, @Size , @SourceTime);";
                var count = await connection.ExecuteAsync(insertQuery, new { Info = data.Info, IsRead = "False", Size = data.Size , SourceTime = DateTime.UtcNow });
                connection.Close();
                //_dbConnectionFactory.CloseConnection(connection);
                return count > 0;

            }
            catch (Exception ex)
            {
                // Log or handle the exception
                Console.WriteLine($"An error occurred: {ex.Message}");
                return false;
            }
        }
        public async Task<List<DataQueuing>> ReadDataAsync()
        {
            try
            {
                var connection = _dbConnectionFactory.CreateConnection();
                _dbConnectionFactory.OpenConnection(connection);

                string selectQuery = "SELECT ID, Info, ISRead FROM DataQueuing;";

                var list = (await connection.QueryAsync<DataQueuing>(selectQuery)).ToList();

                _dbConnectionFactory.CloseConnection(connection);
                return list;
            }
            catch (Exception ex)
            {
                // Log or handle the exception
                Console.WriteLine($"An error occurred: {ex.Message}");
                return null; // or an empty list if you prefer
            }
        }

    }

    public class DataQueuing
    {
        public int ID { get; set; }
        public string Info { get; set; }
        public string ISRead { get; set; }

        public int Size { get; set; }
    }

}
