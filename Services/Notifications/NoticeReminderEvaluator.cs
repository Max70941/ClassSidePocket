using System;
using ClassSidePocket.Models;

namespace ClassSidePocket.Services.Notifications;

/// <summary>
/// 通知事项「每节课下课循环提醒」的判定逻辑，全部是纯函数（输入条件 → 输出结论），
/// 不碰 UI、不碰提醒系统，方便无头/单测验证。
/// <para>
/// 语义：一条通知事项可以设置为每节课下课提醒一次，直到某个结束条件为止——
/// 三种结束方式见 <see cref="NoticeEndMode"/>；「明天仍然提醒」不勾选时只在
/// 首次生效的那一天循环，之后通知仍留在列表里但不再自动提醒。
/// </para>
/// </summary>
public static class NoticeReminderEvaluator
{
    /// <summary>
    /// 一条通知在「第 <paramref name="period"/> 节课刚下课、当前时刻 <paramref name="now"/>」时点的判定结论。
    /// </summary>
    public sealed record Evaluation
    {
        /// <summary>这一节下课要不要发提醒。</summary>
        public bool ShouldRemind { get; init; }

        /// <summary>今天的循环已经结束（不再提醒）。跨天是否恢复由 RepeatDaily 决定。</summary>
        public bool FinishedToday { get; init; }

        /// <summary>这条通知的循环提醒今天整体无效（非每日通知且不是生效日）。</summary>
        public bool Expired { get; init; }

        /// <summary>生效的结束方式与值（跟随默认已解析展开）。</summary>
        public NoticeEndMode EffectiveMode { get; init; }

        /// <summary>生效的结束值（节数字符串或 HH:mm）。</summary>
        public string EffectiveValue { get; init; } = "";

        /// <summary>给人看的一句话摘要，如「每节课下课提醒 · 直到第 5 节课」。</summary>
        public string Summary { get; init; } = "";
    }

    /// <summary>
    /// 判定一条通知当前是否需要发下课循环提醒。<b>不修改</b> item 的任何字段
    /// （调用方负责跨天重置与计数 +1），可以随便调。
    /// </summary>
    public static Evaluation Evaluate(NoticeItem item, NoticeSettings defaults, int period, DateTime now)
    {
        var today = now.ToString("yyyy-MM-dd");

        // 解析生效的结束方式：跟随默认 → 设置页的默认节数（形式固定为「直到第 N 节课」）。
        // 注意语义区分：跟随默认且默认为 0 = 不启用循环提醒；
        // 用户显式选「直到第 0 节课」= 全天每节课都提醒。
        var mode = (NoticeEndMode)item.EndMode;
        var value = item.EndValue;
        if (mode == NoticeEndMode.FollowDefault)
        {
            var defaultPeriods = defaults.DefaultStopAfterPeriod;
            if (defaultPeriods <= 0)
            {
                return new Evaluation
                {
                    EffectiveMode = NoticeEndMode.UntilPeriod,
                    EffectiveValue = "",
                    Summary = "未启用循环提醒（跟随默认）"
                };
            }

            mode = NoticeEndMode.UntilPeriod;
            value = defaultPeriods.ToString();
        }

        var summary = Describe(mode, value);

        // 循环提醒根本没启用（默认节数为 0 且本条跟随默认）
        if (string.IsNullOrEmpty(value))
        {
            return new Evaluation { EffectiveMode = mode, EffectiveValue = value, Summary = summary };
        }

        // 非每日通知：只在首次生效的那一天循环，其余日期整体跳过
        if (!item.RepeatDaily && item.ReminderDate.Length > 0 && item.ReminderDate != today)
        {
            return new Evaluation
            {
                EffectiveMode = mode,
                EffectiveValue = value,
                Expired = true,
                Summary = summary
            };
        }

        switch (mode)
        {
            case NoticeEndMode.UntilPeriod:
            {
                // value 已在迁移里保证是 0..20 的整数；0 = 全天每节课都提醒
                var stop = int.TryParse(value, out var n) ? n : 0;
                var remind = stop <= 0 || period <= stop;
                return new Evaluation
                {
                    ShouldRemind = remind,
                    FinishedToday = !remind,
                    EffectiveMode = mode,
                    EffectiveValue = value,
                    Summary = summary
                };
            }

            case NoticeEndMode.AfterPeriods:
            {
                // 相对计数：今天已提醒 N 次后结束
                var total = int.TryParse(value, out var n) ? n : 0;
                var remind = item.TodayRemindedCount < total;
                return new Evaluation
                {
                    ShouldRemind = remind,
                    FinishedToday = !remind,
                    EffectiveMode = mode,
                    EffectiveValue = value,
                    Summary = summary
                };
            }

            case NoticeEndMode.UntilTime:
            {
                // 「直到 HH:mm 前」：当前时刻不超过它就继续提醒
                var remind = TimeSpan.TryParse(value, out var end)
                    ? now.TimeOfDay <= end
                    : false;
                return new Evaluation
                {
                    ShouldRemind = remind,
                    FinishedToday = !remind,
                    EffectiveMode = mode,
                    EffectiveValue = value,
                    Summary = summary
                };
            }

            default:
                return new Evaluation { EffectiveMode = mode, EffectiveValue = value, Summary = summary };
        }
    }

    /// <summary>结束条件的一句话摘要（不判断是否启用）。</summary>
    public static string Describe(NoticeEndMode mode, string value)
    {
        return mode switch
        {
            NoticeEndMode.FollowDefault => "跟随设置页默认",
            NoticeEndMode.UntilPeriod => int.TryParse(value, out var n) && n > 0
                ? $"每节课下课提醒 · 直到第 {n} 节课"
                : "每节课下课提醒 · 全天",
            NoticeEndMode.AfterPeriods => $"每节课下课提醒 · 在 {value} 节课后结束",
            NoticeEndMode.UntilTime => $"每节课下课提醒 · 直到 {value} 前",
            _ => ""
        };
    }

    /// <summary>列表项时间旁边的小徽标文案（短版摘要）。value 为空表示未启用循环提醒，返回空串。</summary>
    public static string DescribeShort(NoticeEndMode mode, string value)
    {
        if (mode == NoticeEndMode.FollowDefault)
        {
            // 跟随默认由调用方先展开，这里防御一下
            return "";
        }

        return mode switch
        {
            NoticeEndMode.UntilPeriod => int.TryParse(value, out var n) && n > 0
                ? $"· ⟳到第 {n} 节"
                : "· ⟳全天提醒",
            NoticeEndMode.AfterPeriods => $"· ⟳{value} 节后止",
            NoticeEndMode.UntilTime => $"· ⟳到 {value} 前",
            _ => ""
        };
    }
}
