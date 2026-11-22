using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ClassSidePocket.Cards.Timetable;

/// <summary>
/// 课表视图接口：把 <see cref="TimetableViewModel"/> 画到指定容器里。
/// 「完整课表」和「简洁课表」是同一课表类别下的两种视图（0.10-dev 预留机制），
/// 新视图实现本接口并在 <see cref="TimetableCard"/> 里注册即可，不需要碰窗口代码。
/// </summary>
public interface ITimetableView
{
    /// <summary>视图标识（如 "timetable-full"）。</summary>
    string Key { get; }

    /// <summary>重建整棵视图树（课表结构变化时调用，调用时机由卡片的 StateCode 比对决定）。</summary>
    void Rebuild(TimetableViewModel data, TimetableViewDeps deps);

    /// <summary>
    /// 轻量刷新（AdvancedTimeIsland 思路）：结构没变时每秒只更新进度条宽度与倒计时文本。
    /// 实现方自行判断；无法轻量处理时可以退化为整建。
    /// </summary>
    void Refresh(TimetableViewModel data, TimetableViewDeps deps);
}

/// <summary>视图渲染依赖：字号、画刷，由卡片传入，视图不直接读设置与主题。</summary>
public sealed record TimetableViewDeps(
    double FontNormal,
    double FontSmall,
    double FontLarge,
    IBrush Foreground,
    IBrush Subtle,
    IBrush CardBackground,
    IBrush Accent,
    IBrush Highlight);

/// <summary>行渲染的共享片段：行容器（高亮底）+ 四列内容 + 可选进度条。</summary>
/// <remarks>
/// 0.10.4-dev 修时间列错位：之前时间列是 <c>Auto</c> 宽且"剩 xx"追加在时间文本里，
/// 当前行文本更长把列撑宽，各行时间左边界参差不齐。现在时间列固定宽度（按字体缩放），
/// "剩 xx"拆到独立第 4 列——非当前行该列为空，时间列永远对齐。
/// </remarks>
internal sealed class TimetableRowView
{
    /// <summary>时间列基准宽（"HH:mm - HH:mm" 在 12px 字号下的宽度 + 余量）。</summary>
    private const double BaseTimeColumnWidth = 96;

    public Border Shell { get; } = new();

    public TextBlock? TimeText { get; private set; }

    public TextBlock? LeftText { get; private set; }

    public Border? Progress { get; private set; }

    public static TimetableRowView Build(TimetableRow row, TimetableViewModel data, TimetableViewDeps deps)
    {
        var view = new TimetableRowView();
        var current = row.State == TimetableRowState.Current;
        var past = row.State == TimetableRowState.Past;

        var title = data.UseShortName && !row.IsBreak && !string.IsNullOrWhiteSpace(row.TitleShort)
            ? row.TitleShort
            : row.Title;

        var periodText = row.IsBreak ? "⏸" : $"{row.Period}";
        var timeText = $"{row.Start:hh\\:mm} - {row.End:hh\\:mm}";
        var leftText = current && row.LeftTime is { } left
            ? $"剩 {TimetableDataBuilder.FormatLeft(left)}"
            : "";

        var titleBlock = new TextBlock
        {
            Text = title,
            FontSize = row.IsBreak ? deps.FontSmall : deps.FontNormal,
            FontWeight = current && !row.IsBreak ? FontWeight.SemiBold : FontWeight.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = deps.Foreground,
            Opacity = past ? 0.45 : current ? 1.0 : 0.85
        };

        // 时间列固定宽（随字体缩放），"剩 xx" 独立列 → 各行时间左边界永远对齐
        var timeColumnWidth = Math.Ceiling(BaseTimeColumnWidth * deps.FontSmall / 12.0);
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"26,*,{timeColumnWidth},Auto"),
            RowDefinitions = new RowDefinitions("Auto,2"),
            Margin = new Thickness(0, 1)
        };

        var periodBlock = new TextBlock
        {
            Text = periodText,
            FontSize = deps.FontSmall,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = deps.Subtle,
            Opacity = past ? 0.45 : current ? 1.0 : 0.7
        };
        grid.Children.Add(periodBlock);

        Grid.SetColumn(titleBlock, 1);
        grid.Children.Add(titleBlock);

        var timeBlock = new TextBlock
        {
            Text = timeText,
            FontSize = deps.FontSmall,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Right,
            Foreground = deps.Subtle,
            Opacity = past ? 0.45 : current ? 1.0 : 0.7
        };
        Grid.SetColumn(timeBlock, 2);
        grid.Children.Add(timeBlock);
        view.TimeText = timeBlock;

        var leftBlock = new TextBlock
        {
            Text = leftText,
            FontSize = deps.FontSmall,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
            FontWeight = current ? FontWeight.SemiBold : FontWeight.Normal,
            Foreground = current ? deps.Accent : deps.Subtle,
            IsVisible = leftText.Length > 0
        };
        Grid.SetColumn(leftBlock, 3);
        grid.Children.Add(leftBlock);
        view.LeftText = leftBlock;

        // 当前行进度条（AdvancedTimeIsland 思路）：承载行底部 2px，Refresh 时只改 Width
        if (current && row.LeftTime is { } span && row.End > row.Start)
        {
            var progress = new Border
            {
                Background = deps.Accent,
                CornerRadius = new CornerRadius(1),
                Height = 2,
                Width = 0,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(26, 1, 0, 0)
            };
            Grid.SetColumn(progress, 0);
            Grid.SetColumnSpan(progress, 3);
            Grid.SetRow(progress, 1);
            grid.Children.Add(progress);
            view.Progress = progress;
        }

        // 当前行高亮底（AdvancedTimeIsland 思路：强调色 × 40% Alpha，不硬编码颜色）
        if (current)
        {
            view.Shell.Background = deps.Highlight;
            view.Shell.CornerRadius = new CornerRadius(4);
            view.Shell.Padding = new Thickness(4, 2);
            view.Shell.Margin = new Thickness(-4, 1, -4, 1);
        }
        else if (row.IsBreak)
        {
            grid.Margin = new Thickness(26, 1, 0, 1);
            titleBlock.Opacity = 0.75;
        }

        view.Shell.Child = grid;
        return view;
    }

    /// <summary>轻量刷新：只改进度条宽度与剩余时间文本（第 4 列独立，不挤时间列）。</summary>
    public void UpdateProgress(TimetableRow row, double hostWidth, TimetableViewDeps deps)
    {
        if (Progress is { } progress && row.LeftTime is { } left && row.End > row.Start)
        {
            var ratio = Math.Clamp(left / (row.End - row.Start), 0.0, 1.0);
            var width = Math.Max(0, hostWidth - 34); // 26 列宽 + 4 边距 × 2 + 2 余量
            progress.Width = Math.Max(0, width * (1 - ratio));
        }

        if (LeftText is { } leftText && row.LeftTime is { } value)
        {
            leftText.Text = $"剩 {TimetableDataBuilder.FormatLeft(value)}";
        }
    }
}

