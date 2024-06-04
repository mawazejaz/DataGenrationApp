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
		Task<int> ReadData(string filePath, int no );
	}

	public class DataService : IDataService
	{
		private readonly IDbConnectionFactory _dbConnectionFactory;
		public DataService(IDbConnectionFactory dbConnectionFactory)
		{
			_dbConnectionFactory = dbConnectionFactory;
		}

		public async Task<int> ReadData(string filePath, int no)
		{
			using (var connection = _dbConnectionFactory.CreateConnection())
			{
				
				try
				{
					string selectQuery = @"
										WITH CTE AS (
											SELECT TOP 1 ID, Info, ISRead, DBTime
											FROM DataQueuing
											WHERE ISRead = 'False'
											ORDER BY SourceTime
										)
										UPDATE DataQueuing
										SET ISRead = 'True', DBTime = GETDATE()
										OUTPUT inserted.ID, inserted.Info, inserted.ISRead, inserted.DBTime
										FROM CTE
										WHERE DataQueuing.ID = CTE.ID;
									";

					connection.Open();
					
					var item = (await connection.QueryFirstOrDefaultAsync<DataQueuing>(selectQuery));
					if (item!= null)
					{
				
						
							//query += $"{item.ID}, ";
							var data = Newtonsoft.Json.JsonConvert.DeserializeObject<Result>(item.Info);
							var size = Encoding.UTF8.GetByteCount(item.Info);
							var diff = DateTime.UtcNow - data.Sendtime;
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
						//query = query.Remove(query.Length - 2) + ")"; // -2 to remove the last comma and space
						//Console.WriteLine("-----------------------------------------------------------------");
					//	var res = await connection.ExecuteAsync(query);
					//}
					else
					{
						//Console.WriteLine("An error occurred or the result was null.");
						return 0; // or an empty list if you prefer
					}
					return no;
				}
				catch (Exception ex)
				{
					// Log or handle the exception
					//Console.WriteLine($"An error occurred: {ex.Message}");
					return no; // or an empty list if you prefer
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
