using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ClassSidePocket.Cards;
using ClassSidePocket.Messaging;

namespace ClassSidePocket.PresentationModes;

/// <summary>
/// 滑动切换卡片模式（key = "swipe"，0.10.3-dev 实装）：
/// 滚轮 / 触摸横滑翻页，切换时新卡从对应方向滑入（250ms Entrance，曲线在 <see cref="SwipeMotion"/>）。
/// </summary>
/// <remarks>
/// 手势仲裁：滑动判定只挂在 CardHost（内容区）上，窗口拖动走标题栏
/// DragHandle，两个热区天然不相交；卡内竖向滚动靠「横向位移占优 1.2 倍」让路，
/// 已被卡内容处理过的滚轮事件不再翻页。
/// 切换器下拉框保留（标题栏右上），点选同样带滑入动画；当前卡沿用
/// Settings.Mode（LegacyIndex）持久化，与普通模式互通。
/// </remarks>
public sealed class SwipeCardsMode : IPresentationMode
{
    private readonly IPresentationHost _host;
    private readonly CardRegistry _registry;

    // 启用且可翻页的卡（顺序同 registry；锁住的卡不参与翻页）
    private readonly List<ICard> _swipeable = new();

    private ICard? _current;
    private bool _syncingSwitcher;

    // 横滑手势状态
    private bool _gestureActive;
    private bool _gestureConsumed;
    private Point _gestureOrigin;

    // 滑入动画：DispatcherTimer 插值（数学在 SwipeMotion，无头可测）
    private readonly DispatcherTimer _animTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private TransformGroup? _slideTransformGroup;
    private TranslateTransform? _slideTransform;
    private ScaleTransform? _scaleTransform;
    private bool _gradientActive;
    private double _slideFrom;
    private DateTime _animStart;

    public SwipeCardsMode(IPresentationHost host, CardRegistry registry)
    {
        _host = host;
        _registry = registry;
        _animTimer.Tick += (_, _) => StepSlide();
    }

    public string Key => "swipe";
    public string DisplayName => "滑动切换卡片";
    public bool IsAvailable => true;
    public string? CurrentCardId => _current?.Id;

    public void Attach()
    {
        RefreshSwipeable();
        BuildSwitcher(_host.ModeCombo);

        // 恢复上次选中的卡（Mode 存 LegacyIndex，与 normal 模式互通）
        var legacy = Math.Clamp(_host.Settings?.Mode ?? 0, 0, Math.Max(0, _registry.Cards.Count - 1));
        var card = _registry.ById(_host.Settings?.CurrentCardKey ?? "") ?? _registry.ByLegacyIndex(legacy);
        var target = card is { IsEnabled: true } && _swipeable.Contains(card) ? card : FirstSwipeable();
        ShowCard(target.Id, animate: false);

        _host.CardHost.PointerWheelChanged += OnWheel;
        _host.CardHost.PointerPressed += OnGesturePressed;
        _host.CardHost.PointerMoved += OnGestureMoved;
        _host.CardHost.PointerReleased += OnGestureReleased;

        UpdateNavButtons();
    }

    public void Detach()
    {
        _host.CardHost.PointerWheelChanged -= OnWheel;
        _host.CardHost.PointerPressed -= OnGesturePressed;
        _host.CardHost.PointerMoved -= OnGestureMoved;
        _host.CardHost.PointerReleased -= OnGestureReleased;
        _animTimer.Stop();
        _host.CardHost.RenderTransform = null;
        _host.CardHost.Opacity = 1;
        _host.SwipePrevButton.IsVisible = false;
        _host.SwipeNextButton.IsVisible = false;
        _current?.OnDeactivated();
        _current = null;
    }

    /// <summary>« » 翻页按钮（0.10.4-dev）：多于一张可翻的卡才显示。</summary>
    private void UpdateNavButtons()
    {
        var visible = _swipeable.Count > 1 && !_host.IsCollapsed;
        _host.SwipePrevButton.IsVisible = visible;
        _host.SwipeNextButton.IsVisible = visible;
    }

    /// <summary>收起 / 展开或可翻卡列表变化后由窗口调用，刷新按钮显隐。</summary>
    public void RefreshNavButtons() => UpdateNavButtons();

