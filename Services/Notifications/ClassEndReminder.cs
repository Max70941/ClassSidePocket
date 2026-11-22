using System;
using ClassIsland.Core.Abstractions.Services;

namespace ClassSidePocket.Services.Notifications;

/// <summary>
/// 下课提示：监听课程服务的「进入课间」事件，告诉窗口刚下课的是第几节。
/// </summary>
public class ClassEndReminder : IDisposable
{
    private readonly ILessonsService _lessons;
    private int _lastClassIndex;

    /// <summary>第几节课下课了。</summary>
    public event Action<int>? ClassEnded;

    public ClassEndReminder(ILessonsService lessons)
    {
        _lessons = lessons;
        _lessons.PostMainTimerTicked += OnTimerTicked;
        _lessons.OnBreakingTime += OnBreakingTime;
    }

    /// <summary>
    /// 主计时器每跳一次记一下当前在第几节，进入课间后就拿这个值当「刚下课的那一节」。
    ///
    /// ClassIsland 2.1.0 的课程服务没有 2.1.2 才引入的 <c>CurrentClassInfo</c>，
    /// 所以这里用「当前时间点」在有效时间点列表里的位置自己数：数到当前位置为止
    /// 有几个上课类型的时间点，就是第几节（课间时得到的是刚下课的那一节）。
    /// </summary>
    private void OnTimerTicked(object? sender, EventArgs e)
    {
        var plan = _lessons.CurrentClassPlan;
        var current = _lessons.CurrentTimeLayoutItem;
        if (plan is null || current is null)
        {
            return;
        }

        // 没有确定当前时间点时会拿到空时间点（起止都是 00:00:00）
        if (current.StartTime == TimeSpan.Zero && current.EndTime == TimeSpan.Zero)
        {
            return;
        }

        var ordinal = 0;
        var found = false;
        foreach (var item in plan.ValidTimeLayoutItems)
        {
            if (item.TimeType == 0)
            {
                ordinal++;
            }

            if (item.StartTime == current.StartTime && item.EndTime == current.EndTime)
            {
                found = true;
                break;
            }
        }

        if (found && ordinal > 0)
        {
            _lastClassIndex = ordinal;
        }
    }

    private void OnBreakingTime(object? sender, EventArgs e)
    {
        if (_lastClassIndex <= 0)
        {
            return;
        }

        ClassEnded?.Invoke(_lastClassIndex);
    }

    public void Dispose()
    {
        _lessons.PostMainTimerTicked -= OnTimerTicked;
        _lessons.OnBreakingTime -= OnBreakingTime;
    }
}
