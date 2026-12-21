using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Shared.Enums;
using ClassIsland.Shared.Models.Profile;
using ClassSidePocket.Models;

namespace ClassSidePocket.Cards.Timetable;

/// <summary>一行课表的状态。</summary>
public enum TimetableRowState
{
    /// <summary>已经结束。</summary>
    Past,

    /// <summary>正在上的课 / 正在进行的课间。</summary>
    Current,

    /// <summary>还没开始。</summary>
    Future
}

/// <summary>课表中的一行：一节课或一个课间。</summary>
public sealed class TimetableRow
{
    /// <summary>节次号；课间行 = 0。</summary>
    public int Period { get; init; }

    /// <summary>是否课间行。</summary>
    public bool IsBreak { get; init; }

    /// <summary>科目全称 / 课间名。</summary>
    public string Title { get; init; } = "";

    /// <summary>科目简称（档案里的 Initial）；课间行留空。</summary>
    public string TitleShort { get; init; } = "";

    public TimeSpan Start { get; init; }

    public TimeSpan End { get; init; }

    public TimetableRowState State { get; set; }

    /// <summary>当前进行中的剩余时间（课/课间），其余为 null。</summary>
    public TimeSpan? LeftTime { get; set; }
}

/// <summary>一次课表渲染需要的全部数据，由 <see cref="TimetableDataBuilder"/> 构建纯数据，视图只管画。</summary>
public sealed class TimetableViewModel
{
    /// <summary>有可用课表（false 时视图显示空态）。</summary>
    public bool HasPlan { get; set; }

    /// <summary>课表名（如「高三（2）班 · 周三」）。</summary>
    public string PlanName { get; set; } = "";

    /// <summary>当前显示的是明天课表（放学后 / 空课表切换）。</summary>
    public bool IsTomorrow { get; set; }

    /// <summary>当前时间状态。</summary>
    public TimeState State { get; set; }

    public List<TimetableRow> Rows { get; } = new();

    /// <summary>状态栏一句话（当前节进度 / 课间倒计时 / 已放学）。</summary>
    public string StatusLine { get; set; } = "";

    /// <summary>下一节预告（如「下一节：物理 13:30」），没有为 null。</summary>
    public string? NextLessonText { get; set; }

    /// <summary>科目显示方式是否用简称。</summary>
    public bool UseShortName { get; set; }
    public bool ShowProgress { get; init; } = true;
    public bool ShowBreakCountdown { get; init; } = true;

    /// <summary>
    /// 结构状态码（AdvancedTimeIsland 思路）：只有课表结构层面的量（行集合、当前行位置、
    /// 表头、空态）参与比较。OnTick 用它判断「整建 UI」还是「只刷进度」——
    /// 状态没变时每秒只更新倒计时文本与进度条宽度，不重建控件树。
    /// </summary>
    public string StateCode { get; set; } = "";
}

/// <summary>
/// 课表数据构建：从 ClassIsland 课程服务 / 档案服务抓课表，整理成纯数据。
/// 不碰 UI；视图（完整 / 简洁）只消费 <see cref="TimetableViewModel"/>。
/// </summary>
/// <remarks>
/// 借鉴 AdvancedTimeIsland（GPL-3.0，仅读思路）的三点设计，实现为本项目原创代码：
/// ① 状态码比对刷新：结构没变就不重建 UI；② 放学后按模式切到明天课表；
/// ③ 当前节 / 课间都按「now ∈ [Start, End)」左闭右开区间判定，课间行单独走进度。
/// </remarks>
public static class TimetableDataBuilder
{
    public static TimetableViewModel? Build(
        ILessonsService? lessons,
        IProfileService? profileService,
        TimetableSettings settings,
        DateTime now)
    {
        if (lessons is null)
        {
            return null;
        }

        var vm = BuildRows(lessons.CurrentClassPlan, lessons.CurrentState,
            () => lessons.GetClassPlanByDate(now.Date.AddDays(1), out _), profileService, settings, now);
        if (vm is null) return null;
        vm.StatusLine = BuildStatusLine(lessons, vm, vm.Rows.FindIndex(r => r.State == TimetableRowState.Current));
        vm.NextLessonText = BuildNextLessonText(lessons, vm);
        return vm;
    }

