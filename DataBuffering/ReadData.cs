using Dapper;
using System.Data;
using static System.Runtime.InteropServices.JavaScript.JSType;
using System.Drawing;
using System.Text;
using Receive;
using OfficeOpenXml;
using CoreLibrary;

namespace DataAccessLayer
{
	public interface IDataService
	{
		Task<List<DataQueuing>> ReadData(string filePath);
	}

	public class DataService : IDataService
	{
		private readonly IDbConnectionFactory _dbConnectionFactory;
		public DataService(IDbConnectionFactory dbConnectionFactory)
		{
			_dbConnectionFactory = dbConnectionFactory;
		}

		public async Task<List<DataQueuing>> ReadData(string filePath)
		{
			using (var connection = _dbConnectionFactory.CreateConnection())
			{
				var query = string.Empty;
				try
				{
					string selectQuery = "SELECT ID, Info, ISRead, DBTime FROM DataQueuing WHERE ISRead = 'False' order By SourceTime;";
					connection.Open();
					int no = 1;
					var list = (await connection.QueryAsync<DataQueuing>(selectQuery)).ToList();
					if (list.Count > 0)
					{
				
						query = "UPDATE DataQueuing SET ISRead = 'True' ,DBTime= GetDate()  WHERE Id IN (";
						foreach (var item in list)
						{
							query += $"{item.ID}, ";
							var data = Newtonsoft.Json.JsonConvert.DeserializeObject<Result>(item.Info);
							var size = Encoding.UTF8.GetByteCount(item.Info);
							var diff = DateTime.UtcNow - item.DBTime;
							Console.WriteLine($"{no++}   --  {data.Number}             {data.Email}                  --  {size}   ----  {diff}");
							Console.WriteLine("-----------------------------------------------------------------");
							// Create or load the Excel file

							FileInfo fileInfo = new FileInfo(filePath); // Set the license context for EPPlus
							ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
							using (ExcelPackage package = new ExcelPackage(fileInfo))
							{
								ExcelWorksheet worksheet = package.Workbook.Worksheets["Sheet1"] ?? package.Workbook.Worksheets.Add("Sheet1");

								// Find the next empty row
								int row = worksheet.Dimension?.Rows + 1 ?? 1;

								// Add headers if this is the first row
								if (row == 1)
								{
									worksheet.Cells[row, 1].Value = "No";
									worksheet.Cells[row, 2].Value = "Email";
									worksheet.Cells[row, 3].Value = "Size (Bytes)";
									worksheet.Cells[row, 4].Value = "Difference (TimeSpan)";
									row++;
								}

								// Insert the data
								worksheet.Cells[row, 1].Value = data.Number; // Assuming 1 as no, you can increment this as needed
								worksheet.Cells[row, 2].Value = data.Email;
								worksheet.Cells[row, 3].Value = size;
								worksheet.Cells[row, 4].Value = diff.ToString();

								// Save the package
								package.Save();
							}

						}
						// Remove the last comma and close the parentheses
						query = query.Remove(query.Length - 2) + ")"; // -2 to remove the last comma and space
						//Console.WriteLine("-----------------------------------------------------------------");
						var res = await connection.ExecuteAsync(query);
					}
					else
					{
						//Console.WriteLine("An error occurred or the result was null.");
						return null; // or an empty list if you prefer
					}
					return list;
				}
				catch (Exception ex)
				{
					// Log or handle the exception
					//Console.WriteLine($"An error occurred: {ex.Message}");
					return null; // or an empty list if you prefer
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
        public DateTime DBTime { get; set; }
    }
}
