using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DitaStudio.Core.IO;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Publishing;
using DitaStudio.Presentation.Services;

namespace DitaStudio.Presentation.ViewModels;

/// <summary>
/// Погода у пользователя для правого нижнего угла окна: город определяется по IP один раз и запоминается, погода берётся
/// у Open-Meteo и обновляется каждые 15 минут. Без сети показывается последнее полученное значение с пометкой «данные от …».
/// Сеть — через <c>fetch</c> (подменяется в тестах), записи файлов — через <see cref="AtomicFile"/>.
/// </summary>
public sealed partial class WeatherViewModel : ObservableObject
{
    private const int RefreshMinutes = 15;

    private readonly IUiPlatform _platform;
    private readonly Func<Uri, CancellationToken, Task<string?>> _fetch;
    private readonly string _settingsPath;
    private IUiTimer _timer;
    private Place? _place;
    private WeatherNow? _now;
    private bool _busy;

    private sealed record Place(string City, double Latitude, double Longitude);

    public WeatherViewModel(IUiPlatform platform, Func<Uri, CancellationToken, Task<string?>>? fetch = null, string? settingsPath = null)
    {
        _platform = platform;
        _fetch = fetch ?? HttpFetchAsync;
        _settingsPath = settingsPath ?? DefaultSettingsPath();
        _place = ReadPlace();
        // Первый запрос — через несколько секунд после запуска, чтобы не тормозить старт окна; дальше — раз в 15 минут.
        _timer = platform.CreateTimer(TimeSpan.FromSeconds(3), OnFirstTick);
        _timer.Start();
    }

    private void OnFirstTick()
    {
        _timer.Stop();
        _ = RefreshAsync();
        _timer = _platform.CreateTimer(TimeSpan.FromMinutes(RefreshMinutes), () => _ = RefreshAsync());
        _timer.Start();
    }
    /// <summary>Строка в строке состояния: «Москва · ☀ ясно · +3 °C · ветер 2 м/с».</summary>
    [ObservableProperty]
    private string text = string.Empty;

    /// <summary>Подсказка: город, время наблюдения и состояние данных.</summary>
    [ObservableProperty]
    private string toolTip = string.Empty;

    /// <summary>Погоду не удалось получить ни разу — блок не показывается.</summary>
    [ObservableProperty]
    private bool isVisible = true;

    public static string DefaultSettingsPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DitaStudio", "weather.json");

    /// <summary>Обновление: город (по IP, если ещё не известен) и текущая погода; ошибки сети не стирают прежние данные.</summary>
    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            _place ??= await LocateAsync();
            if (_place is null)
            {
                IsVisible = _now is not null;
                return;
            }

            var json = await _fetch(WeatherData.ForecastUri(_place.Latitude, _place.Longitude), CancellationToken.None);
            if (json is not null && WeatherData.ParseCurrent(json, _place.City, DateTime.Now) is { } now)
            {
                _now = now;
                _place = _place with { City = now.City };
                IsVisible = true;
            }

            if (_now is { } current)
            {
                var stale = current.IsStale(DateTime.Now);
                var observed = current.ObservedAt.ToString("HH:mm");
                _platform.Post(() =>
                {
                    Text = WeatherData.Text(current) + (stale ? Loc.T("Weather_StaleShort") : string.Empty);
                    ToolTip = Loc.T("Weather_ToolTip012", current.City, WeatherData.Icon(current.Code) + " " + WeatherData.Label(current.Code), observed) +
                              (stale ? " " + Loc.T("Weather_Stale") : string.Empty);
                });
            }
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Город по IP; найденное запоминается, чтобы не спрашивать сервис при каждом запуске.</summary>
    private async Task<Place?> LocateAsync()
    {
        var json = await _fetch(WeatherData.LocationUri, CancellationToken.None);
        if (json is null || WeatherData.ParseLocation(json) is not { } found)
        {
            return null;
        }

        var place = new Place(found.City, found.Latitude, found.Longitude);
        WritePlace(place);
        return place;
    }

    private Place? ReadPlace()
    {
        try
        {
            if (!File.Exists(_settingsPath))
            {
                return null;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(_settingsPath));
            var root = document.RootElement;
            return root.TryGetProperty("city", out var city) && root.TryGetProperty("lat", out var lat) &&
                   root.TryGetProperty("lon", out var lon)
                ? new Place(city.GetString() ?? "—", lat.GetDouble(), lon.GetDouble())
                : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void WritePlace(Place place)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            AtomicFile.WriteAllText(_settingsPath,
                JsonSerializer.Serialize(new { city = place.City, lat = place.Latitude, lon = place.Longitude }),
                new System.Text.UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Не записалось — при следующем запуске город определится снова; погоду это не ломает.
        }
    }

    private static async Task<string?> HttpFetchAsync(Uri uri, CancellationToken token)
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("DitaStudio");
            return await client.GetStringAsync(uri, token);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UriFormatException)
        {
            return null;
        }
    }
}