    // 选表和行过滤只使用本次快照，明天的课表按需获取。
    internal static TimetableViewModel? BuildRows(ClassPlan? plan, TimeState state, Func<ClassPlan?> tomorrowPlan,
        IProfileService? profileService, TimetableSettings settings, DateTime now)
    {
        var isTomorrow = false;
        // 0.10.6-dev 修「放学后不切明天课表」：原来只认 CurrentState == AfterSchool，而 CI 只在
        // 当前时刻落在「放学」类型时间项的区间内才报 AfterSchool——很多档案最后一节后没有放学项，
        // 或放学项（如 17:00-17:05）一结束状态就回落，课表永远切不到明天。
        // 补充「今天全部时间项都已结束」作为兜底判定：最后一节下课即视为放学，不依赖放学项。
        var allPassed = AllTimeItemsPassed(
            plan?.ValidTimeLayoutItems.Select(i => i.EndTime) ?? Enumerable.Empty<TimeSpan>(),
            now.TimeOfDay);
        var afterSchool = state == TimeState.AfterSchool || plan is null
            || !plan.IsEnabled || allPassed;
        var todayDisplayable = plan is { IsEnabled: true } && HasDisplayableRows(plan);

        switch (settings.TomorrowMode)
        {
            case 1 when afterSchool:
            case 2 when !todayDisplayable:
                var tomorrow = tomorrowPlan();
                if (tomorrow is { IsEnabled: true } && HasDisplayableRows(tomorrow))
                {
                    plan = tomorrow;
                    isTomorrow = true;
                }
                break;
        }

        if (plan is null || !plan.IsEnabled)
        {
            return null;
        }

        var vm = new TimetableViewModel
        {
            HasPlan = true,
            PlanName = plan.Name,
            IsTomorrow = isTomorrow,
            State = state,
            UseShortName = settings.NameStyle == 1,
            ShowProgress = settings.ShowProgress,
            ShowBreakCountdown = settings.ShowBreakCountdown
        };

        var subjects = profileService?.Profile?.Subjects;

        // ---- 行构建：上课类型现场数节次（与课间提示同口径），课间行可选 ----
        // 0.10.4-dev 修错位：ClassInfo.Index 是 0-based（CI 源码 CurrentTimeLayoutItem
        // 用 Index 直接索引 TimeType==0 的 valid 列表，Index=0 是第一节），
        // 之前用 1-based ordinal 匹配导致第 1 节永远显示第 2 节的科目、首节"消失"。
        var ordinal = 0;
        foreach (var item in plan.ValidTimeLayoutItems)
        {
            if (item.TimeType == 0)
            {
                ordinal++;
                var classInfo = plan.Classes.FirstOrDefault(c => c.Index == ordinal - 1)
                    ?? plan.Classes.FirstOrDefault(c =>
                        c.CurrentTimeLayoutItem.StartTime == item.StartTime &&
                        c.CurrentTimeLayoutItem.EndTime == item.EndTime);
                var subject = classInfo is not null
                    && subjects is not null
                    && subjects.TryGetValue(classInfo.SubjectId, out var s)
                    ? s
                    : null;

                var title = subject?.Name ?? "未知科目";
                var shortTitle = string.IsNullOrWhiteSpace(subject?.Initial) ? title : subject!.Initial;
                vm.Rows.Add(new TimetableRow
                {
                    Period = ordinal,
                    Title = title,
                    TitleShort = shortTitle,
                    Start = item.StartTime,
                    End = item.EndTime
                });
            }
            else if (item.TimeType == 1 && settings.ShowBreakRows)
            {
                vm.Rows.Add(new TimetableRow
                {
                    IsBreak = true,
                    Title = string.IsNullOrWhiteSpace(item.BreakNameText) ? "课间休息" : item.BreakNameText,
                    Start = item.StartTime,
                    End = item.EndTime
                });
            }
            // 其余 TimeType（放学等）不进列表
        }

        // ---- 状态判定：now ∈ [Start, End) 左闭右开（ATI 思路，课间/上课同口径）----
        // 0.10.6-dev 修：明天课表统一按 Future 展示——之前拿今天的时间给明天的行算状态，
        // 放学后明天的整表全部落进 Past（整表变暗；开了「隐藏已结束」后只剩表头）。
        var timeOfDay = now.TimeOfDay;
        var currentIndex = -1;
        for (var i = 0; i < vm.Rows.Count; i++)
        {
            var row = vm.Rows[i];
            if (isTomorrow)
            {
                row.State = TimetableRowState.Future;
                continue;
            }

            if (timeOfDay < row.Start)
            {
                row.State = TimetableRowState.Future;
            }
            else if (timeOfDay >= row.End)
            {
                row.State = TimetableRowState.Past;
            }
            else
            {
                row.State = TimetableRowState.Current;
                row.LeftTime = row.End - timeOfDay;
                currentIndex = i;
            }
        }

        // 课间行缺时间点或区间为空时，用「上一节结束 → 下一节开始」的间隙兜底定位
        if (settings.ShowBreakRows && currentIndex < 0 && vm.State == TimeState.Breaking)
        {
            var prevLesson = vm.Rows.LastOrDefault(r => !r.IsBreak && r.State == TimetableRowState.Past);
            var nextLesson = vm.Rows.FirstOrDefault(r => !r.IsBreak && r.State == TimetableRowState.Future);
            if (prevLesson is not null && nextLesson is not null && timeOfDay < nextLesson.Start)
            {
                var breakRow = vm.Rows.FirstOrDefault(r =>
                    r.IsBreak && r.Start >= prevLesson.End && r.End <= nextLesson.Start)
                    ?? new TimetableRow
                    {
                        IsBreak = true,
                        Title = "课间休息",
                        Start = prevLesson.End,
                        End = nextLesson.Start
                    };
                breakRow.State = TimetableRowState.Current;
                breakRow.LeftTime = nextLesson.Start - timeOfDay;
                var insertAt = vm.Rows.IndexOf(breakRow);
                if (insertAt < 0)
                {
                    vm.Rows.Insert(vm.Rows.IndexOf(nextLesson), breakRow);
                    insertAt = vm.Rows.IndexOf(breakRow);
                }

                currentIndex = insertAt;
            }
        }

        // ---- 隐藏已结束的行（隐藏后 StateCode 里的 index 要按可见序列重算）----
        // 0.10.6-dev：明天课表没有「已结束」的行，不受该开关影响（否则整表会被删空）。
        if (settings.HideFinishedLessons && !isTomorrow)
        {
            var visible = vm.Rows.Where(r => r.State != TimetableRowState.Past).ToList();
            vm.Rows.Clear();
            vm.Rows.AddRange(visible);
            currentIndex = visible.FindIndex(r => r.State == TimetableRowState.Current);
        }

        // ---- 结构状态码：行签名 + 当前行 + 表头 + 空态（不含任何时间量）----
        vm.StateCode = BuildStateCode(vm, currentIndex, settings);
        return vm;
    }