    /// <summary>« » 按钮点击入口：±1 翻一页。</summary>
    public void NavStep(int direction) => Step(direction);

    /// <summary>构建标题栏切换下拉框：只列可翻页的卡。</summary>
    public void BuildSwitcher(ComboBox combo)
    {
        _syncingSwitcher = true;
        try
        {
            combo.Items.Clear();
            foreach (var card in _swipeable)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(new TextBlock
                {
                    Text = card.Title,
                    FontSize = 13,
                    VerticalAlignment = VerticalAlignment.Center
                });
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

                combo.Items.Add(new ComboBoxItem { MinWidth = 138, Content = row, Tag = card.Id });
            }

            SyncSwitcherSelection();
        }
        finally
        {
            _syncingSwitcher = false;
        }
    }

    private void SyncSwitcherSelection()
    {
        _syncingSwitcher = true;
        try
        {
            var combo = _host.ModeCombo;
            var index = _current is not null ? _swipeable.IndexOf(_current) : -1;
            combo.SelectedIndex = index >= 0 && index < combo.Items.Count ? index : 0;
        }
        finally
        {
            _syncingSwitcher = false;
        }
    }

    /// <summary>功能开关变化后刷新可翻页列表；当前卡被关就切走。</summary>
    public void RefreshLocks()
    {
        var previous = _current;
        RefreshSwipeable();
        BuildSwitcher(_host.ModeCombo);
        UpdateNavButtons();

        if (previous is null || !_swipeable.Contains(previous))
        {
            ShowCard(FirstSwipeable().Id);
        }
    }

    public void ShowCard(string cardId) => ShowCard(cardId, animate: true);

    private void ShowCard(string cardId, bool animate)
    {
        var card = _registry.ById(cardId) ?? FirstSwipeable();

        if (ReferenceEquals(_current, card))
        {
            _host.OnCardShown(card);
            return;
        }

        // 方向：目标在列表更靠后 = 从右滑入；更靠前 = 从左滑入
        var direction = 1;
        if (_current is not null && _swipeable.Count > 1)
        {
            direction = _swipeable.IndexOf(card) >= _swipeable.IndexOf(_current) ? 1 : -1;
        }

        _current?.OnDeactivated();
        _current = card;

        _host.CardHost.Content = card.Content;
        card.OnActivated();

        if (_host.Settings is not null)
        {
            _host.Settings.CurrentCardKey = card.Id;
            if (card.LegacyIndex >= 0) _host.Settings.Mode = card.LegacyIndex;
            _host.SaveSettings();
        }

        _host.Bus.Publish(new ActiveCardChangedMessage(card.Id));
        BeginSlideIn(direction, animate);
        SyncSwitcherSelection();
        _host.SetStatus(card.StatusHint ?? "");
        _host.OnCardShown(card);
    }

    /// <summary>标题栏下拉框选择变化（窗口转发到这里）。</summary>
    public void Combo_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingSwitcher)
        {
            return; // 程序内同步选中项触发的，挡掉
        }

        var combo = _host.ModeCombo;
        var index = combo.SelectedIndex;
        if (index < 0 || index >= _swipeable.Count)
        {
            return;
        }

        ShowCard(_swipeable[index].Id);
    }

    // ---- 翻页 ----

    private void Step(int direction)
    {
        if (_swipeable.Count <= 1)
        {
            return;
        }

        var index = _current is not null ? _swipeable.IndexOf(_current) : 0;
        var next = (index + direction + _swipeable.Count) % _swipeable.Count;
        ShowCard(_swipeable[next].Id);
    }

    private ICard FirstSwipeable()
        => _swipeable.Count > 0 ? _swipeable[0] : _registry.FirstEnabled();

    private void RefreshSwipeable()
    {
        _swipeable.Clear();
        foreach (var card in _registry.Cards)
        {
            if (card.IsEnabled && !card.IsHidden)
            {
                _swipeable.Add(card);
            }
        }
    }

    // ---- 滑入动画 ----

    private void BeginSlideIn(int direction, bool animate)
    {
        var host = _host.CardHost;
        var width = host.Bounds.Width;

        if (!animate || !PocketMotion.Enabled || width <= 0)
        {
            if (_slideTransform is not null)
            {
                _slideTransform.X = 0;
            }

            if (_scaleTransform is not null)
            {
                _scaleTransform.ScaleX = _scaleTransform.ScaleY = 1;
            }

            host.Opacity = 1;
            _animTimer.Stop();
            return;
        }

        // 层级渐变（0.10.4-dev）：新卡从 94% / 55% 透明度"浮出来"，可与平移同帧收敛；
        // 设置里可关（SwipeLayeredGradient = false 时只平移）
        _gradientActive = _host.Settings?.SwipeLayeredGradient != false;
        _slideTransform ??= new TranslateTransform();
        _scaleTransform ??= new ScaleTransform();
        _slideTransformGroup ??= new TransformGroup();
        if (_slideTransformGroup.Children.Count == 0)
        {
            _slideTransformGroup.Children.Add(_slideTransform);
            _slideTransformGroup.Children.Add(_scaleTransform);
        }

        host.RenderTransform = _slideTransformGroup;
        _slideFrom = SwipeMotion.StartOffset(direction, width);
        _slideTransform.X = _slideFrom;
        _scaleTransform.ScaleX = _scaleTransform.ScaleY =
            _gradientActive ? SwipeMotion.GradientStartScale : 1.0;
        host.Opacity = _gradientActive ? SwipeMotion.GradientStartOpacity : 1.0;
        _animStart = DateTime.Now;
        _animTimer.Start();
    }

    private void StepSlide()
    {
        if (_slideTransform is null)
        {
            _animTimer.Stop();
            return;
        }

        // 与 AIIsland 页切换一致：位移走 250ms Entrance，透明度走 83ms 线性淡入。
        var elapsed = (DateTime.Now - _animStart).TotalMilliseconds;
        var t = PocketMotion.Progress(elapsed, SwipeMotion.Duration.TotalMilliseconds);
        var eased = SwipeMotion.Ease(t);
        _slideTransform.X = _slideFrom * (1 - eased);

        if (_gradientActive && _scaleTransform is not null)
        {
            var scale = SwipeMotion.Gradient(t, SwipeMotion.GradientStartScale, 1.0);
            _scaleTransform.ScaleX = _scaleTransform.ScaleY = scale;
            var fade = PocketMotion.Progress(elapsed, PocketMotion.FadeMs);
            _host.CardHost.Opacity = SwipeMotion.GradientStartOpacity
                + (1 - SwipeMotion.GradientStartOpacity) * fade;
        }

        if (t >= 1)
        {
            _slideTransform.X = 0;
            if (_scaleTransform is not null)
            {
                _scaleTransform.ScaleX = _scaleTransform.ScaleY = 1.0;
            }

            _host.CardHost.Opacity = 1.0;
            _animTimer.Stop();
        }
    }

    // ---- 手势（滚轮 / 触摸横滑）----

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Handled || _swipeable.Count <= 1)
        {
            return; // 卡内容（滚动区）处理过的滚轮不翻页
        }

        var direction = SwipeMotion.JudgeWheel(e.Delta.Y);
        if (direction != 0)
        {
            Step(direction);
            e.Handled = true;
        }
    }

    private void OnGesturePressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(_host.CardHost);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        _gestureActive = true;
        _gestureConsumed = false;
        _gestureOrigin = point.Position;
    }

    private void OnGestureMoved(object? sender, PointerEventArgs e)
    {
        if (!_gestureActive || _gestureConsumed || _swipeable.Count <= 1)
        {
            return;
        }

        var position = e.GetCurrentPoint(_host.CardHost).Position;
        var dx = position.X - _gestureOrigin.X;
        var dy = position.Y - _gestureOrigin.Y;

        var direction = SwipeMotion.JudgeSwipe(dx, dy);
        if (direction != 0)
        {
            _gestureConsumed = true; // 本次按住只翻一页，防止拖着不放连续翻
            Step(direction);
            e.Handled = true;
        }
    }

    private void OnGestureReleased(object? sender, PointerReleasedEventArgs e)
    {
        _gestureActive = false;
    }
}
