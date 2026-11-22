using System;
using System.Reflection;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Core.Models.Weather;
using ClassIsland.Shared;

namespace ClassSidePocket.Services.Weather;

/// <summary>
/// 一次天气读取的结果。
/// </summary>
/// <param name="Available">是否读到了有效数据。</param>
/// <param name="City">城市名，可能为空。</param>
/// <param name="Text">天气文字，例如“多云”。</param>
/// <param name="Temperature">温度，例如“18°C”。</param>
/// <param name="Icon">用于显示的简单符号。</param>
/// <param name="Detail">体感 / 湿度之类的补充信息。</param>
public readonly record struct WeatherSnapshot(
    bool Available,
    string City,
    string Text,
    string Temperature,
    string Icon,
    string Detail)
{
    public static readonly WeatherSnapshot Empty = new(false, "", "", "", "", "");
}

/// <summary>
/// 读取 ClassIsland 当前的天气。
/// <para>
/// ClassIsland 的 <see cref="IWeatherService"/> 接口本身不暴露天气数据，
/// 当前天气保存在主程序设置（<c>Settings.LastWeatherInfo</c>）里。
/// 这里通过反射沿着 WeatherService → SettingsService → Settings 取值，
/// 任何一步取不到都安静地返回空结果，不影响侧边栏本身的显示。
/// </para>
/// </summary>
public static class WeatherReader
{
    private const BindingFlags Flags =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public static WeatherSnapshot Read()
    {
        try
        {
            var service = IAppHost.GetService<IWeatherService>();
            if (service is null)
            {
                return WeatherSnapshot.Empty;
            }

            // WeatherService.SettingsService → SettingsService.Settings
            var settingsService = GetProperty(service, "SettingsService");
            var settings = GetProperty(settingsService, "Settings") ?? GetProperty(service, "Settings");

            var info = GetProperty(settings, "LastWeatherInfo") as WeatherInfo
                       ?? GetProperty(service, "LastWeatherInfo") as WeatherInfo
                       ?? GetProperty(service, "WeatherInfo") as WeatherInfo
                       ?? GetProperty(service, "Weather") as WeatherInfo;

            if (info is null)
            {
                return WeatherSnapshot.Empty;
            }

            var code = info.Current.Weather ?? "";
            var text = string.IsNullOrWhiteSpace(code) ? "" : SafeWeatherText(service, code);
            var temperature = info.Current.Temperature?.ToString() ?? "";
            var city = GetProperty(settings, "CityName") as string ?? "";

            if (string.IsNullOrWhiteSpace(text) && string.IsNullOrWhiteSpace(temperature))
            {
                return WeatherSnapshot.Empty;
            }

            var detailParts = new System.Collections.Generic.List<string>();
            var feels = info.Current.FeelsLike?.ToString();
            if (!string.IsNullOrWhiteSpace(feels))
            {
                detailParts.Add($"体感 {feels}");
            }

            var humidity = info.Current.Humidity;
            if (humidity is not null && !string.IsNullOrWhiteSpace(humidity.Value))
            {
                detailParts.Add($"湿度 {humidity}");
            }

            return new WeatherSnapshot(
                true,
                city.Trim(),
                text,
                temperature,
                IconFor(code),
                string.Join(" · ", detailParts));
        }
        catch
        {
            return WeatherSnapshot.Empty;
        }
    }

    private static string SafeWeatherText(IWeatherService service, string code)
    {
        try
        {
            return service.GetWeatherTextByCode(code) ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static object? GetProperty(object? target, string name)
    {
        if (target is null)
        {
            return null;
        }

        try
        {
            return target.GetType().GetProperty(name, Flags)?.GetValue(target);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 小米天气代码 → 一个直观的表情符号，避免为了几个图标再打包资源。
    /// </summary>
    private static string IconFor(string code) => code switch
    {
        "0" => "☀️",
        "1" => "⛅",
        "2" => "☁️",
        "3" or "4" or "5" => "⛈️",
        "6" or "19" => "🌧️",
        "7" or "8" or "9" or "10" or "11" or "12" or "21" or "22" or "23" or "24" or "25" => "🌧️",
        "13" or "14" or "15" or "16" or "17" or "26" or "27" or "28" => "❄️",
        "18" or "53" => "🌫️",
        "20" or "29" or "30" or "31" => "🌪️",
        _ => "🌡️"
    };
}
