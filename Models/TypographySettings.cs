namespace ClassSidePocket.Models;

/// <summary>
/// 字体与字号设置。
/// </summary>
public class TypographySettings
{
    /// <summary>
    /// 字体名，例如“微软雅黑”。留空表示跟随 ClassIsland 的字体。
    /// </summary>
    public string FontFamily { get; set; } = "";

    /// <summary>卡片文字的 #RRGGBB 或 #AARRGGBB 色值，空字符串跟随主题。</summary>
    public string FontColor { get; set; } = "";

    public static bool TryFontColor(string? text, out Avalonia.Media.Color color)
    {
        color = default;
        return text is { Length: 7 or 9 } && text[0] == '#' && Avalonia.Media.Color.TryParse(text, out color);
    }

    public static string FormatFontColor(Avalonia.Media.Color color) =>
        color.A == 255 ? $"#{color.R:X2}{color.G:X2}{color.B:X2}" : $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";

    /// <summary>
    /// 基准字号（DIP）。窗口里大部分文字按这个字号缩放。
    /// </summary>
    public double FontSize { get; set; } = 14;
}

/// <summary>
/// 时间面板（以及收起后的小按钮）的显示设置。
/// </summary>
public class ClockSettings
{
    /// <summary>是否在「时间」面板里显示时间。</summary>
    public bool ShowClock { get; set; } = true;

    /// <summary>是否使用 24 小时制。</summary>
    public bool Use24Hour { get; set; } = true;

    /// <summary>是否显示秒。</summary>
    public bool ShowSeconds { get; set; } = true;

    /// <summary>是否显示年月日。</summary>
    public bool ShowDate { get; set; } = true;

    /// <summary>是否显示星期。</summary>
    public bool ShowWeekday { get; set; } = true;

    /// <summary>是否在时间面板下方显示 ClassIsland 当前的天气。</summary>
    public bool ShowWeather { get; set; } = true;

    /// <summary>
    /// 是否在时钟下方显示课程信息（下一节科目与开始时间）。
    /// 0.10-dev 新增（v8 迁移）。
    /// </summary>
    public bool ShowNextLesson { get; set; }

    /// <summary>时间字号（DIP）。</summary>
    public double FontSize { get; set; } = 34;

    /// <summary>日期 / 星期字号（DIP）。</summary>
    public double DateFontSize { get; set; } = 13;

    /// <summary>天气字号（DIP）。</summary>
    public double WeatherFontSize { get; set; } = 12;

    /// <summary>收起成小按钮时，按钮上是否显示时间。</summary>
    public bool ShowWhenCollapsed { get; set; } = true;
}
