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
		Task<int> Execute(int count);
	}
	public class DBWrapper : IDBWrapper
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
		public async Task<int> Execute(int count = 100)
		{
			var data = await _dataService.ReadDataAsync();
			//var users = _userService.GetUsers(count);
			//var no = 1;
			//Console.WriteLine("################################################################");
			//Console.WriteLine("Count   --               User                      --  Size");
			//Console.WriteLine("-----------------------------------------------------------------");
			//foreach (var user in users)
			//{
			//	user.Sendtime = DateTime.UtcNow;
			//	var serializedMessage = JsonConvert.SerializeObject(user);
			//	var size = Encoding.UTF8.GetByteCount(serializedMessage);
			//	var res =await  _dataService.InsertDataAsync(new DataQueuing { Info = serializedMessage, Size = size });

			//	user.Sendtime = DateTime.UtcNow;
			//	var serializedMessage2 = JsonConvert.SerializeObject(user);
			//	var size2 = Encoding.UTF8.GetByteCount(serializedMessage);
			//	Console.WriteLine($"{no++}   --               {user.Email}                      --  {size2}");
			//	Console.WriteLine("-----------------------------------------------------------------");

			//	_rabbitMQService.SendMessage(serializedMessage2);

			//}
			return count;
		}
	}
}
