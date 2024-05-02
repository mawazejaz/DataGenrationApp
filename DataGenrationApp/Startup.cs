using DataAccessLayer;
using DataGenrationApp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;
using RabbitMQNameSpce;
using RandomUser;

public class Startup
{
    public IConfiguration Configuration { get; }

    public Startup(IConfiguration configuration)
    {
        Configuration = configuration;
    }

    public void ConfigureServices(IServiceCollection services)
    {
        string connectionString = Configuration.GetConnectionString("DefaultConnection");

        services.AddSingleton<IConnectionFactory, ConnectionFactory>(sp => new ConnectionFactory { 
            HostName = "rabbit@DESKTOP-M1TQ0LI",
			Port = 5672, // Default port for RabbitMQ
			UserName = "guest",
			Password = "guest" // Default credentials if not changed
		});
        services.AddSingleton<IRabbitMQService, RabbitMQService>();
        services.AddSingleton<IUserService, UserService>();
        services.AddSingleton<IDataService, DataService>();
        services.AddSingleton<DBWrapper>();
        services.AddSingleton<IDbConnectionFactory>(new DbConnectionFactory(connectionString));

        // Other service registrations...
    }
}
