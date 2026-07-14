using CoreLibrary;
using DataAccessLayer;
using DataGenrationApp;
using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;
using RabbitMQNameSpce;
using RandomUser;

// Connection string and broker credentials come from appsettings.Local.json / environment
// variables - see CoreLibrary/AppConfig.cs. They used to be hardcoded right here.
var rabbit = AppConfig.RabbitMq;

await using var serviceProvider = new ServiceCollection()
	.AddSingleton<IConnectionFactory>(_ => new ConnectionFactory
	{
		HostName = rabbit.HostName,
		Port = rabbit.Port,
		UserName = rabbit.UserName,
		Password = rabbit.Password
	})
	.AddSingleton<IRabbitMQService, RabbitMQService>()
	.AddSingleton<IUserService, UserService>()
	.AddSingleton<IDataService, DataService>()
	.AddSingleton<IDBWrapper, DBWrapper>()
	.AddSingleton<IDbConnectionFactory>(_ => new DbConnectionFactory(AppConfig.SqlConnectionString))
	.BuildServiceProvider();

var dbWrapper = serviceProvider.GetRequiredService<IDBWrapper>();
var sent = await dbWrapper.Execute(AppConfig.BatchSize);

Console.WriteLine($"Done. {sent} message(s) written to SQL and published to '{rabbit.QueueName}'.");

// Disposing the provider disposes RabbitMQService, which closes the channel and connection.
// Previously nothing ever closed them.
