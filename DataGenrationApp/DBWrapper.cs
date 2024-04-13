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
        public void Execute(int count = 1)
        {
            var users = _userService.GetUsers(count);
            foreach (var user in users)
            {
                var serializedMessage = JsonConvert.SerializeObject(user);
                var size = Encoding.UTF8.GetByteCount(serializedMessage);
                var res = _dataService.InsertData(new DataQueuing { Info = serializedMessage, Size = size });
                _rabbitMQService.SendMessage(serializedMessage);
            }
        }
    }
}
