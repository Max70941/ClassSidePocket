using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using ClassSidePocket.Models;
using ClassSidePocket.Services.Ai;
using ClassSidePocket.Shell.Bridge;

namespace ClassSidePocket.Cards;

/// <summary>
/// 控制面板卡片。做成托盘右键菜单那样的一列入口，点一下直接打开对应的
/// ClassIsland 功能（课表、档案、设置……），也可以添加自己的命令。
/// </summary>
public partial class PanelCard : UserControl, ICard
{
    /// <summary>Target 为这个值时表示一条分隔线。</summary>
    private const string SeparatorTarget = "-";

    private const string ToggleMainTarget = "builtin:toggle-main";
    private const string RestartTarget = "builtin:restart";

    /// <summary>AIIsland 2.0+ 的助手窗口（岛上助手 / 独立窗口，0.10.10.0）。</summary>
    private const string AiIslandAssistantTarget = "builtin:aiisland.assistant";

    /// <summary>AIIsland 2.0+ 的设置页（0.10.10.0）。</summary>
    private const string AiIslandSettingsTarget = "classisland://app/settings/aisettings.aisettingspage";

    /// <summary>跳到本插件在 ClassIsland 设置里的那一页。</summary>
    private const string SettingsPageTarget = "classisland://app/settings/" + PocketPlugin.SettingsPageId;

    private readonly CardContext _ctx;

    public PanelCard(CardContext ctx)
    {
        _ctx = ctx;
        InitializeComponent();
    }

    public string Id => "panel";
    public int LegacyIndex => 2;
    public string Title => "控制面板";
    public string Subtitle => "";
    bool ICard.IsEnabled => _ctx.Plugin.Settings.Features.Panel;
    bool ICard.PreferCompact => false;
    Control ICard.Content => this;

    public void OnActivated()
    {
        // 0.10.10.0：首次打开做一次只读检测——AIIsland 2.0+ 的两个入口才能在这一次就补进面板
        if (AiIslandBridge.Current.Level == AiIslandLevel.Unknown)
        {
            try
            {
                AiIslandBridge.Refresh();
            }
            catch
            {
                // 检测失败不影响面板其它入口
            }
        }

        BuildPanelActions();
    }

    public void OnDeactivated()
    {
    }

    public void OnTick()
    {
    }

    public void OnAnimationTick(double speed)
    {
    }

    public void ReloadSettings() => BuildPanelActions();

    public void OnShutdown()
    {
    }

    private static List<PanelActionItem> CreateDefaultPanelActions()
    {
        var actions = new List<PanelActionItem>
        {
            new() { Title = "显示 / 隐藏主界面", Target = ToggleMainTarget, Glyph = "▣" },
            new() { Title = "", Target = SeparatorTarget },
            new() { Title = "修改课表", Target = "classisland://app/profile/classplans", Glyph = "课" },
            new() { Title = "调整时间表", Target = "classisland://app/profile/timelayouts", Glyph = "时" },
            new() { Title = "管理科目", Target = "classisland://app/profile/subjects", Glyph = "科" },
            new() { Title = "临时调课", Target = "classisland://app/profile/adjustment", Glyph = "调" },
            new() { Title = "", Target = SeparatorTarget },
            new() { Title = "应用设置", Target = "classisland://app/settings", Glyph = "设" },
            new() { Title = "插件管理", Target = "classisland://app/settings/classisland.plugins", Glyph = "插" },
            new() { Title = "设置 ClassSidePocket", Target = SettingsPageTarget, Glyph = "侧" },
            new() { Title = "使用帮助", Target = "classisland://app/helps", Glyph = "?" },
            new() { Title = "", Target = SeparatorTarget },
            new() { Title = "重启 ClassIsland", Target = RestartTarget, Glyph = "↻" }
        };

        InsertAiIslandDefaults(actions);
        return actions;
    }