    /// <summary>课表是否有可显示的行（明天课表切换的空态判定）。</summary>
    private static bool HasDisplayableRows(ClassPlan plan) =>
        plan.ValidTimeLayoutItems.Any(i => i.TimeType == 0);

    /// <summary>
    /// 今天所有时间项是否都已结束（最后一项 EndTime ≤ 当前时刻）。没有任何时间项视为已结束
    /// （空课表交给「今天课表为空」模式处理，与 BeforeSchool 的未来项区分开）。
    /// 纯函数，无头测试直接覆盖。
    /// </summary>
    public static bool AllTimeItemsPassed(IEnumerable<TimeSpan> endTimes, TimeSpan timeOfDay)
        => endTimes.All(end => timeOfDay >= end);

    private static string BuildStatusLine(ILessonsService lessons, TimetableViewModel vm, int currentIndex)
    {
        var current = currentIndex >= 0 ? vm.Rows[currentIndex] : null;
        if (vm.IsTomorrow)
        {
            return $"明天课表预览 · {vm.PlanName}";
        }

        return vm.State switch
        {
            TimeState.OnClass when current is { IsBreak: false } =>
                $"第 {current.Period} 节 · 还剩 {FormatLeft(current.LeftTime)}",
            TimeState.Breaking when vm.ShowBreakCountdown && current is { IsBreak: true } =>
                $"课间 · {FormatLeft(current.LeftTime)} 后上下一节",
            TimeState.Breaking => "课间休息",
            TimeState.PrepareOnClass =>
                $"准备上课 · {FormatLeft(lessons.OnClassLeftTime)} 后开始",
            TimeState.AfterSchool => "已放学，今天辛苦了",
            _ => "当前不在课表时段"
        };
    }

