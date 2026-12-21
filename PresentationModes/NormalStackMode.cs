using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ClassSidePocket.Cards;
using ClassSidePocket.Messaging;

namespace ClassSidePocket.PresentationModes;

/// <summary>
/// 普通卡片选择模式（key = "normal"）：右上角下拉框切换卡片，行为与 0.9.6 等价。
/// 0.11.0.0-dev.1：支持卡片动态显隐（PockAi 隐藏卡）——菜单按 <see cref="ICard.IsHidden"/>
/// 过滤，下拉项用卡片 id 映射（不再依赖下标）。
/// </summary>
public sealed class NormalStackMode(
    IPresentationHost host,
    CardRegistry registry, bool sidebar = false) : IPresentationMode
{
    private bool _syncingMode;
    private ICard? _current;
    private DispatcherTimer? _hintTimer;

    // 下拉项里的锁图标（顺序与「可见卡片」对应）
    private readonly List<Control> _lockIcons = new();

    /// <summary>
    /// 锁形图标（与 Segoe MDL2 E72E 同形的矢量路径），纯色、不依赖系统图标字体。
    /// </summary>
    private static readonly Geometry LockGlyph =
        Geometry.Parse("M8 1a3 3 0 0 1 3 3v2h1a1 1 0 0 1 1 1v6a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h1V4a3 3 0 0 1 3-3zm0 1.5A1.5 1.5 0 0 0 6.5 4v2h3V4A1.5 1.5 0 0 0 8 2.5z");

    public string Key => sidebar ? "sidebar" : "normal";
    public string DisplayName => sidebar ? "侧边栏" : "普通卡片选择";
    public bool IsAvailable => true;
    public string? CurrentCardId => _current?.Id;

    /// <summary>当前应该在菜单里出现的卡片（过滤掉隐藏卡）。</summary>
    private List<ICard> VisibleCards() => registry.Cards.Where(c => !c.IsHidden).ToList();

    public void Attach()
    {
        BuildSwitcher(host.ModeCombo);

        // 恢复上次选中的卡片：优先 CurrentCardKey（新卡没有 LegacyIndex），
        // 其次旧 Mode 编号；被关掉 / 隐藏时退到第一个可选的
        var settings = host.Settings;
        ICard? target = null;
        if (!string.IsNullOrEmpty(settings?.CurrentCardKey))
        {
            target = registry.ById(settings.CurrentCardKey);
        }

        if (settings?.Mode is >= 0) target ??= registry.ByLegacyIndex(settings.Mode);

        if (target is not { IsEnabled: true } || target.IsHidden)
        {
            // 上次停在 PockAi 但条件失效：回传统 AI 卡（而不是跳到第一张）
            target = target is null ? FirstSelectable() : PickReplacement(target);
        }

        ShowCard(target.Id);
    }

    public void Detach()
    {
        _current?.OnDeactivated();
        _current = null;
        _hintTimer?.Stop();
        _hintTimer = null;
    }

    private ICard FirstSelectable()
        => VisibleCards().FirstOrDefault(c => c.IsEnabled)
           ?? VisibleCards().FirstOrDefault()
           ?? registry.Cards[0];

    public void BuildSwitcher(ComboBox combo)
    {
        _syncingMode = true;
        try
        {
            combo.Items.Clear();
            _lockIcons.Clear();

            foreach (var card in VisibleCards())
            {
                var title = new TextBlock
                {
                    Text = card.Title,
                    FontSize = 13,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var glyph = new PathIcon
                {
                    Data = LockGlyph,
                    Width = 10,
                    Height = 10,
                    Margin = new Thickness(4, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    IsVisible = !card.IsEnabled
                };
                _lockIcons.Add(glyph);

                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0 };
                row.Children.Add(title);

                if (!string.IsNullOrEmpty(card.Subtitle))
                {
                    row.Children.Add(new TextBlock
                    {
                        Text = card.Subtitle,
                        FontSize = 10,
                        Opacity = 0.55,
                        Margin = new Thickness(3, 2, 0, 0),
                        VerticalAlignment = VerticalAlignment.Top
                    });
                }

                row.Children.Add(glyph);

                combo.Items.Add(new ComboBoxItem { MinWidth = 138, Content = row, Tag = card.Id });
            }

            // 选中项：当前卡 > 设置里的卡 > 第一项
            var selectedId = _current?.Id ?? host.Settings?.CurrentCardKey;
            combo.SelectedIndex = IndexOfCard(selectedId);
        }
        finally
        {
            _syncingMode = false;
        }
    }

    /// <summary>可见列表里某张卡的下标；找不到 / 为空时按旧 Mode 编号兜底，再不行回 0。</summary>
    private int IndexOfCard(string? cardId)
    {
        var visible = VisibleCards();
        if (!string.IsNullOrEmpty(cardId))
        {
            for (var i = 0; i < visible.Count; i++)
            {
                if (visible[i].Id == cardId)
                {
                    return i;
                }
            }
        }

        var legacy = host.Settings?.Mode ?? 0;
        if (legacy < 0) return 0;
        for (var i = 0; i < visible.Count; i++)
        {
            if (visible[i].LegacyIndex == legacy)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>
    /// 刷新每个下拉项后面的锁图标。
    /// </summary>
    public void RefreshLocks()
    {
        var visible = VisibleCards();
        for (var i = 0; i < visible.Count && i < _lockIcons.Count; i++)
        {
            _lockIcons[i].IsVisible = !visible[i].IsEnabled;
        }

        // 当前卡片要是被关了 / 隐藏了就先切走
        if (_current is { } current && (current.IsHidden || !current.IsEnabled))
        {
            ShowCard(PickReplacement(current).Id);
        }
    }

    /// <summary>
    /// 设置变化后重建菜单（PockAi 开关 / 数据源切换会改变卡片显隐，0.11.0.0-dev.1）。
    /// </summary>
    public void RefreshCards()
    {
        BuildSwitcher(host.ModeCombo);

        if (_current is { } current && (current.IsHidden || !current.IsEnabled))
        {
            ShowCard(PickReplacement(current).Id);
            return;
        }

        // 没有当前卡（理论上不该发生）：补一张
        if (_current is null)
        {
            ShowCard(FirstSelectable().Id);
        }
    }

    /// <summary>
    /// 当前卡被隐藏 / 关闭后切到哪：AI ↔ PockAi 互为替补，其它情况退到第一张可用的。
    /// </summary>
    private ICard PickReplacement(ICard current)
    {
        if (current.Id == "ai" &&
            registry.ById("pockai") is { } pock && !pock.IsHidden && pock.IsEnabled)
        {
            return pock;
        }

        if (current.Id == "pockai" &&
            registry.ById("ai") is { } legacy && !legacy.IsHidden && legacy.IsEnabled)
        {
            return legacy;
        }

        return FirstSelectable();
    }

    public void ShowCard(string cardId)
    {
        var card = registry.ById(cardId) ?? FirstSelectable();

        if (ReferenceEquals(_current, card))
        {
            host.OnCardShown(card);
            ApplyModeStatus();
            return;
        }

        _current?.OnDeactivated();
        _current = card;

        host.CardHost.Content = card.Content;
        card.OnActivated();

        // 新卡没有旧 Mode 编号，用 CurrentCardKey 记住；旧字段能写就继续同步
        host.Settings!.CurrentCardKey = card.Id;
        if (card.LegacyIndex >= 0)
        {
            host.Settings.Mode = card.LegacyIndex;
        }

        host.SaveSettings();

        host.Bus.Publish(new ActiveCardChangedMessage(card.Id));
        host.OnCardShown(card);
        ApplyModeStatus();
    }

    /// <summary>
    /// 底部状态栏的提示文字，跟着当前卡片走。
    /// </summary>
    private void ApplyModeStatus()
    {
        SetStatusHint(_current?.StatusHint ?? "");
    }

    private void SetStatusHint(string text) => host.SetStatus(text);

    /// <summary>
    /// 模式下拉框选择变化（窗口 AXAML 绑定转发到这里）。
    /// </summary>
    public void Combo_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // 程序里同步选中项时会再次触发，这里挡掉
        if (_syncingMode)
        {
            return;
        }

        var combo = host.ModeCombo;
        if (combo.SelectedItem is not ComboBoxItem { Tag: string cardId })
        {
            return;
        }

        var card = registry.ById(cardId);
        if (card is null)
        {
            return;
        }

        // 未开启 / 不满足条件的卡片：可见但不能选，点一下给提示并弹回原来的卡片
        if (!card.IsEnabled)
        {
            ShowLockedHint(card);
            _syncingMode = true;
            try
            {
                combo.SelectedIndex = IndexOfCard(_current?.Id);
            }
            finally
            {
                _syncingMode = false;
            }

            return;
        }

        ShowCard(card.Id);
    }

    /// <summary>
    /// 锁定提示：优先用卡片自己的说明（如 PockAi 的「请切数据源」），
    /// 没有就用通用的「请在主设置内开启」。
    /// </summary>
    private void ShowLockedHint(ICard card)
    {
        SetStatusHint(card.LockedHint ?? "请在主设置内开启此功能awa~");

        _hintTimer?.Stop();
        _hintTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _hintTimer.Tick += (_, _) =>
        {
            _hintTimer?.Stop();
            _hintTimer = null;
            ApplyModeStatus();
        };
        _hintTimer.Start();
    }
}
