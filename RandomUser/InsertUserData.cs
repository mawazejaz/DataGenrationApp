using Dapper;
using Microsoft.Data.SqlClient;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using static System.Runtime.InteropServices.JavaScript.JSType;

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
            var connection = new SqlConnection();
            try
            {
                using ( connection = _dbConnectionFactory.CreateConnection())
                {

                    connection.Open();
                    string insertQuery = "INSERT INTO DataQueuing (Number,Info, ISRead, Size, SourceTime) VALUES (@Number,@Info, @IsRead, @Size, @SourceTime);";
                    var count = await connection.ExecuteAsync(insertQuery, new { Number = data.Number, Info = data.Info, IsRead = "False", data.Size, SourceTime = DateTime.UtcNow });
                    await connection.CloseAsync();
                    return count > 0;


                }
            }
            catch (Exception ex)
            {
                // Log or handle the exception
                Console.WriteLine($"An error occurred: {ex.Message}");
                throw; // Re-throw the exception to the caller
            }
            finally
            {
                if (connection.State != ConnectionState.Closed)
                {
                    connection.Close();
                }
            }
        }

        public async Task<List<DataQueuing>> ReadDataAsync()
        {
            using (var connection = _dbConnectionFactory.CreateConnection())
            {
                try
                {
                    connection.Open();

                    string selectQuery = "SELECT ID, Info, ISRead FROM DataQueuing;";

                    var list = (await connection.QueryAsync<DataQueuing>(selectQuery)).ToList();

                    return list;
                }
                catch (Exception ex)
                {
                    // Log or handle the exception
                    Console.WriteLine($"An error occurred: {ex.Message}");
                    throw; // Re-throw the exception to the caller
                }
                finally
                {
                    if (connection.State != ConnectionState.Closed)
                    {
                        connection.Close();
                    }
                }
            }
        }
    }

    public class DataQueuing
    {
        public int ID { get; set; }
        public string Info { get; set; }
        public string ISRead { get; set; }
        public int Size { get; set; }
        public string Number { get; set; }
    }
}
