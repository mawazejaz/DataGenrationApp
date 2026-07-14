using System.Text;
using CoreLibrary;
using RabbitMQ.Client;

namespace RabbitMQNameSpce
{
	public interface IRabbitMQService : IDisposable
	{
		/// <param name="sentBytes">
		/// Payload size as measured by the producer. Travels as an AMQP header, deliberately NOT
		/// in the body - putting it in the body would change the very size it reports. This lets
		/// the consumer compute an exact per-message sent-vs-received byte difference.
		/// </param>
		void SendMessage(string message, int sentBytes);
	}

	public static class MessageHeaders
	{
		public const string SentBytes = "x-sent-bytes";
	}

	public class RabbitMQService : IRabbitMQService
	{
		private readonly IConnection _connection;
		private readonly IModel _channel;
		private readonly string _queueName;
		private bool _disposed;

		public RabbitMQService(IConnectionFactory factory)
		{
			_queueName = AppConfig.RabbitMq.QueueName;

			_connection = factory.CreateConnection();
			_channel = _connection.CreateModel();
			_channel.QueueDeclare(queue: _queueName,
								  durable: false,
								  exclusive: false,
								  autoDelete: false,
								  arguments: null);
		}

		public void SendMessage(string message, int sentBytes)
		{
			var body = Encoding.UTF8.GetBytes(message);

			var properties = _channel.CreateBasicProperties();
			properties.Headers = new Dictionary<string, object>
			{
				[MessageHeaders.SentBytes] = sentBytes
			};

			_channel.BasicPublish(exchange: string.Empty,
								  routingKey: _queueName,
								  basicProperties: properties,
								  body: body);
		}

		public void Dispose()
		{
			if (_disposed)
			{
				return;
			}

			_channel.Dispose();
			_connection.Dispose();
			_disposed = true;
		}
	}
}
