using System;
using Avalonia.Controls;
using Avalonia.Threading;
using ClassSidePocket.Messaging;
using ClassSidePocket.Services.Weather;

namespace ClassSidePocket.Cards;

/// <summary>
/// 时间卡片：时:分:秒、年月日 + 星期，以及和 ClassIsland 同步的天气。
/// </summary>
public partial class TimeCard : UserControl, ICard
{
    private readonly CardContext _ctx;

    // 天气数据变化不快，20 秒读一次足够，也避免频繁反射
    private readonly DispatcherTimer _weatherTimer = new() { Interval = TimeSpan.FromSeconds(20) };

    private WeatherSnapshot _weather = WeatherSnapshot.Empty;
    private bool _weatherLoaded;

    private static readonly string[] WeekdayNames =
    {
        "星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六"
    };

    public TimeCard(CardContext ctx)
    {
        _ctx = ctx;
        InitializeComponent();

        _weatherTimer.Tick += (_, _) => RefreshWeather();
        _weatherTimer.Start();
        RefreshWeather();
    }

    public string Id => "time";
    public int LegacyIndex => 0;
    public string Title => "主页";
    public string Subtitle => "";
    bool ICard.IsEnabled => _ctx.Plugin.Settings.Features.Clock;
    bool ICard.PreferCompact => true;
    Control ICard.Content => this;

    public void OnActivated() => RefreshWeather();

    public void OnDeactivated()
    {
    }

    public void OnTick() => UpdateClock();

    public void OnAnimationTick(double speed)
    {
    }

    public void ReloadSettings() => RefreshWeather();

    public void OnShutdown() => _weatherTimer.Stop();

    /// <summary>
    /// 刷新时间面板上的时间、日期、星期。
    /// </summary>
    private void UpdateClock()
    {
        var clock = _ctx.Plugin.Settings.Clock;

        // 24 小时制 / 12 小时制、是否带秒，都由设置页控制
        var format = clock.Use24Hour ? "HH:mm" : "h:mm";
        if (clock.ShowSeconds)
        {
            format += ":ss";
        }

        var now = DateTime.Now;

        TimeClockText.Text = now.ToString(format);
        TimeClockText.IsVisible = clock.ShowClock;

        var date = "";
        if (clock.ShowDate)
        {
            date = $"{now:yyyy年M月d日}";
        }

        if (clock.ShowWeekday)
        {
            date = string.IsNullOrEmpty(date)
                ? WeekdayNames[(int)now.DayOfWeek]
                : $"{date}  {WeekdayNames[(int)now.DayOfWeek]}";
        }

        TimeDateText.Text = date;
        TimeDateText.IsVisible = clock.ShowClock && date.Length > 0;

        ApplyWeatherUi();
    }

    /// <summary>
    /// 读取 ClassIsland 当前天气并更新界面。读不到就隐藏天气卡片并给出提示。
    /// </summary>
    private void RefreshWeather()
    {
        if (!_ctx.Plugin.Settings.Clock.ShowWeather)
        {
            _weather = WeatherSnapshot.Empty;
            _weatherLoaded = true;
            ApplyWeatherUi();
            return;
        }

        _weather = WeatherReader.Read();
        _weatherLoaded = true;
        ApplyWeatherUi();
    }

    private void ApplyWeatherUi()
    {
        var clock = _ctx.Plugin.Settings.Clock;

        if (!clock.ShowWeather)
        {
            WeatherCard.IsVisible = false;
            TimeHintText.Text = "天气显示已在设置里关闭";
            return;
        }

        if (!_weather.Available)
        {
            WeatherCard.IsVisible = false;
            TimeHintText.Text = _weatherLoaded
                ? "暂未读到天气，请在 ClassIsland 的天气设置里刷新一次"
                : "正在读取 ClassIsland 的天气…";
            return;
        }

        WeatherCard.IsVisible = true;
        WeatherIconText.Text = _weather.Icon;
        WeatherText.Text = string.IsNullOrWhiteSpace(_weather.City)
            ? _weather.Text
            : $"{_weather.City} · {_weather.Text}";
        WeatherTempText.Text = _weather.Temperature;
        WeatherDetailText.Text = _weather.Detail;
        WeatherDetailText.IsVisible = !string.IsNullOrWhiteSpace(_weather.Detail);
        TimeHintText.Text = "天气同步自 ClassIsland";
    }
}
