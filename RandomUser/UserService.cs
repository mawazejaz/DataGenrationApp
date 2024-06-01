using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Security.Policy;
using System.Text;
using System.Threading.Tasks;

namespace RandomUser
{
    /// <summary>
    /// Using https://randomuser.me
    /// </summary>
    public interface IUserService
    {
        List<UserService.Result> GetUsers(int take = 1);
    }

    public class UserService : IUserService
    {
        #region Users

        public class Name
        {
            public string Title { get; set; }
            public string First { get; set; }
            public string Last { get; set; }
        }

        public class Street
        {
            public int Number { get; set; }
            public string Name { get; set; }
        }

        public class Coordinates
        {
            public string Latitude { get; set; }
            public string Longitude { get; set; }
        }

        public class Timezone
        {
            public string Offset { get; set; }
            public string Description { get; set; }
        }

        public class Location
        {
            public Street Street { get; set; }
            public string City { get; set; }
            public string State { get; set; }
            public string Country { get; set; }
            public string Postcode { get; set; }
            public Coordinates Coordinates { get; set; }
            public Timezone Timezone { get; set; }
        }

        public class Name2
        {
            public string Title { get; set; }
            public string First { get; set; }
            public string Last { get; set; }
        }

        public class Login
        {
            public string Uuid { get; set; }
            public string Username { get; set; }
            public string Password { get; set; }
            public string Salt { get; set; }
            public string Md5 { get; set; }
            public string Sha1 { get; set; }
            public string Sha256 { get; set; }
        }

        public class Dob
        {
            public DateTime Date { get; set; }
            public int Age { get; set; }
        }

        public class Registered
        {
            public DateTime Date { get; set; }
            public int Age { get; set; }
        }

        public class Picture
        {
            public string Large { get; set; }
            public string Medium { get; set; }
            public string Thumbnail { get; set; }
        }

        public class Id
        {
            public string Name { get; set; }
            public string Value { get; set; }
        }

        public class Result
        {
            public string Number { get; set; }
            public string Gender { get; set; }
            public Name2 Name { get; set; }
            public Location Location { get; set; }
            public string Email { get; set; }
            public Login Login { get; set; }
            public Dob Dob { get; set; }
            public Registered Registered { get; set; }
            public string Phone { get; set; }
            public string Cell { get; set; }
            public Id Id { get; set; }
            public Picture Picture { get; set; }
            public string Nat { get; set; }
            public DateTime Sendtime { get; set; }
        }

        public class Info
        {
            public string Seed { get; set; }
            public int Results { get; set; }
            public int Page { get; set; }
            public string Version { get; set; }
        }

        public class Root
        {
            public List<Result> Results { get; set; }
            public Info Info { get; set; }
        }

        #endregion
        #region Method
        public List<UserService.Result> GetUsers(int take = 1)
        {
            var users = new List<Result>();
            string url = "http://api.randomuser.me/?results=" + take;

            var data = FetchJson(url);

            if (data.Results != null)
            {
                foreach (var item in data.Results)
                {
                    users.Add(item);
                }
            }

            return users;

        }
        #endregion

        #region Private Method
        private static Root FetchJson(string url)
        {
            var data = new Root();

            try
            {
                using (WebClient wc = new WebClient())
                {
                    string json = wc.DownloadString(url);
                    data = Newtonsoft.Json.JsonConvert.DeserializeObject<Root>(json);
                }

            }
            catch (Exception)
            {
                // throw;
            }

            return data;
        }

        #endregion
    }
}