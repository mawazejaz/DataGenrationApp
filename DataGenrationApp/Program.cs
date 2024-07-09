using RabbitMQ.Client;
using RandomUser;
using RabbitMQNameSpce;
using DataGenrationApp;
using Microsoft.Extensions.DependencyInjection;
using DataAccessLayer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;




//string connectionString = "Server=.;Database=ReserchData;Trusted_Connection=True;Encrypt=False;";
string connectionString = "Server=tcp:ezm-ultra.database.windows.net,1433;Initial Catalog=ezmdb_MigCopy;Persist Security Info=False;User ID=ezm-ultra-admin;Password=pa$$w0rd_123;MultipleActiveResultSets=False;Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;";

//20.70.74.83


var serviceProvider = new ServiceCollection()
	//.AddSingleton<IConnectionFactory, ConnectionFactory>(sp => new ConnectionFactory { HostName = "localhost" })
	.AddSingleton<IConnectionFactory, ConnectionFactory>(sp => new ConnectionFactory { HostName = "20.70.74.83" })
	.AddSingleton<IRabbitMQService, RabbitMQService>()
	.AddSingleton<IUserService, UserService>()
	.AddSingleton<IDataService, DataService>()
	.AddSingleton<IDBWrapper, DBWrapper>()
	.AddSingleton<IDbConnectionFactory>(new DbConnectionFactory(connectionString))  // Register DbConnectionFactory directly
	.BuildServiceProvider();

var dbMapper = serviceProvider.GetRequiredService<IDBWrapper>();
await dbMapper.Execute(1024);
