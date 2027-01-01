using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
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
    private DateTime _calendarDate;
    private int _currentWeek;
    private int _weeks;
    private bool _preferWeek;

    // 布局缓存：UpdateLayoutMode 每秒被时钟 tick 调用（OnTick → UpdateClock），
    // 之前每秒无条件重排日历行高 / 天气显隐，在透明磨砂的侧边栏上放大成频闪。
    // 参数没实际变化时跳过重复赋值（对齐课表卡 StateCode 去重）。
    private bool _layoutPrimed;
    private bool _cachedShowCalendar;
    private bool _cachedCanFitMonth;
    private bool _cachedFull;
    private int _cachedMarkColumn;
    private bool _cachedWeatherVisible;
    private bool _cachedWeatherDetailVisible;
    private bool _cachedTimeHintVisible;
    private double _cachedWeeks;
    private int _cachedCurrentWeek;

    private void SelectWeek(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _preferWeek = true;
        UpdateLayoutMode();
    }

    private void SelectMonth(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _preferWeek = false;
        UpdateLayoutMode();
    }

    private static readonly string[] WeekdayNames =
    {
        "星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六"
    };

    public TimeCard(CardContext ctx)
    {
        _ctx = ctx;
        InitializeComponent();

        SizeChanged += (_, _) => UpdateLayoutMode();
        _weatherTimer.Tick += (_, _) => RefreshWeather();
        _weatherTimer.Start();
        RefreshWeather();
    }

    public string Id => "time";
    public int LegacyIndex => 0;
    public string Title => "时钟";
    public string Subtitle => "";
    bool ICard.IsEnabled => _ctx.Plugin.Settings.Features.Clock;
    bool ICard.PreferCompact => true;
    Control ICard.Content => this;

    public void OnActivated()
    {
        RefreshWeather();
        UpdateClock();
    }

    public void OnDeactivated()
    {
    }

    public void OnTick() => UpdateClock();

    public void OnAnimationTick(double speed)
    {
    }

    public void ReloadSettings() => OnActivated();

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

        if (_calendarDate != now.Date && clock.ShowDate && clock.ShowClock)
            BuildCalendar(now.Date);
        UpdateLayoutMode();
    }

    private void UpdateLayoutMode()
    {
        var clock = _ctx.Plugin.Settings.Clock;
        var showCalendar = clock.ShowClock && clock.ShowDate && Bounds.Width >= 220 && Bounds.Height >= 230;
        var canFitMonth = showCalendar && Bounds.Height >= 198 + 32 * _weeks + Math.Max(0, clock.FontSize - 34);
        var full = showCalendar && !_preferWeek && canFitMonth;
        var markColumn = full ? 2 : 1;
        var space = Bounds.Height >= 135 || !clock.ShowClock;
        var weatherVisible = space && clock.ShowWeather && _weather.Available;
        var weatherDetailVisible = Bounds.Width >= 260 && !string.IsNullOrWhiteSpace(_weather.Detail);
        var timeHintVisible = space && clock.ShowWeather && !_weather.Available;

        // 秒针跳只改文本，不改布局；布局参数没变就跳过赋值，消除每秒重排。
        if (_layoutPrimed &&
            _cachedShowCalendar == showCalendar &&
            _cachedCanFitMonth == canFitMonth &&
            _cachedFull == full &&
            _cachedMarkColumn == markColumn &&
            _cachedWeatherVisible == weatherVisible &&
            _cachedWeatherDetailVisible == weatherDetailVisible &&
            _cachedTimeHintVisible == timeHintVisible &&
            Math.Abs(_cachedWeeks - _weeks) < 0.5 &&
            _cachedCurrentWeek == _currentWeek)
        {
            return;
        }

        _layoutPrimed = true;
        _cachedShowCalendar = showCalendar;
        _cachedCanFitMonth = canFitMonth;
        _cachedFull = full;
        _cachedMarkColumn = markColumn;
        _cachedWeatherVisible = weatherVisible;
        _cachedWeatherDetailVisible = weatherDetailVisible;
        _cachedTimeHintVisible = timeHintVisible;
        _cachedWeeks = _weeks;
        _cachedCurrentWeek = _currentWeek;

        CalendarSection.IsVisible = Calendar.IsVisible = showCalendar;
        if (showCalendar)
        {
            // 月历容不下时只显示本周，给时钟和天气预留空间。
            CalendarModes.IsVisible = canFitMonth;
            Grid.SetColumn(CalendarMark, markColumn);
            for (var row = 1; row <= 6; row++)
                Calendar.RowDefinitions[row].Height = new GridLength((full && row <= _weeks) || row == _currentWeek ? 32 : 0);
        }
        WeatherCard.IsVisible = weatherVisible;
        WeatherDetailText.IsVisible = weatherDetailVisible;
        TimeHintText.IsVisible = timeHintVisible;
    }

    private void BuildCalendar(DateTime today)
    {
        _calendarDate = today;
        CalendarTitle.Text = $"{today.Month} 月";
        Calendar.Children.Clear();
        var first = today.AddDays(1 - today.Day);
        var start = first.AddDays(-(((int)first.DayOfWeek + 6) % 7));
        _currentWeek = (today - start).Days / 7 + 1;
        _weeks = ((first.AddMonths(1) - start).Days + 6) / 7;
        for (var i = 0; i < 7 * (_weeks + 1); i++)
        {
            var heading = i < 7;
            var date = start.AddDays(i - 7);
            var current = !heading && date == today;
            var label = new TextBlock
            {
                Text = heading ? "一二三四五六日"[i].ToString() : date.Day.ToString(),
                FontSize = heading ? 12 : 14,
                FontWeight = current ? FontWeight.Bold : FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Opacity = !heading && date.Month != today.Month ? 0.45 : 1
            };
            label.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable(
                current ? "OnAccentBrush" : heading ? "SidebarSubtleBrush" : "SidebarForegroundBrush"));
            var cell = new Border { Child = label, ClipToBounds = true };
            if (current)
            {
                cell.Width = cell.Height = 28;
                cell.CornerRadius = new CornerRadius(14);
                cell.Bind(Border.BackgroundProperty, this.GetResourceObservable("AccentBrush"));
            }
            Grid.SetRow(cell, i / 7);
            Grid.SetColumn(cell, i % 7);
            Calendar.Children.Add(cell);
        }
    }

    /// <summary>
    /// 读取 ClassIsland 当前天气并更新界面。读不到就隐藏天气卡片并给出提示。
    /// </summary>
    private void RefreshWeather()
    {
        _weather = _ctx.Plugin.Settings.Clock.ShowWeather ? WeatherReader.Read() : WeatherSnapshot.Empty;
        ApplyWeatherUi();
    }

    private void ApplyWeatherUi()
    {
        UpdateLayoutMode();
        if (!_weather.Available)
        {
            TimeHintText.Text = "可在 ClassIsland 天气设置中刷新天气";
            return;
        }

        WeatherIconText.Text = _weather.Icon;
        WeatherText.Text = string.IsNullOrWhiteSpace(_weather.City)
            ? _weather.Text
            : $"{_weather.City} · {_weather.Text}";
        WeatherTempText.Text = _weather.Temperature;
        WeatherDetailText.Text = _weather.Detail;
    }
}
