using System;
using System.Collections.Generic;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ClassSidePocket.Models;
using ClassSidePocket.Services.Duty;

namespace ClassSidePocket.Cards;

/// <summary>
/// 值日生名单卡片：读取 DutyIsland 当前值日表，显示「岗位 + 值日生」。
/// 三种显示模式由 <see cref="DutySettings.DisplayMode"/> 控制：标准 / 极简 / 完整（含明天预览）。
/// 刷新策略与课表卡一致：每秒重读快照，内容变了才重建 UI；读不到就显示空态并引导打开设置。
/// </summary>
public partial class DutyCard : UserControl, ICard
{
    private readonly CardContext _ctx;

    /// <summary>上次渲染的结构码，用于「内容没变就不重建 UI」的去重。</summary>
    private string _lastStateCode = "";

    /// <summary>最近一次快照，供状态栏提示使用。</summary>
    private DutySnapshot _last = DutySnapshot.Empty;

    public DutyCard(CardContext ctx)
    {
        _ctx = ctx;
        InitializeComponent();
        Build();
    }

    public string Id => "duty";

    /// <summary>0.9.6 的 Mode 只用了 0-4，课表占 5；值日生是新增卡片，没有旧编号。</summary>
    public int LegacyIndex => -1;

    public string Title => "值日生";

    public string Subtitle => "新";

    bool ICard.IsEnabled => _ctx.Plugin.Settings.Features.Duty;

    bool ICard.PreferCompact => false;

    Control ICard.Content => this;

    public string? StatusHint => _last.Available
        ? $"值日表：{_last.PlanName}"
        : (_last.Hint.Length > 0 ? _last.Hint : null);

    public void OnActivated() => ForceRebuild();

    public void OnDeactivated()
    {
    }

    /// <summary>每秒一拍：重读快照，结构没变就不动（DutyIsland 值日表变化会在下一拍被捕获）。</summary>
    public void OnTick() => Build();

    public void OnAnimationTick(double speed)
    {
    }

    public void ReloadSettings() => ForceRebuild();

    public void OnShutdown()
    {
    }

    private void ForceRebuild()
    {
        _lastStateCode = "";
        Build();
    }

    private void Build()
    {
        var mode = Math.Clamp(_ctx.Plugin.Settings.Duty.DisplayMode, 0, 2);
        var snapshot = DutyIslandBridge.GetSnapshot(includeTomorrow: mode == 2);
        _last = snapshot;

        var stateCode = BuildStateCode(snapshot, mode);
        if (stateCode == _lastStateCode)
        {
            return;
        }

        _lastStateCode = stateCode;
        Render(snapshot, mode);
    }

    private static string BuildStateCode(DutySnapshot snapshot, int mode)
    {
        var sb = new StringBuilder();
        sb.Append(mode).Append('|').Append(snapshot.Available).Append('|').Append(snapshot.PlanName).Append('|').Append(snapshot.Hint);

        foreach (var day in snapshot.Days)
        {
            sb.Append("|#").Append(day.Label);
            foreach (var job in day.Jobs)
            {
                sb.Append('|').Append(job.Name).Append(':').Append(string.Join(",", job.Workers));
            }
        }

        return sb.ToString();
    }

    private void Render(DutySnapshot snapshot, int mode)
    {
        Host.Children.Clear();
        var compact = mode == 1;

        if (!snapshot.Available)
        {
            Host.Children.Add(BuildEmpty(snapshot.Hint));
            return;
        }

        Host.Children.Add(BuildTitle(snapshot.PlanName, compact));

        var multiDay = snapshot.Days.Count > 1;
        foreach (var day in snapshot.Days)
        {
            if (multiDay)
            {
                Host.Children.Add(BuildDayHeader(day.Label));
            }

            if (day.Jobs.Count == 0)
            {
                Host.Children.Add(BuildNoJob());
                continue;
            }

            if (compact)
            {
                foreach (var job in day.Jobs)
                {
                    Host.Children.Add(BuildJobCompact(job));
                }
            }
            else
            {
                for (var i = 0; i < day.Jobs.Count; i++)
                {
                    if (i > 0)
                    {
                        Host.Children.Add(new Border
                        {
                            Height = 1,
                            Margin = new Thickness(4, 0),
                            Background = _ctx.GetBrush("SidebarBorderBrush")
                        });
                    }

                    Host.Children.Add(BuildJobRow(day.Jobs[i], mode));
                }
            }
        }
    }

