using System;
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
/// </summary>
public sealed class NormalStackMode(
    IPresentationHost host,
    CardRegistry registry) : IPresentationMode
{
    private bool _syncingMode;
    private ICard? _current;
    private DispatcherTimer? _hintTimer;

    // 下拉项里的锁图标（顺序与 registry.Cards 对应）
    private readonly System.Collections.Generic.List<Control> _lockIcons = new();

    /// <summary>
    /// 锁形图标（与 Segoe MDL2 E72E 同形的矢量路径），纯色、不依赖系统图标字体。
    /// </summary>
    private static readonly Geometry LockGlyph =
        Geometry.Parse("M8 1a3 3 0 0 1 3 3v2h1a1 1 0 0 1 1 1v6a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h1V4a3 3 0 0 1 3-3zm0 1.5A1.5 1.5 0 0 0 6.5 4v2h3V4A1.5 1.5 0 0 0 8 2.5z");

    public string Key => "normal";
    public string DisplayName => "普通卡片选择";
    public bool IsAvailable => true;
    public string? CurrentCardId => _current?.Id;

    public void Attach()
    {
        BuildSwitcher(host.ModeCombo);

        // 恢复上次选中的卡片；被关掉 / 越界时退到第一个开启的
        var mode = host.Settings?.Mode ?? 0;
        var card = registry.ByLegacyIndex(mode);
        var target = card is { IsEnabled: true } ? card : registry.FirstEnabled();
        ShowCard(target.Id);
    }

    public void Detach()
    {
        _current?.OnDeactivated();
        _current = null;
        _hintTimer?.Stop();
        _hintTimer = null;
    }

    public void BuildSwitcher(ComboBox combo)
    {
        _syncingMode = true;
        try
        {
            combo.Items.Clear();
            _lockIcons.Clear();

            foreach (var card in registry.Cards)
            {
                var title = new TextBlock
                {
                    Text = card.Title,
                    FontSize = 11,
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
                        FontSize = 8,
                        Opacity = 0.55,
                        Margin = new Thickness(3, 2, 0, 0),
                        VerticalAlignment = VerticalAlignment.Top
                    });
                }

                row.Children.Add(glyph);

                combo.Items.Add(new ComboBoxItem { Content = row, Tag = card.Id });
            }

            var settingsMode = Math.Clamp(host.Settings?.Mode ?? 0, 0, registry.Cards.Count - 1);
            combo.SelectedIndex = IndexOfLegacy(settingsMode);
        }
        finally
        {
            _syncingMode = false;
        }
    }

    private int IndexOfLegacy(int legacyIndex)
    {
        for (var i = 0; i < registry.Cards.Count; i++)
        {
            if (registry.Cards[i].LegacyIndex == legacyIndex)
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
        for (var i = 0; i < registry.Cards.Count && i < _lockIcons.Count; i++)
        {
            _lockIcons[i].IsVisible = !registry.Cards[i].IsEnabled;
        }

        // 当前卡片要是被关了就先切走
        if (_current is { } current && !current.IsEnabled)
        {
            ShowCard(registry.FirstEnabled().Id);
        }
    }

    public void ShowCard(string cardId)
    {
        var card = registry.ById(cardId) ?? registry.FirstEnabled();

        if (ReferenceEquals(_current, card))
        {
            host.OnCardShown(card);
            return;
        }

        _current?.OnDeactivated();
        _current = card;

        host.CardHost.Content = card.Content;
        card.OnActivated();

        host.Settings!.Mode = card.LegacyIndex;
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
        var index = combo.SelectedIndex;
        if (index < 0 || index >= registry.Cards.Count)
        {
            return;
        }

        var card = registry.Cards[index];

        // 未开启的功能：可见但不能选，点一下给提示并弹回原来的模式
        if (!card.IsEnabled)
        {
            ShowLockedHint();
            _syncingMode = true;
            try
            {
                combo.SelectedIndex = IndexOfLegacy(_current?.LegacyIndex ?? 0);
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
    /// 「请在主设置内开启此功能」提示，3 秒后恢复成当前卡片的状态文字。
    /// </summary>
    private void ShowLockedHint()
    {
        SetStatusHint("请在主设置内开启此功能awa~");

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
