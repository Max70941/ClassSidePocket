using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using ClassSidePocket.Cards;
using ClassSidePocket.Models;
using ClassSidePocket.PresentationModes;
using ClassSidePocket.Shell.Geometry;
using ClassSidePocket.Shell.Position;

namespace ClassSidePocket.Views;

public partial class PocketWindow
{
    private readonly ICard? _single;
    private readonly int _slot;
    private readonly Dictionary<string, CardContext> _contexts = new();
    private readonly Dictionary<string, PocketWindow> _companions = new();
    private bool Multi => _presentationMode is MultiWindowMode;
    // 侧边栏自 0.12.0.4 起是独立窗口（SidebarWindow），主窗口不再有侧边栏变体。
    private bool SpecialLayout => _single != null ||
        (_presentationMode?.Key ?? _plugin.Settings.PresentationModeKey) is "multi";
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
        // 0.12.0.8：多窗口网格是纯布局计算，拿不到工作区时用 1920×1040 兜底画布
        if (area.Width <= 0 || area.Height <= 0)
        {
            area = new PixelRect(0, 0, 1920, 1040);
        }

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
        // 0.12.0.2（BUGS-2026-12-26 Bug1）：存档判废，对齐 PositionStore.Restore 的恢复防线——
        // 负坐标 / 与所有屏幕工作区无交集 / 磁吸模式下的 (0,0) 都是启动期污染档，直接回退自动网格。
        // 0.12.0.3：判定抽进 CardPlacementGuard（纯函数，pockettest 锁住）。
        if (saved is not null &&
            !CardPlacementGuard.IsArchiveValid(saved.Left, saved.Top, _position.GetAllWorkingAreas(),
                s.PositionMode == 1))
        {
            saved = null;
        }

        var target = saved == null
            ? new PixelPoint(area.Right - stepX * (1 + _slot % cols) - offset, area.Y + 12 + stepY * (_slot / cols % rows) + offset)
            : new PixelPoint(saved.Left, saved.Top);
        _position.SetPosition(target);
        _position.EnsureOnScreen(fullyVisible: true);
        ApplyCollapsedVisual();
        ToolTip.SetTip(CollapsedRoot, _cardMap[id].Title + " · 双击展开");
        if (saved is not null)
        {
            BeginPlacementCorrection(id);
        }
    }

    /// <summary>把当前卡窗口的几何写进 CardWindows 存档。</summary>
    /// <param name="force">true = 用户明确摆位（拖动收尾），绕过启动稳定期立即落盘。</param>
    private void SaveCardPlacement(bool force = false)
    {
        if (CurrentCard() is not { } card || IsDocked) return;

        // 0.12.0.2（BUGS-2026-12-26 Bug1）：multi 模式以前绕过 SaveGate 与落盘防线，
        // WM 抢位的瞬态位置（典型是 (0,0)）会被直接写进 CardWindows，重启后原样恢复到左上角。
        // 0.12.0.3：判定抽进 CardPlacementGuard（纯函数，pockettest 锁住），这里只负责取数。
        if (!CardPlacementGuard.ShouldPersist(Position, _position.GetAllWorkingAreas(), _position.IsInWarmup, force))
        {
            return;
        }

        var placement = new CardPlacement(Position.X, Position.Y, _collapsed ? _expandedWidth : Width,
            _collapsed ? _expandedHeight : Height, _collapsed);
        var map = _plugin.Settings.CardWindows;
        if (map.GetValueOrDefault(card.Id) == placement) return;
        map[card.Id] = placement;
        _plugin.SaveSettings();
    }

    // 0.12.0.2（Bug1）：多窗口启动位置校正——WM / 宿主可能在 OnLoaded 之后覆盖摆位
    //（HANDOFF §2① 红线），而 multi 模式在 PR #2 里整段跳过了 BeginStartupCorrection。
    // 轻量版：前 5 秒每 500ms 把窗口拉回 CardWindows 存档；拖动 / 弹层 / 收边 / 程序摆位时立即停。
    private DispatcherTimer? _placementCorrection;
    private int _placementCorrectionLeft;

    private void BeginPlacementCorrection(string id)
    {
        StopPlacementCorrection();
        _placementCorrectionLeft = 10;
        _placementCorrection = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _placementCorrection.Tick += (_, _) =>
        {
            if (--_placementCorrectionLeft <= 0 || _drag.IsDragging || Sheets.IsOpen || IsDocked ||
                _position.IsSnapping)
            {
                StopPlacementCorrection();
                return;
            }

            var saved = _plugin.Settings.CardWindows?.GetValueOrDefault(id);
            if (saved is null)
            {
                StopPlacementCorrection();
                return;
            }

            _position.SetPosition(new PixelPoint(saved.Left, saved.Top));
            _position.EnsureOnScreen(fullyVisible: true);
        };
        _placementCorrection.Start();
    }

    private void StopPlacementCorrection()
    {
        _placementCorrection?.Stop();
        _placementCorrection = null;
        _placementCorrectionLeft = 0;
    }
}