    private Control BuildTitle(string planName, bool compact)
    {
        var title = new TextBlock
        {
            Text = planName,
            FontSize = _ctx.GetFontSize("SidebarFontLarge"),
            FontWeight = FontWeight.Bold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = _ctx.GetBrush("SidebarForegroundBrush"),
            Margin = new Thickness(4, 0, 0, 8)
        };

        if (compact)
        {
            return title;
        }

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(title);

        var settingsBtn = new Button
        {
            Content = "设置",
            Classes = { "icon" },
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 8)
        };
        ToolTip.SetTip(settingsBtn, "打开 DutyIsland 设置");
        settingsBtn.Click += (_, _) => DutyIslandBridge.OpenSettingsPage();
        Grid.SetColumn(settingsBtn, 1);
        grid.Children.Add(settingsBtn);

        return grid;
    }

    private Control BuildEmpty(string hint)
    {
        var panel = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(0, 20, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center
        };

        panel.Children.Add(new TextBlock
        {
            Text = "值日生名单",
            FontSize = _ctx.GetFontSize("SidebarFontLarge"),
            FontWeight = FontWeight.Bold,
            TextAlignment = TextAlignment.Center,
            Foreground = _ctx.GetBrush("SidebarForegroundBrush")
        });

        panel.Children.Add(new TextBlock
        {
            Text = hint,
            FontSize = _ctx.GetFontSize("SidebarFontSmall"),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 230,
            Foreground = _ctx.GetBrush("SidebarSubtleBrush")
        });

        var open = new Button
        {
            Content = "打开 DutyIsland 设置",
            Classes = { "pill", "primary" },
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0)
        };
        open.Click += (_, _) => DutyIslandBridge.OpenSettingsPage();
        panel.Children.Add(open);

        return panel;
    }

    private Control BuildDayHeader(string label)
    {
        return new TextBlock
        {
            Text = label,
            FontSize = _ctx.GetFontSize("SidebarFontSmall"),
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(4, 12, 0, 4),
            Foreground = _ctx.GetBrush("SidebarSubtleBrush")
        };
    }

    private Control BuildNoJob()
    {
        return new TextBlock
        {
            Text = "无值日安排",
            FontSize = _ctx.GetFontSize("SidebarFontSmall"),
            Margin = new Thickness(4, 2, 0, 2),
            Foreground = _ctx.GetBrush("SidebarSubtleBrush")
        };
    }

    /// <summary>标准 / 完整档：一行「岗位名（左） · 值日生（右）」。完整档未排班灰显。</summary>
    private Control BuildJobRow(DutyJob job, int mode)
    {
        var noWorkers = !job.HasWorkers;
        var dim = noWorkers || (mode == 2 && job.Understaffed);

        var name = new TextBlock
        {
            Text = job.Name,
            FontSize = _ctx.GetFontSize("SidebarFontNormal"),
            FontWeight = dim ? FontWeight.Normal : FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = dim ? _ctx.GetBrush("SidebarSubtleBrush") : _ctx.GetBrush("SidebarForegroundBrush")
        };

        var workerText = job.HasWorkers ? string.Join("、", job.Workers) : "未排";
        var worker = new TextBlock
        {
            Text = workerText,
            FontSize = _ctx.GetFontSize("SidebarFontNormal"),
            FontWeight = job.HasWorkers ? FontWeight.Bold : FontWeight.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(12, 0, 0, 0),
            Foreground = job.HasWorkers ? _ctx.GetBrush("SidebarForegroundBrush") : _ctx.GetBrush("SidebarSubtleBrush")
        };

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(4, 7, 4, 7)
        };
        grid.Children.Add(name);
        Grid.SetColumn(worker, 1);
        grid.Children.Add(worker);

        return grid;
    }

    /// <summary>极简档：单行「岗位 · 值日生」，未排班整行次要色。</summary>
    private Control BuildJobCompact(DutyJob job)
    {
        var noWorkers = !job.HasWorkers;
        var text = noWorkers
            ? $"{job.Name} · 未排"
            : $"{job.Name} · {string.Join("、", job.Workers)}";

        return new TextBlock
        {
            Text = text,
            FontSize = _ctx.GetFontSize("SidebarFontNormal"),
            FontWeight = noWorkers ? FontWeight.Normal : FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(4, 4, 4, 4),
            Foreground = noWorkers ? _ctx.GetBrush("SidebarSubtleBrush") : _ctx.GetBrush("SidebarForegroundBrush")
        };
    }
}
