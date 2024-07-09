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
											SELECT Top 1024
												ID, 
												Info, 
												ISRead, 
												DBTime, 
												SourceTime,
												ROW_NUMBER() OVER (ORDER BY SourceTime) AS rn
											FROM DataQueuing
											WHERE ISRead = 'False'
										)
										UPDATE DataQueuing
										SET 
											ISRead = 'True', 
											DBTime = GETDATE()
										OUTPUT inserted.ID, inserted.Info, inserted.ISRead, inserted.DBTime
										FROM CTE
										WHERE DataQueuing.ID = CTE.ID;";

					connection.Open();
					
					var items = (await connection.QueryAsync<DataQueuing>(selectQuery)).ToList();
					if (items != null && items.Count > 0)
					{
						foreach (var item in items)
						{

							//query += $"{item.ID}, ";
							var data = Newtonsoft.Json.JsonConvert.DeserializeObject<Result>(item.Info);
							var size = Encoding.UTF8.GetByteCount(item.Info);
							var timeNow = DateTime.UtcNow;
                            var diff = (timeNow - data.Sendtime).Ticks * 100;

                            Console.WriteLine($"{no++}  -- {data.Number} --   {data.Email}            --  {size}   --- {data.Sendtime.TimeOfDay} --- {timeNow.TimeOfDay} ---  {diff}");
							Console.WriteLine("Count -- Number  --   User                    --  Size   ---  Send Time ---  Receive Time  ---  Diff");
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
									worksheet.Cells[row, 4].Value = "Send Time";
									worksheet.Cells[row, 5].Value = "Recive Time";
									worksheet.Cells[row, 6].Value = "Difference (TimeSpan)";
									row++;
								}

								// Insert the data
								worksheet.Cells[row, 1].Value = data.Number; // Assuming 1 as no, you can increment this as needed
								worksheet.Cells[row, 2].Value = data.Email;
								worksheet.Cells[row, 3].Value = size;
								worksheet.Cells[row, 4].Value = data.Sendtime.GetDateTimeFormats();
								worksheet.Cells[row, 5].Value = timeNow.GetDateTimeFormats();
								worksheet.Cells[row, 6].Value = diff.ToString();

								// Save the package
								package.Save();
							}

						}
					}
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
