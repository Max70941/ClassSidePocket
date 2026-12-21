using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using ClassSidePocket.Cards;
using ClassSidePocket.Models;
using ClassSidePocket.PresentationModes;

namespace ClassSidePocket.Views;

public partial class PocketWindow
{
    private readonly ICard? _single;
    private readonly int _slot;
    private readonly Dictionary<string, CardContext> _contexts = new();
    private readonly Dictionary<string, PocketWindow> _companions = new();
    private bool Multi => _presentationMode is MultiWindowMode;
    private bool Sidebar => _presentationMode?.Key == "sidebar";
    private bool SpecialLayout => _single != null ||
        (_presentationMode?.Key ?? _plugin.Settings.PresentationModeKey) is "multi" or "sidebar";
    private bool LayoutBusy => _drag.IsDragging || Sheets.IsOpen ||
        _companions.Values.Any(w => w._drag.IsDragging || w.Sheets.IsOpen);

    private ICard[] EnabledCards()
    {
        var cards = _registry.Cards.Where(c => !c.IsHidden && c.IsEnabled).ToArray();
        return cards.Length == 0 ? new[] { _registry.Cards[0] } : cards;
    }

    // 每张卡只创建一次，切换时迁移所属窗口和表单目标，避免重复订阅铃声及重复计时。
    private void SyncCompanions()
    {
        if (!_ready || !Multi || _single != null) return;
        var cards = EnabledCards();
        var primary = CurrentCard()!;
        var next = cards.Contains(primary) ? primary : cards[0];
        foreach (var (id, window) in _companions.ToArray())
        {
            if (cards.Contains(window._single!) && id != next.Id) continue;
            window.Close();
        }
        if (next != primary)
        {
            SaveBounds();
            Sheets.Reset();
            _presentationMode!.Detach();
            RescaleOff();
            _presentationMode = new MultiWindowMode(this, next);
            RestoreCardPlacement(next.Id);
            _presentationMode.Attach();
        }
        for (int i = 0; i < cards.Length; i++)
        {
            var card = cards[i];
            if (card == next || _companions.ContainsKey(card.Id)) continue;
            var child = new PocketWindow(_plugin, card, i + (cards[0] == next ? 0 : 1));
            _companions.Add(card.Id, child);
            _contexts[card.Id].Sheets = child.Sheets;
            child.Closed += (_, _) =>
            {
                _companions.Remove(card.Id);
                _contexts[card.Id].Sheets = Sheets;
            };
            if (IsVisible) child.Show();
        }
    }

    private void SyncCompanionVisibility()
    {
        foreach (var child in _companions.Values.ToArray())
        {
            if (IsVisible && !child.IsVisible) child.Show();
            else if (!IsVisible && child.IsVisible) child.Hide();
        }
    }

    private void CloseCompanions()
    {
        foreach (var child in _companions.Values.ToArray()) child.Close();
    }

    private void RestoreCardPlacement(string id)
    {
        var s = _plugin.Settings;
        s.CardWindows ??= new();
        var saved = s.CardWindows.GetValueOrDefault(id);
        var area = _position.GetWorkingArea();
        var scale = _position.Scaling;
        var width = saved?.Width ?? (id == "timetable" ? s.Timetable.TimetableWidth : s.Width);
        var height = saved?.Height ?? (id == "timetable" ? s.Timetable.TimetableHeight : s.Height);
        _expandedWidth = Math.Clamp(width, 240, Math.Max(240, area.Width / scale));
        _expandedHeight = Math.Clamp(height, 260, Math.Max(260, area.Height / scale));
        _collapsed = saved?.Collapsed == true;
        MinWidth = _collapsed ? 0 : 240;
        MinHeight = _collapsed ? 0 : 260;
        Width = _collapsed ? CollapsedSize : _expandedWidth;
        Height = _collapsed ? CollapsedSize : _expandedHeight;
        var stepX = (int)((Width + 12) * scale);
        var stepY = (int)((Height + 12) * scale);
        var cols = Math.Max(1, area.Width / stepX);
        var rows = Math.Max(1, area.Height / stepY);
        var offset = _slot / (cols * rows) * 36;
        var target = saved == null
            ? new PixelPoint(area.Right - stepX * (1 + _slot % cols) - offset, area.Y + 12 + stepY * (_slot / cols % rows) + offset)
            : new PixelPoint(saved.Left, saved.Top);
        _position.SetPosition(target);
        _position.EnsureOnScreen(fullyVisible: true);
        ApplyCollapsedVisual();
        ToolTip.SetTip(CollapsedRoot, _cardMap[id].Title + " · 双击展开");
    }

