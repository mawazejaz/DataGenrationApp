using Newtonsoft.Json;
using RabbitMQ.Client;
using RandomUser;
using RabbitMQNameSpce;
using DataGenrationApp;
using Microsoft.Extensions.DependencyInjection;
using DataAccessLayer;
using Microsoft.Extensions.Configuration;


string connectionString = "Server=.;Database=ReserchData;Trusted_Connection=True;Encrypt=False;";


var serviceProvider = new ServiceCollection()
    .AddSingleton<IConnectionFactory, ConnectionFactory>(sp => new ConnectionFactory { HostName = "localhost" })
    .AddSingleton<IRabbitMQService, RabbitMQService>()
    .AddSingleton<IUserService, UserService>()
    .AddSingleton<IDataService, DataService>()
    .AddSingleton<DBWrapper>()
    .AddSingleton<IDbConnectionFactory>(new DbConnectionFactory(connectionString))  // Register DbConnectionFactory directly
    .BuildServiceProvider();




var dbMapper = serviceProvider.GetRequiredService<DBWrapper>();
await Task.Run(() => dbMapper.Execute());

