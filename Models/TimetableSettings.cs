namespace ClassSidePocket.Models;

/// <summary>
/// 课表卡片的显示设置。
/// </summary>
/// <remarks>
/// 0.10-dev 新增（v8 迁移）。完整 / 简洁两种视图都归属「课表类」：
/// 完整视图（<see cref="ShowFullTimetable"/> = true）使用专用窗口尺寸展示全天节次；
/// 简洁视图跟随主设置的窗口大小（含最简大小模式），0.10.1 继续增强。
/// </remarks>
public class TimetableSettings
{
    /// <summary>完整课表模式的窗口宽度（DIP）。</summary>
    public double TimetableWidth { get; set; } = 360;

    /// <summary>完整课表模式的窗口高度（DIP）。</summary>
    public double TimetableHeight { get; set; } = 620;

    /// <summary>
    /// 在节次之间显示课间休息行。
    /// 0.10.4-dev 默认改为不显示（电教反馈课表太长），迁移 v9 会把旧配置一并置为 false。
    /// </summary>
    public bool ShowBreakRows { get; set; }

    /// <summary>课间行显示距离下一节上课的倒计时。</summary>
    public bool ShowBreakCountdown { get; set; } = true;

    /// <summary>隐藏已经结束的节次（课间行一并隐藏），列表更紧凑。</summary>
    public bool HideFinishedLessons { get; set; }

    /// <summary>科目名显示方式：0 = 全称，1 = 简称（ClassIsland 档案里的首字母缩写）。</summary>
    public int NameStyle { get; set; }

    /// <summary>
    /// 课表字体缩放（0.10.2 新增）：1.0 = 跟随全局字体设置，0.7–1.8 可调。
    /// 旧配置没有该键时反序列化取默认 1.0，行为与 0.10.1 一致，无需迁移。
    /// </summary>
    public double FontScale { get; set; } = 1.0;

    /// <summary>
    /// 当前行进度条（0.10-dev 新增，思路源自 AdvancedTimeIsland 的悬浮课表）：
    /// 正在上的一节课 / 正在进行的课间行内显示实时进度条。
    /// </summary>
    public bool ShowProgress { get; set; } = true;

    /// <summary>
    /// 明天课表显示模式（0.10-dev 新增，思路源自 AdvancedTimeIsland 的悬浮课表）：
    /// 0 = 从不；1 = 放学后显示明天课表；2 = 今天课表为空时显示明天课表。
    /// </summary>
    public int TomorrowMode { get; set; } = 1;
}
