using System;
using System.Collections.Generic;
using WeatherNet;
using WeatherNet.Model;

namespace WeatherNetWrapperLib
{
    public class WeatherNetWrapper
    {
        public WeatherCurrent? GetCurrentByCityName(string city, string country)
        {
            try
            {
                var result = Current.GetByCityName(city, country);
                return result.Success ? result.Item : null;
            }
            catch (Exception ex)
            {
                // Log or handle the exception as needed
                Console.WriteLine($"Error fetching current weather by city name: {ex.Message}");
                return null;
            }
        }

        public WeatherCurrent? GetCurrentByCityId(int cityId)
        {
            try
            {
                var result = Current.GetByCityId(cityId);
                return result.Success ? result.Item : null;
            }
            catch (Exception ex)
            {
                // Log or handle the exception as needed
                Console.WriteLine($"Error fetching current weather by city ID: {ex.Message}");
                return null;
            }
        }

        public WeatherCurrent? GetCurrentByCityCoordinates(long latitude, long longitude)
        {
            try
            {
                var result = Current.GetByCoordinates(latitude, longitude);
                return result.Success ? result.Item : null;
            }
            catch (Exception ex)
            {
                // Log or handle the exception as needed
                Console.WriteLine($"Error fetching current weather by coordinates: {ex.Message}");
                return null;
            }
        }

        public List<WeatherForecast>? GetForecastByCityName(string city, string country)
        {
            try
            {
                var result = Forecast.GetByCityName(city, country);
                return result.Success ? result.Items : null;
            }
            catch (Exception ex)
            {
                // Log or handle the exception as needed
                Console.WriteLine($"Error fetching weather forecast by city name: {ex.Message}");
                return null;
            }
        }

        public List<WeatherForecast>? GetForecastByCityId(int cityId)
        {
            try
            {
                var result = Forecast.GetByCityId(cityId);
                return result.Success ? result.Items : null;
            }
            catch (Exception ex)
            {
                // Log or handle the exception as needed
                Console.WriteLine($"Error fetching weather forecast by city ID: {ex.Message}");
                return null;
            }
        }

        public List<WeatherForecast>? GetForecastByCityCoordinates(long latitude, long longitude)
        {
            try
            {
                var result = Forecast.GetByCoordinates(latitude, longitude);
                return result.Success ? result.Items : null;
            }
            catch (Exception ex)
            {
                // Log or handle the exception as needed
                Console.WriteLine($"Error fetching weather forecast by coordinates: {ex.Message}");
                return null;
            }
        }

        public List<WeatherDaily>? GetDailyByCityName(string city, string country, int days)
        {
            try
            {
                var result = Daily.GetByCityName(city, country, days);
                return result.Success ? result.Items : null;
            }
            catch (Exception ex)
            {
                // Log or handle the exception as needed
                Console.WriteLine($"Error fetching daily weather by city name: {ex.Message}");
                return null;
            }
        }

        public List<WeatherDaily>? GetDailyByCityId(int cityId, int days)
        {
            try
            {
                var result = Daily.GetByCityId(cityId, days);
                return result.Success ? result.Items : null;
            }
            catch (Exception ex)
            {
                // Log or handle the exception as needed
                Console.WriteLine($"Error fetching daily weather by city ID: {ex.Message}");
                return null;
            }
        }

        public List<WeatherDaily>? GetDailyByCityCoordinates(long latitude, long longitude, int days)
        {
            try
            {
                var result = Daily.GetByCoordinates(latitude, longitude, days);
                return result.Success ? result.Items : null;
            }
            catch (Exception ex)
            {
                // Log or handle the exception as needed
                Console.WriteLine($"Error fetching daily weather by coordinates: {ex.Message}");
                return null;
            }
        }
    }
}
