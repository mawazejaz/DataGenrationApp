using Microsoft.Extensions.DependencyInjection;
using DataAccessLayer;
using System.Net.NetworkInformation;
using System.Diagnostics; // Assuming this namespace contains your DataService implementation
using CoreLibrary;

//string connectionString = "Server=.;Database=ReserchData;Trusted_Connection=True;Encrypt=False;";
string connectionString = "Server=tcp:ezm-ultra.database.windows.net,1433;Initial Catalog=ezmdb_MigCopy;Persist Security Info=False;User ID=ezm-ultra-admin;Password=pa$$w0rd_123;MultipleActiveResultSets=False;Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;";



// Create the service provider
var serviceProvider = new ServiceCollection()
	.AddSingleton<IDataService, DataService>() // Register IDataService and its implementation DataService
	.AddSingleton<IDbConnectionFactory>(new DbConnectionFactory(connectionString))  // Register DbConnectionFactory directly
	.BuildServiceProvider();

// Retrieve the DataService from the service provider
var dataService = serviceProvider.GetRequiredService<IDataService>();
string filePath = "G:\\My Drive\\Ms Reserch\\Results\\Buffering\\" + FileName.BufferingFileName();

//Console.WriteLine(" [*] Waiting for messages.");
Console.WriteLine("################################################################");
Console.WriteLine("Count   --  Number----             User                  --  Size   ----  Diff");
while (true)
{

	#region Internet Disconnectivity 

	TimeSpan totalDisconnectTime = TimeSpan.Zero;
	Stopwatch disconnectStopwatch = new Stopwatch();
	
	//Console.WriteLine("Checking internet connection...");

	while (!IsInternetAvailable())
	{
		if (!disconnectStopwatch.IsRunning)
		{
			disconnectStopwatch.Start();
		}
		//totalDisconnectTime = disconnectStopwatch.Elapsed;
		//Console.WriteLine($"Internet connection is down for: {totalDisconnectTime}");
		//Console.WriteLine("No internet connection. Retrying in 5 seconds...");
		//System.Threading.Thread.Sleep(5000); // Wait for 5 seconds before checking again
	}

	if (disconnectStopwatch.IsRunning)
	{
		disconnectStopwatch.Stop();
		totalDisconnectTime = disconnectStopwatch.Elapsed;
		Console.WriteLine($"Internet connection was down for: {totalDisconnectTime}");
	}

	//Console.WriteLine("Internet connection available. Connecting to Server ...");


	#endregion

	var result = await dataService.ReadData(filePath);
	// Add a delay before calling the method again
	//await Task.Delay(5000); // Delay for 5 seconds (adjust as needed)
}

static bool IsInternetAvailable()
{
	try
	{
		using (var ping = new Ping())
		{
			var reply = ping.Send("8.8.8.8", 3000); // Google's public DNS server
			return reply.Status == IPStatus.Success;
		}
	}
	catch
	{
		return false;
	}
}