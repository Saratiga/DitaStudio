using System.Globalization;
using System.Text.Json;

namespace DitaStudio.Core.Publishing;

/// <summary>Текущая погода у пользователя: город, температура, ветер и код явления WMO.</summary>
public sealed record WeatherNow(string City, double TemperatureC, double WindMs, int Code, DateTime ObservedAt)
{
    /// <summary>Погода устарела (последнее обновление было больше <paramref name="minutes"/> назад) — данные могли измениться.</summary>
    public bool IsStale(DateTime now, int minutes = 45) => (now - ObservedAt).TotalMinutes > minutes;
}

/// <summary>
/// Погода по данным Open-Meteo: разбор ответа, знак и подпись явления по коду WMO, текст для строки состояния.
/// Сети здесь нет — её приносит вызывающий, поэтому разбор проверяется без интернета.
/// </summary>
public static class WeatherData
{
    /// <summary>Ответ Open-Meteo (<c>/v1/forecast?current=temperature_2m,weather_code,wind_speed_10m&amp;wind_speed_unit=ms</c>).</summary>
    public static WeatherNow? ParseCurrent(string json, string city, DateTime observedAt)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("current", out var current))
            {
                return null;
            }

            var temperature = Number(current, "temperature_2m");
            var wind = Number(current, "wind_speed_10m");
            var code = Number(current, "weather_code");
            return temperature is { } t && code is { } c
                ? new WeatherNow(city, t, wind ?? 0, (int)c, observedAt)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Координаты и город из ответа ip-api (<c>fields=status,city,lat,lon</c>).</summary>
    public static (string City, double Latitude, double Longitude)? ParseLocation(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.TryGetProperty("status", out var status) && status.GetString() == "fail")
            {
                return null;
            }

            var city = root.TryGetProperty("city", out var cityValue) ? cityValue.GetString() : null;
            var latitude = Number(root, "lat");
            var longitude = Number(root, "lon");
            return latitude is { } lat && longitude is { } lon
                ? (string.IsNullOrWhiteSpace(city) ? "—" : city!, lat, lon)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static double? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDouble()
            : null;

    /// <summary>Знак явления по коду WMO (как на сайтах погоды): солнце, облака, дождь, снег, гроза, туман.</summary>
    public static string Icon(int code) => code switch
    {
        0 => "☀",
        1 or 2 => "🌤",
        3 => "☁",
        45 or 48 => "🌫",
        >= 51 and <= 57 => "🌦",
        >= 61 and <= 67 => "🌧",
        >= 71 and <= 77 => "🌨",
        >= 80 and <= 82 => "🌦",
        >= 85 and <= 86 => "🌨",
        95 or 96 or 99 => "⛈",
        _ => "🌡"
    };

    /// <summary>Подпись явления по-русски.</summary>
    public static string Label(int code) => code switch
    {
        0 => "ясно",
        1 => "почти ясно",
        2 => "переменная облачность",
        3 => "облачно",
        45 or 48 => "туман",
        >= 51 and <= 57 => "морось",
        >= 61 and <= 67 => "дождь",
        >= 71 and <= 77 => "снег",
        >= 80 and <= 82 => "ливень",
        >= 85 and <= 86 => "снегопад",
        95 or 96 or 99 => "гроза",
        _ => "погода"
    };

    /// <summary>Строка для строки состояния: «Москва · ☀ ясно · +3 °C · ветер 2 м/с».</summary>
    public static string Text(WeatherNow weather) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{weather.City} · {Icon(weather.Code)} {Label(weather.Code)} · {Temperature(weather.TemperatureC)} · ветер {weather.WindMs:0.#} м/с");

    /// <summary>Температура со знаком: «+3 °C», «−5 °C», «0 °C».</summary>
    public static string Temperature(double celsius) =>
        celsius >= 0.5 ? "+" + celsius.ToString("0", CultureInfo.InvariantCulture) + " °C"
        : celsius <= -0.5 ? "−" + Math.Abs(celsius).ToString("0", CultureInfo.InvariantCulture) + " °C"
        : "0 °C";

    /// <summary>Адрес текущей погоды Open-Meteo для координат.</summary>
    public static Uri ForecastUri(double latitude, double longitude) => new(
        "https://api.open-meteo.com/v1/forecast?latitude=" + latitude.ToString("0.####", CultureInfo.InvariantCulture) +
        "&longitude=" + longitude.ToString("0.####", CultureInfo.InvariantCulture) +
        "&current=temperature_2m,weather_code,wind_speed_10m&wind_speed_unit=ms&timezone=auto");

    /// <summary>Адрес определения города по IP (ip-api: координаты и название города).</summary>
    public static readonly Uri LocationUri = new("http://ip-api.com/json/?fields=status,city,lat,lon&lang=ru");
}