    private void SaveCardPlacement()
    {
        if (CurrentCard() is not { } card || IsDocked) return;
        var placement = new CardPlacement(Position.X, Position.Y, _collapsed ? _expandedWidth : Width,
            _collapsed ? _expandedHeight : Height, _collapsed);
        var map = _plugin.Settings.CardWindows;
        if (map.GetValueOrDefault(card.Id) == placement) return;
        map[card.Id] = placement;
        _plugin.SaveSettings();
    }

    // 缩窄真实窗口以免滑到相邻显示器，也避免透明区截获桌面点击。
    private readonly DispatcherTimer _sidebarMotion = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly DispatcherTimer _sidebarDelay = new() { Interval = TimeSpan.FromMilliseconds(850) };
    private double _sidebarAmount = 1;
    private double _sidebarStart;
    private long _sidebarTime;
    private bool _opening;
    private PixelRect _sidebarArea;

    private void StartSidebar()
    {
        _sidebarAmount = 1;
        _opening = true;
        ToolTip.SetTip(DockHandleBar, "悬停或轻触展开侧边栏");
        MinWidth = 8;
        CanResize = false;
        PanelRoot.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        DragHandle.Cursor = Avalonia.Input.Cursor.Default;
        ToolTip.SetTip(DragHandle, "右键切换卡片");
        ToolTip.SetTip(CollapseButton, "收回侧边栏");
        _sidebarMotion.Tick += OnSidebarFrame;
        _sidebarDelay.Tick += OnSidebarDelay;
        LayoutSidebar();
        _sidebarDelay.Start();
    }

    private void StopSidebar()
    {
        if (!Sidebar) return;
        _sidebarMotion.Stop();
        _sidebarDelay.Stop();
        _sidebarMotion.Tick -= OnSidebarFrame;
        _sidebarDelay.Tick -= OnSidebarDelay;
        PanelRoot.Width = double.NaN;
        PanelRoot.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        PanelRoot.IsVisible = true;
        PanelRoot.IsHitTestVisible = true;
        DockHandleBar.IsVisible = false;
        ToolTip.SetTip(DockHandleBar, "上课已收边 · 悬停拉回");
        DragHandle.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.SizeAll);
        ToolTip.SetTip(DragHandle, "按住拖动窗口，右键切换卡片");
        ToolTip.SetTip(CollapseButton, "收起成小按钮");
    }

    private void LayoutSidebar()
    {
        _sidebarArea = _position.GetWorkingArea();
        var area = _sidebarArea;
        var scale = _position.Scaling;
        var full = Math.Clamp(_plugin.Settings.SidebarWidth, 240, Math.Max(240, area.Width / scale));
        Height = Math.Max(260, area.Height / scale - 16);
        PanelRoot.Width = full;
        Width = Math.Round(8 + (full - 8) * _sidebarAmount);
        PanelRoot.IsVisible = _sidebarAmount > 0;
        PanelRoot.IsHitTestVisible = _sidebarAmount == 1;
        DockHandleBar.IsVisible = _sidebarAmount == 0;
        _position.SetPosition(new PixelPoint(area.Right - (int)Math.Round(Width * scale), area.Y + (int)Math.Round(8 * scale)));
    }

    private void SlideSidebar(bool open)
    {
        if (!Sidebar) return;
        _sidebarDelay.Stop();
        if (open == _opening && (_sidebarMotion.IsEnabled || _sidebarAmount == (open ? 1 : 0))) return;
        _opening = open;

        // 与 AIIsland 的重新定位档对齐：167ms + Reposition 曲线；关闭动画时直接到位。
        if (!PocketMotion.Enabled)
        {
            _sidebarAmount = open ? 1 : 0;
            LayoutSidebar();
            if (open) _sidebarDelay.Start();
            return;
        }

        _sidebarStart = _sidebarAmount;
        _sidebarTime = System.Diagnostics.Stopwatch.GetTimestamp();
        _sidebarMotion.Start();
    }

    private void OnSidebarFrame(object? sender, EventArgs e)
    {
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(_sidebarTime).TotalMilliseconds;
        var t = PocketMotion.Progress(elapsed, PocketMotion.FastMs);
        var eased = PocketMotion.Reposition.Ease(t);
        _sidebarAmount = _sidebarStart + ((_opening ? 1 : 0) - _sidebarStart) * eased;
        LayoutSidebar();
        if (t >= 1)
        {
            _sidebarMotion.Stop();
            if (_opening) _sidebarDelay.Start();
        }
    }

    private void OnSidebarDelay(object? sender, EventArgs e)
    {
        if (IsPointerOver) { _sidebarDelay.Stop(); return; }
        if (ModeCombo.IsDropDownOpen || Sheets.IsOpen ||
            FocusManager?.GetFocusedElement() is TextBox && IsActive) return;
        SlideSidebar(false);
    }
}