    /// <summary>
    /// AIIsland 2.0.0.0+ 时预置「助手」「设置」两个入口（0.10.10.0），放在控制面板最前列——
    /// 「打开窗口」是装岛用户的高频动作，排最前；设置紧随其后。
    /// </summary>
    private static void InsertAiIslandDefaults(List<PanelActionItem> actions)
    {
        if (AiIslandBridge.Current.Level != AiIslandLevel.Deep)
        {
            return;
        }

        actions.Insert(0, new PanelActionItem
        {
            Title = "AIIsland 设置",
            Target = AiIslandSettingsTarget,
            Glyph = "AI"
        });
        actions.Insert(0, new PanelActionItem
        {
            Title = "AIIsland 助手",
            Target = AiIslandAssistantTarget,
            Glyph = "岛"
        });
    }

    /// <summary>
    /// 取当前的入口列表。用户没动过时用内置默认列表。
    /// </summary>
    private List<PanelActionItem> GetPanelActions()
    {
        if (_ctx.Plugin.Settings.PanelActions.Count == 0)
        {
            _ctx.Plugin.Settings.PanelActions = CreateDefaultPanelActions();
            _ctx.Plugin.SaveSettings();
        }

        EnsureSettingsEntry();
        EnsureAiIslandEntries();
        return _ctx.Plugin.Settings.PanelActions;
    }

    /// <summary>
    /// AIIsland 2.0.0.0+ 时给已有面板补上两个入口并固定在最前列（老用户升级上来时默认列表不会重建）；
    /// 未安装 / 版本过低时移除这两个入口——「打开窗口」只对 2.0.0.0+ 开放。
    /// </summary>
    private void EnsureAiIslandEntries()
    {
        var actions = _ctx.Plugin.Settings.PanelActions;
        var changed = false;

        if (AiIslandBridge.Current.Level != AiIslandLevel.Deep)
        {
            changed = actions.RemoveAll(x =>
                x.Target == AiIslandAssistantTarget || x.Target == AiIslandSettingsTarget) > 0;
            if (changed)
            {
                _ctx.Plugin.SaveSettings();
            }

            return;
        }

        changed |= MoveOrInsert(actions, AiIslandAssistantTarget, "AIIsland 助手", "岛", 0);
        changed |= MoveOrInsert(actions, AiIslandSettingsTarget, "AIIsland 设置", "AI", 1);

        if (changed)
        {
            _ctx.Plugin.SaveSettings();
        }
    }

    /// <summary>
    /// 把指定入口放到 index 位置：不存在就插入，存在但位置不对就挪过去。
    /// </summary>
    private static bool MoveOrInsert(
        List<PanelActionItem> actions, string target, string title, string glyph, int index)
    {
        var current = actions.FindIndex(x => x.Target == target);
        if (current < 0)
        {
            actions.Insert(Math.Min(index, actions.Count), new PanelActionItem
            {
                Title = title,
                Target = target,
                Glyph = glyph
            });
            return true;
        }

        if (current == index)
        {
            return false;
        }

        var item = actions[current];
        actions.RemoveAt(current);
        actions.Insert(Math.Min(index, actions.Count), item);
        return true;
    }

    private void BuildPanelActions()
    {
        PanelList.Children.Clear();

        foreach (var item in GetPanelActions())
        {
            if (item.Target == SeparatorTarget)
            {
                PanelList.Children.Add(new Border
                {
                    Height = 1,
                    Margin = new Thickness(10, 3, 10, 3),
                    Background = _ctx.GetBrush("SidebarBorderBrush")
                });
                continue;
            }

            PanelList.Children.Add(CreateMenuButton(item));
        }
    }

