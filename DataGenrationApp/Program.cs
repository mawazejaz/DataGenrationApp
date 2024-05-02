using RabbitMQ.Client;
using RandomUser;
using RabbitMQNameSpce;
using DataGenrationApp;
using Microsoft.Extensions.DependencyInjection;
using DataAccessLayer;

string connectionString = "Server=.;Database=ResearchData;Trusted_Connection=True;Encrypt=False;";

var serviceProvider = new ServiceCollection()
	.AddSingleton<IConnectionFactory, ConnectionFactory>(sp => new ConnectionFactory { HostName = "localhost" })
	.AddSingleton<IRabbitMQService, RabbitMQService>()
	.AddSingleton<IUserService, UserService>()
	.AddSingleton<IDataService, DataService>()
	.AddSingleton<IDBWrapper, DBWrapper>()
	.AddSingleton<IDbConnectionFactory>(new DbConnectionFactory(connectionString))  // Register DbConnectionFactory directly
	.BuildServiceProvider();

var dbMapper = serviceProvider.GetRequiredService<IDBWrapper>();
await dbMapper.Execute(500);
