using DitaStudio.Core.Publishing;

namespace DitaStudio.Tests;

// Погода у пользователя: разбор ответа Open-Meteo, знак и подпись явления по коду WMO, строка для состояния, устаревание.
internal static partial class CoreChecks
{
    /// <summary>Погода: разбор ответа, знаки явлений, текст строки состояния, определение города по IP.</summary>
    internal static void WeatherTests()
    {
        Section("Погода");

        var now = new DateTime(2026, 12, 13, 23, 50, 0);
        var forecast = """
            {"latitude":55.75,"longitude":37.62,"current":{"time":"2026-12-13T23:45","temperature_2m":-4.6,
             "weather_code":71,"wind_speed_10m":3.2}}
            """;
        var weather = WeatherData.ParseCurrent(forecast, "Москва", now);
        Check(weather is { Code: 71 } && Math.Abs(weather!.TemperatureC + 4.6) < 0.01 && Math.Abs(weather.WindMs - 3.2) < 0.01,
            "разбор ответа Open-Meteo: температура, ветер и код");
        Check(WeatherData.ParseCurrent("{}", "Москва", now) is null && WeatherData.ParseCurrent("не json", "Москва", now) is null,
            "без блока current или с битым JSON — null");
        Check(WeatherData.Icon(71) == "🌨" && WeatherData.Label(71) == "снег", "код WMO 71 — снег: знак и подпись");
        Check(WeatherData.Icon(0) == "☀" && WeatherData.Label(0) == "ясно", "код 0 — ясно");
        Check(WeatherData.Icon(95) == "⛈" && WeatherData.Label(95) == "гроза", "код 95 — гроза");
        Check(WeatherData.Icon(12345) == "🌡", "неизвестный код — термометр");

        var text = WeatherData.Text(weather!);
        Check(text.StartsWith("Москва · 🌨 снег · ") && text.Contains("−5 °C") && text.Contains("ветер") && text.Contains("м/с"),
            "строка для строки состояния: " + text);
        Check(WeatherData.Temperature(0) == "0 °C" && WeatherData.Temperature(3.4) == "+3 °C" && WeatherData.Temperature(-0.2) == "0 °C",
            "температура со знаком");

        Check(!weather!.IsStale(now.AddMinutes(10)) && weather.IsStale(now.AddMinutes(60)), "устаревшие данные — старше 45 минут");

        var location = WeatherData.ParseLocation("""{"status":"success","city":"Казань","lat":55.79,"lon":49.12}""");
        Check(location is { } place && place.City == "Казань" && Math.Abs(place.Latitude - 55.79) < 0.01, "город по IP: название и координаты");
        Check(WeatherData.ParseLocation("""{"status":"fail","message":"reserved"}""") is null, "неудачное определение — null");

        var uri = WeatherData.ForecastUri(55.75, 37.62);
        Check(uri.Host == "api.open-meteo.com" && uri.Query.Contains("latitude=55.75") && uri.Query.Contains("wind_speed_unit=ms"),
            "адрес прогноза: координаты и единицы ветра");
    }
}