/// <summary>
/// 完整课表视图：全天节次列表（节次号 / 科目 / 起止时间）+ 课间行 + 当前行高亮与进度条。
/// 结构变化时整建；同一节课内每秒走轻量刷新（AdvancedTimeIsland 思路）。
/// </summary>
public sealed class FullTimetableView : ITimetableView
{
    private readonly StackPanel _host;

    private int _currentIndex = -1;
    private bool _isTomorrow;
    private TimetableRowView? _currentRowView;
    private TimetableRow? _currentRow;
    private TextBlock? _statusText;

    public FullTimetableView(StackPanel host) => _host = host;

    public string Key => "timetable-full";

    public void Rebuild(TimetableViewModel data, TimetableViewDeps deps)
    {
        _host.Children.Clear();
        _currentRowView = null;
        _currentRow = null;
        _statusText = null;
        _currentIndex = data.HasPlan ? data.Rows.FindIndex(r => r.State == TimetableRowState.Current) : -1;
        _isTomorrow = data.IsTomorrow;

        if (!data.HasPlan)
        {
            _host.Children.Add(new TextBlock
            {
                Text = "今天没有可用的课表。\n在 ClassIsland 档案里设置好课表后，这里会显示当天的课程安排。",
                FontSize = deps.FontSmall,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 24, 0, 0),
                Foreground = deps.Subtle
            });
            return;
        }

        // 表头：课表名（明天课表加「明天 ·」前缀）
        _host.Children.Add(new TextBlock
        {
            Text = data.IsTomorrow ? $"明天 · {data.PlanName}" : data.PlanName,
            FontSize = deps.FontSmall,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 0, 0, 6),
            Foreground = deps.Subtle
        });

        for (var i = 0; i < data.Rows.Count; i++)
        {
            var rowView = TimetableRowView.Build(data.Rows[i], data, deps);
            if (i == _currentIndex)
            {
                _currentRowView = rowView;
                _currentRow = data.Rows[i];
            }

            _host.Children.Add(rowView.Shell);
        }

        _statusText = new TextBlock
        {
            Text = data.StatusLine,
            FontSize = deps.FontSmall,
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = deps.Subtle
        };
        _host.Children.Add(_statusText);

        // 自动定位到当前节（0.10.4-dev）：整建后把当前行滚进可视区（祖先 ScrollViewer 自动滚动）
        _currentRowView?.Shell.BringIntoView();
    }

    public void Refresh(TimetableViewModel data, TimetableViewDeps deps)
    {
        var index = data.HasPlan ? data.Rows.FindIndex(r => r.State == TimetableRowState.Current) : -1;
        if (index != _currentIndex || data.IsTomorrow != _isTomorrow)
        {
            Rebuild(data, deps);
            return;
        }

        // 同一节课内：只更新进度条与倒计时文本（AdvancedTimeIsland 的 UpdateProgress 语义）
        if (index >= 0 && index < data.Rows.Count && _currentRowView is not null && _currentRow is not null)
        {
            _currentRowView.UpdateProgress(data.Rows[index], _host.Bounds.Width, deps);
        }

        if (_statusText is not null)
        {
            _statusText.Text = data.StatusLine;
        }
    }
}
