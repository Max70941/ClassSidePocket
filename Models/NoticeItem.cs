using System;
using System.Text.Json.Serialization;

namespace ClassSidePocket.Models;

/// <summary>
/// 一条「通知事项」/「事件」。既显示在侧边栏里，也可以发送到 ClassIsland 的提醒系统。
/// </summary>
public class NoticeItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>事项文字。</summary>
    public string Text { get; set; } = "";

    /// <summary>创建时间，直接存成字符串，省得处理时区。</summary>
    public string CreatedAt { get; set; } = DateTime.Now.ToString("MM-dd HH:mm");

    /// <summary>
    /// 事项对应的时间（HH:mm）。留空表示没单独设置，界面上显示创建时间。
    /// </summary>
    public string Time { get; set; } = "";

    /// <summary>
    /// 下课循环提醒的结束方式：<see cref="NoticeEndMode"/>。
    /// 0 = 跟随设置页默认（<see cref="NoticeSettings.DefaultStopAfterPeriod"/>）。
    /// </summary>
    public int EndMode { get; set; }

    /// <summary>
    /// 结束值：<see cref="NoticeEndMode.UntilPeriod"/> / <see cref="NoticeEndMode.AfterPeriods"/> 存节数，
    /// <see cref="NoticeEndMode.UntilTime"/> 存 "HH:mm"。跟随默认时留空。
    /// </summary>
    public string EndValue { get; set; } = "";

    /// <summary>
    /// 今天的循环提醒结束后，明天是否继续按同样的结束条件提醒。
    /// 不勾选时，循环提醒只在首次生效的那一天有效，之后通知仍留在列表里但不再自动提醒。
    /// </summary>
    public bool RepeatDaily { get; set; }

    /// <summary>当前循环提醒生效的日期（yyyy-MM-dd），跨天判断与重置用。空 = 还没被循环提醒触碰过。</summary>
    public string ReminderDate { get; set; } = "";

    /// <summary>今天已经发过的循环提醒次数（"在 N 节课后" 的相对计数用），跨天随 <see cref="ReminderDate"/> 重置。</summary>
    public int TodayRemindedCount { get; set; }

    /// <summary>
    /// 界面上显示的时间：设置过就用设置的时间，否则用创建时间。
    /// </summary>
    [JsonIgnore]
    public string DisplayTime => string.IsNullOrWhiteSpace(Time) ? CreatedAt : Time;
}

/// <summary>
/// 通知事项「每节课下课循环提醒」的结束方式。
/// </summary>
public enum NoticeEndMode
{
    /// <summary>跟随设置页默认值（<see cref="NoticeSettings.DefaultStopAfterPeriod"/>）。</summary>
    FollowDefault = 0,

    /// <summary>提醒直到第 N 节课下课（含），0 = 全天每节课下课都提醒。</summary>
    UntilPeriod = 1,

    /// <summary>每节课下课提醒一次，共 N 节课后结束（相对计数，不看绝对节数）。</summary>
    AfterPeriods = 2,

    /// <summary>提醒直到 HH:mm 前，之后不再提醒。</summary>
    UntilTime = 3
}

/// <summary>
/// 通知事项的滚动动画方式。
/// </summary>
public enum NoticeAnimation
{
    /// <summary>一直横向滚动。</summary>
    Scroll,

    /// <summary>先打字机逐字显示，全部显示完再横向滚动。</summary>
    TypewriterScroll
}

/// <summary>
/// 通知事项的显示设置。
/// </summary>
public class NoticeSettings
{
    public NoticeAnimation Animation { get; set; } = NoticeAnimation.TypewriterScroll;

    /// <summary>动画速度倍率，0.5 - 3。</summary>
    public double Speed { get; set; } = 1.0;

    /// <summary>在快捷方式 / 面板 / AI / 时间模式底部也显示一行滚动条。</summary>
    public bool ShowTicker { get; set; } = true;

    /// <summary>发布时同时发送到 ClassIsland 的提醒。</summary>
    public bool SendToClassIsland { get; set; } = true;

    /// <summary>每条提醒在屏幕上停留的秒数。</summary>
    public int DisplaySeconds { get; set; } = 6;

    /// <summary>
    /// 新发布通知的默认下课循环提醒结束条件（节数）：每节课下课提醒一次，直到第 N 节课（含）。
    /// 0 = 默认不启用循环提醒，保持旧行为（只在点卡片 / 发布时发一次）。
    /// 每条通知可以在「⋯」里三选一覆盖：直到第 N 节课 / 在 N 节课后 / 直到 HH:MM 前。
    /// </summary>
    public int DefaultStopAfterPeriod { get; set; }

    /// <summary>
    /// 是否使用全屏遮罩提醒。关闭后只显示浮层提醒，不打断当前正在使用的界面。
    /// </summary>
    public bool UseMask { get; set; } = true;

    /// <summary>
    /// 岛上「Pocket 通知」组件的轮换秒数（0.10.4-dev 新增，bug8）：
    /// 多条通知在 ClassIsland 主界面组件上每隔 n 秒换一条显示，2–120。
    /// </summary>
    public int IslandRotateSeconds { get; set; } = 6;
}

/// <summary>
/// 下课提示设置。
/// </summary>
public class ReminderSettings
{
    /// <summary>每节课下课时是否提示。</summary>
    public bool EnableClassEndNotice { get; set; }

    /// <summary>
    /// 提示持续到第几节课下课，0 表示全天都提示。
    /// </summary>
    public int StopAfterPeriod { get; set; }

    /// <summary>
    /// 下课后延迟多少分钟再提示。0 表示下课时立刻提示。
    /// </summary>
    public int DelayMinutes { get; set; }

    /// <summary>
    /// 一条提示重复显示几遍。
    /// </summary>
    public int RepeatCount { get; set; } = 1;

    /// <summary>
    /// 每遍停留的秒数。0 表示沿用「通知事项」里的显示时长。
    /// </summary>
    public int DisplaySeconds { get; set; }

    /// <summary>
    /// 提示文字。支持 {period} 占位符，代表第几节课。
    /// </summary>
    public string Text { get; set; } = "第 {period} 节课下课了，休息一下";
}