    private Control CreateMenuButton(PanelActionItem item)
    {
        // 仅替换系统预设字标，保留用户自定义入口的图标。
        var symbol = (item.Target, item.Glyph) switch
        {
            (ToggleMainTarget, "▣") => "\uE7F4",
            ("classisland://app/profile/classplans", "课") => "\uE787",
            ("classisland://app/profile/timelayouts", "时") => "\uE823",
            ("classisland://app/profile/subjects", "科") => "\uE8F1",
            ("classisland://app/profile/adjustment", "调") => "\uE8AB",
            ("classisland://app/settings", "设") or (AiIslandSettingsTarget, "AI") => "\uE713",
            ("classisland://app/settings/classisland.plugins", "插") => "\uE74C",
            (SettingsPageTarget, "侧") => "\uE771",
            ("classisland://app/helps", "?") => "\uE897",
            (RestartTarget, "↻") => "\uE72C",
            (AiIslandAssistantTarget, "岛") => "\uE8BD",
            _ => null
        };
        var useSymbol = OperatingSystem.IsWindows() && symbol is not null;
        var glyph = new TextBlock
        {
            Text = useSymbol ? symbol : string.IsNullOrWhiteSpace(item.Glyph) ? "·" : item.Glyph,
            FontSize = useSymbol ? 16 : 12,
            Foreground = _ctx.GetBrush("SidebarSubtleBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (useSymbol)
            glyph.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
            glyph.FontWeight = FontWeight.Normal;

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("20,*,12") };
        grid.Children.Add(glyph);

        var title = new TextBlock
        {
            Text = item.Target == ToggleMainTarget && HostBridge.GetMainWindow()?.IsVisible == false
                ? "显示主界面"
                : item.Title,
            FontSize = _ctx.GetFontSize("SidebarFontNormal"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = _ctx.GetBrush("SidebarForegroundBrush")
        };
        Grid.SetColumn(title, 1);
        grid.Children.Add(title);

        var chevron = new Avalonia.Controls.Shapes.Path
        {
            Width = 8, Height = 12,
            Data = Geometry.Parse("M2 2L6 6L2 10"),
            Opacity = 0.65,
            IsVisible = item.Target.StartsWith("classisland://", StringComparison.OrdinalIgnoreCase),
            Stroke = _ctx.GetBrush("SidebarSubtleBrush"),
            StrokeThickness = 1.2,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        Grid.SetColumn(chevron, 2);
        grid.Children.Add(chevron);

        var button = new Button { Content = grid, Tag = item };
        button.Classes.Add("menu");
        ToolTip.SetTip(button, string.IsNullOrWhiteSpace(item.Target) ? item.Title : item.Target);

        button.Click += (_, _) => RunPanelAction(item);
        return button;
    }

    private void RunPanelAction(PanelActionItem item)
    {
        try
        {
            switch (item.Target)
            {
                case ToggleMainTarget:
                    _ctx.DisplayPolicy.ToggleMainWindow(msg => _ctx.SetStatus(msg));
                    BuildPanelActions();
                    return;

                case RestartTarget:
                    HostBridge.Restart();
                    _ctx.SetStatus("正在重启 ClassIsland");
                    return;

                case AiIslandAssistantTarget:
                    _ctx.SetStatus(AiIslandBridge.TryOpenAssistantWindow()
                        ? "已打开 AIIsland 助手"
                        : "打不开 AIIsland 助手：未安装 / 未启用 / 版本过低");
                    return;

                case AiIslandSettingsTarget:
                    if (!AiIslandBridge.OpenSettingsPage())
                    {
                        _ctx.SetStatus("打不开 AIIsland 设置页");
                    }

                    return;

                case "":
                    return;
            }

            if (!HostBridge.OpenTarget(item.Target))
            {
                _ctx.SetStatus("目标无效，点「自定义」检查一下");
            }
        }
        catch (Exception ex)
        {
            _ctx.SetStatus($"打开失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 老版本保存的入口列表里没有「设置 ClassSidePocket」，这里补一行，
    /// 让升级上来的用户也能从面板直接进设置页。
    /// </summary>
    private void EnsureSettingsEntry()
    {
        var actions = _ctx.Plugin.Settings.PanelActions;
        if (actions.Count == 0 || actions.Any(x => x.Target == SettingsPageTarget))
        {
            return;
        }

        var index = actions.FindIndex(x => x.Target == "classisland://app/settings/classisland.plugins");
        actions.Insert(index >= 0 ? index + 1 : actions.Count, new PanelActionItem
        {
            Title = "设置 ClassSidePocket",
            Target = SettingsPageTarget,
            Glyph = "侧"
        });
        _ctx.Plugin.SaveSettings();
    }

    #region 自定义入口

    private void EditPanelActions_OnClick(object? sender, RoutedEventArgs e) => OpenPanelEditor();

    private void OpenPanelEditor()
    {
        var body = new StackPanel { Spacing = 6 };
        var actions = GetPanelActions();

        body.Children.Add(_ctx.Sheets.Section("当前条目"));
        body.Children.Add(_ctx.Sheets.Hint("点 × 删除。留空目标可以放一条分隔线。"));

        foreach (var item in actions.ToList())
        {
            var captured = item;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 2, 0, 0) };
            row.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(captured.Title) ? "（分隔线）" : captured.Title,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = _ctx.GetBrush("SidebarForegroundBrush")
            });

            var remove = new Button
            {
                Content = "×",
                Width = 24,
                Height = 24,
                MinHeight = 0,
                Padding = new Thickness(0),
                FontSize = 12,
                CornerRadius = new CornerRadius(12),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = _ctx.GetBrush("CardBrush"),
                BorderThickness = new Thickness(0)
            };
            Grid.SetColumn(remove, 1);
            remove.Click += (_, _) =>
            {
                _ctx.Plugin.Settings.PanelActions.Remove(captured);
                _ctx.Plugin.SaveSettings();
                BuildPanelActions();
                OpenPanelEditor();
            };
            row.Children.Add(remove);
            body.Children.Add(row);
        }

        body.Children.Add(_ctx.Sheets.Section("添加一项"));
        var (titleField, getTitle) = _ctx.Sheets.TextField("名称", "", "例如：打开班级相册");
        var (targetField, getTarget) = _ctx.Sheets.TextField("目标", "", "classisland://… / https://… / D:\\程序.exe");
        var (glyphField, getGlyph) = _ctx.Sheets.TextField("图标字符", "·", "一个字，如 课");
        body.Children.Add(titleField);
        body.Children.Add(targetField);
        body.Children.Add(glyphField);

        var add = new Button
        {
            Content = "添加到面板",
            Height = 32,
            MinHeight = 0,
            FontSize = 12,
            CornerRadius = new CornerRadius(8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Background = _ctx.GetBrush("CardBrush"),
            BorderThickness = new Thickness(0)
        };
        add.Click += (_, _) =>
        {
            var title = getTitle();
            var target = getTarget();
            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(target))
            {
                return;
            }

            _ctx.Plugin.Settings.PanelActions.Add(new PanelActionItem
            {
                Title = title,
                Target = string.IsNullOrWhiteSpace(target) ? SeparatorTarget : target,
                Glyph = string.IsNullOrWhiteSpace(getGlyph()) ? "·" : getGlyph()
            });
            _ctx.Plugin.SaveSettings();
            BuildPanelActions();
            OpenPanelEditor();
        };
        body.Children.Add(add);

        _ctx.Sheets.Open("自定义面板", body, () =>
        {
            _ctx.Plugin.SaveSettings();
            BuildPanelActions();
            _ctx.Sheets.Close();
            _ctx.SetStatus("面板已更新");
        }, "完成", "恢复默认", () =>
        {
            _ctx.Plugin.Settings.PanelActions = CreateDefaultPanelActions();
            _ctx.Plugin.SaveSettings();
            BuildPanelActions();
            OpenPanelEditor();
        });
    }

    #endregion
}
