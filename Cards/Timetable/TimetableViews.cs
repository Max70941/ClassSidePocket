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

/// <summary>节次、科目和时段固定对齐。当前节在第二行显示进度和倒计时。</summary>
internal sealed class TimetableRowView
{
    /// <summary>时间列基准宽（"HH:mm - HH:mm" 在 12px 字号下的宽度 + 余量）。</summary>
    private const double BaseTimeColumnWidth = 96;

    public Border Shell { get; } = new();

    private TextBlock? _leftText;
    private ScaleTransform? _progress;

    public static TimetableRowView Build(TimetableRow row, TimetableViewModel data, TimetableViewDeps deps)
    {
        var view = new TimetableRowView();
        var current = row.State == TimetableRowState.Current;
        var past = row.State == TimetableRowState.Past;

        var title = data.UseShortName && !row.IsBreak && !string.IsNullOrWhiteSpace(row.TitleShort)
            ? row.TitleShort
            : row.Title;

        var periodText = row.IsBreak ? "·" : $"{row.Period}";
        var timeText = $"{row.Start:hh\\:mm} - {row.End:hh\\:mm}";
        var titleBlock = new TextBlock
        {
            Text = title,
            FontSize = row.IsBreak ? deps.FontSmall : deps.FontNormal,
            FontWeight = current && !row.IsBreak ? FontWeight.Bold : FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = deps.Foreground,
            Opacity = past ? 0.65 : 1.0
        };

        var timeColumnWidth = Math.Ceiling(BaseTimeColumnWidth * deps.FontSmall / 12.0);
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"26,*,{timeColumnWidth}"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            Margin = new Thickness(7, row.IsBreak ? 6 : 10)
        };

        var periodBlock = new TextBlock
        {
            Text = periodText,
            FontSize = deps.FontSmall,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = current ? deps.Accent : deps.Subtle,
            FontWeight = current ? FontWeight.Bold : FontWeight.SemiBold,
            Opacity = past ? 0.65 : 1.0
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
            Opacity = past ? 0.65 : 1.0
        };
        Grid.SetColumn(timeBlock, 2);
        grid.Children.Add(timeBlock);
        var showRemaining = !row.IsBreak || data.ShowBreakCountdown;
        if (current && row.LeftTime != null && row.End > row.Start && (data.ShowProgress || showRemaining))
        {
            var timeline = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 6, 0, 0) };
            if (data.ShowProgress)
            {
                view._progress = new ScaleTransform();
                timeline.Children.Add(new Border
                {
                    Background = deps.Highlight, Height = 4, CornerRadius = new CornerRadius(2),
                    Child = new Border
                    {
                        Background = deps.Accent, CornerRadius = new CornerRadius(2),
                        RenderTransform = view._progress, RenderTransformOrigin = RelativePoint.TopLeft
                    }
                });
            }
            if (showRemaining)
            {
                view._leftText = new TextBlock
                {
                    FontSize = deps.FontSmall, Foreground = deps.Foreground, Margin = new Thickness(10, 0, 0, 0)
                };
                Grid.SetColumn(view._leftText, 1);
                timeline.Children.Add(view._leftText);
            }
            Grid.SetColumn(timeline, 1);
            Grid.SetColumnSpan(timeline, 2);
            Grid.SetRow(timeline, 1);
            grid.Children.Add(timeline);
            view.UpdateProgress(row);
        }

        // 当前行的底色与进度条使用同一强调色。
        if (current)
        {
            view.Shell.Background = deps.Highlight;
            view.Shell.CornerRadius = new CornerRadius(8);
            view.Shell.Margin = new Thickness(0, 3);
        }
        else if (row.IsBreak)
        {
            titleBlock.Opacity = 0.75;
        }

        view.Shell.Child = grid;
        return view;
    }

    /// <summary>轻量刷新：只改进度条宽度与剩余时间文本（第 4 列独立，不挤时间列）。</summary>
    public void UpdateProgress(TimetableRow row)
    {
        if (row.LeftTime is not { } left || row.End <= row.Start) return;
        if (_progress != null)
            _progress.ScaleX = 1 - Math.Clamp(left / (row.End - row.Start), 0.0, 1.0);
        if (_leftText != null)
            _leftText.Text = $"剩 {TimetableDataBuilder.FormatLeft(left)}";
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
                Text = "今天暂无课表\n请在 ClassIsland 档案中设置课程安排",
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
            FontSize = deps.FontLarge,
            FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 4, 0, 8),
            Foreground = deps.Foreground
        });

        for (var i = 0; i < data.Rows.Count; i++)
        {
            var rowView = TimetableRowView.Build(data.Rows[i], data, deps);
            if (i == _currentIndex)
            {
                _currentRowView = rowView;
                _currentRow = data.Rows[i];
            }

            if (i > 0 && i != _currentIndex && i - 1 != _currentIndex)
                _host.Children.Add(new Border
                {
                    Background = deps.Subtle, Opacity = 0.18, Height = 1, Margin = new Thickness(6, 0)
                });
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
            _currentRowView.UpdateProgress(data.Rows[index]);
        }

        if (_statusText is not null)
        {
            _statusText.Text = data.StatusLine;
        }
    }
}