    private static string? BuildNextLessonText(ILessonsService lessons, TimetableViewModel vm)
    {
        if (vm.IsTomorrow)
        {
            var first = vm.Rows.FirstOrDefault(r => !r.IsBreak);
            return first is null ? null : $"第一节：{first.Title} {first.Start:hh\\:mm}";
        }

        // 0.10.6-dev 修：先取局部变量判空——CI 在最后一节 / 放学边界上这两个属性
        // 可能是 null 或空项，之前先访问 .StartTime / .Name 再判断，会直接 NRE。
        var nextItem = lessons.NextClassTimeLayoutItem;
        var nextSubject = lessons.NextClassSubject;
        if (vm.State is not (TimeState.OnClass or TimeState.Breaking or TimeState.PrepareOnClass)
            || nextItem is null || nextItem.StartTime == TimeSpan.Zero)
        {
            return null;
        }

        var name = nextSubject?.Name;
        return string.IsNullOrWhiteSpace(name) ? null : $"下一节：{name} {nextItem.StartTime:hh\\:mm}";
    }

    /// <summary>
    /// 结构状态码：行集合逐行拼签名（节次 / 名称 / 起止 / 课间标志）+ 当前行索引 + 表头 + 空态。
    /// 名称变了（换课）、行数变了（切课表）、当前行变了（上下课切换）→ 整建；
    /// 只有倒计时在走 → 不变，视图走轻量刷新。
    /// </summary>
    private static string BuildStateCode(TimetableViewModel vm, int currentIndex, TimetableSettings settings)
    {
        if (!vm.HasPlan)
        {
            return "empty";
        }

        var sb = new StringBuilder();
        sb.Append(vm.IsTomorrow ? "T|" : "N|");
        sb.Append(vm.PlanName).Append('|');
        sb.Append(vm.UseShortName ? 's' : 'f').Append('|');
        sb.Append(settings.HideFinishedLessons ? 'h' : 'a').Append('|');
        sb.Append(settings.ShowBreakRows ? 'b' : 'n').Append('|');
        sb.Append(settings.ShowProgress ? 'p' : '-').Append(settings.ShowBreakCountdown ? 't' : '-');
        sb.Append(currentIndex).Append('|');
        foreach (var row in vm.Rows)
        {
            sb.Append(row.IsBreak ? 'b' : 'c')
                .Append(row.Period)
                .Append(':')
                .Append(row.Title)
                .Append(':')
                .Append(row.Start.Ticks)
                .Append(':')
                .Append(row.End.Ticks)
                .Append(':')
                // 0.10.6-dev：行状态计入签名——结构没变但某行 Past/Future 翻转时也要整建，
                // 否则结束的课保持旧样式直到下一节开始（隐藏已结束关闭时可见）。
                .Append(row.State switch
                {
                    TimetableRowState.Past => 'p',
                    TimetableRowState.Current => 'c',
                    _ => 'f'
                })
                .Append(';');
        }

        return sb.ToString();
    }

    /// <summary>剩余时间格式：超过一小时显示 h:mm:ss，否则 mm:ss。</summary>
    public static string FormatLeft(TimeSpan? left)
    {
        if (left is not { } value || value < TimeSpan.Zero)
        {
            return "--:--";
        }

        return value.TotalHours >= 1
            ? $"{(int)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}"
            : $"{value.Minutes:00}:{value.Seconds:00}";
    }
}
