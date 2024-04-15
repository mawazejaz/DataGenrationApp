using DataAccessLayer;
using RandomUser;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RabbitMQNameSpce;
using Newtonsoft.Json;
namespace DataGenrationApp
{
    public interface IDBWrapper
    {
        void Execute(int count);
    }
    public class DBWrapper
    {
        private readonly IRabbitMQService _rabbitMQService;
        private readonly IUserService _userService;
        private readonly IDataService _dataService;
        public DBWrapper(IRabbitMQService rabbitMQService, IUserService userService, IDataService dataService)
        {
            _rabbitMQService = rabbitMQService;
            _userService = userService;
            _dataService = dataService;
        }
        public void Execute(int count = 100)
        {
            var users = _userService.GetUsers(count);
            var countuser = 1;
			Console.WriteLine("---------------------------------------------------------------------------------");
			Console.WriteLine("--No--------------Email----------------------Size---------------------Time-------");
			foreach (var user in users)
            {
                user.Sendtime = DateTime.UtcNow;
                var serializedMessage = JsonConvert.SerializeObject(user);
                var size = Encoding.UTF8.GetByteCount(serializedMessage);
                var res = _dataService.InsertData(new DataQueuing { Info = serializedMessage, Size = size });

				user.Sendtime = DateTime.UtcNow;
				var serializedMessage1 = JsonConvert.SerializeObject(user);
				var size1 = Encoding.UTF8.GetByteCount(serializedMessage1);
				Console.WriteLine($"--{countuser++}---------{user.Email}----------{size1}-------{user.Sendtime}----");
				_rabbitMQService.SendMessage(serializedMessage1);
            }
        }
    }
}
