using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using ClassSidePocket.Models;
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

    public void OnActivated() => BuildPanelActions();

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

    private static List<PanelActionItem> CreateDefaultPanelActions() => new()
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
        return _ctx.Plugin.Settings.PanelActions;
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
                    Margin = new Thickness(8, 5, 8, 5),
                    Background = _ctx.GetBrush("SidebarBorderBrush")
                });
                continue;
            }

            PanelList.Children.Add(CreateMenuButton(item));
        }
    }

    private Control CreateMenuButton(PanelActionItem item)
    {
        var glyph = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(6),
            Background = _ctx.GetBrush("AccentBrush"),
            Opacity = 0.9,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(item.Glyph) ? "·" : item.Glyph,
                FontSize = 10,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("20,*,12") };
        grid.Children.Add(glyph);

        var title = new TextBlock
        {
            Text = item.Target == ToggleMainTarget && HostBridge.GetMainWindow()?.IsVisible == false
                ? "显示主界面"
                : item.Title,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = _ctx.GetBrush("SidebarForegroundBrush")
        };
        Grid.SetColumn(title, 1);
        grid.Children.Add(title);

        var chevron = new TextBlock
        {
            Text = "›",
            FontSize = 13,
            Opacity = 0.45,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Foreground = _ctx.GetBrush("SidebarForegroundBrush")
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
