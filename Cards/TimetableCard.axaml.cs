using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Media;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Shared;
using ClassIsland.Shared.Enums;
using ClassSidePocket.Cards.Timetable;
using ClassSidePocket.Models;

namespace ClassSidePocket.Cards;

/// <summary>
/// 课表卡片：全天节次列表 + 当前行高亮 / 进度条 + 自动定位到当前节。
/// 视图实现 <see cref="ITimetableView"/>，共用 <see cref="TimetableDataBuilder"/> 纯数据层。
/// 刷新策略借鉴 AdvancedTimeIsland（GPL-3.0，仅读思路）：结构状态码变了才整建 UI，
/// 同一节课内每秒只更新进度条与倒计时文本。
/// 0.10.4-dev：删除「课表（简洁）」双卡设计，只保留完整课表视图。
/// </summary>
public partial class TimetableCard : UserControl, ICard
{
    private readonly CardContext _ctx;
    private readonly ITimetableView _view;

    private ILessonsService? _lessons;
    private IProfileService? _profile;

    /// <summary>上次整建时的结构状态码（AdvancedTimeIsland 的 _lastRefreshStateCode 语义）。</summary>
    private string _lastStateCode = "";

    public TimetableCard(CardContext ctx)
    {
        _ctx = ctx;
        InitializeComponent();

        _view = new FullTimetableView(ListHost);

        try
        {
            _lessons = IAppHost.GetService<ILessonsService>();
            _profile = IAppHost.GetService<IProfileService>();
        }
        catch
        {
            _lessons = null;
            _profile = null;
        }

        RenderEmpty();
    }

    public string Id => "timetable";

    /// <summary>0.9.6 的 Mode 只用了 0-4；课表卡占用 5 号槽位（简洁卡曾占 6，0.10.4 删除）。</summary>
    public int LegacyIndex => 5;

    public string Title => "课表";

    public string Subtitle => "新";

    bool ICard.IsEnabled => _ctx.Plugin.Settings.Features.Timetable;

    bool ICard.PreferCompact => false;

    Control ICard.Content => this;

    public string? StatusHint => "课表来自 ClassIsland 档案";

    public void OnActivated()
    {
        // 重新激活时窗口尺寸 / 主题可能变过，强制整建一次
        ForceRebuild();
    }

    public void OnDeactivated()
    {
    }

    /// <summary>每秒一拍：构建纯数据 → 状态码比对 → 整建或轻量刷新。</summary>
    public void OnTick() => Tick();

    public void OnAnimationTick(double speed)
    {
    }

    public void ReloadSettings() => ForceRebuild();

    public void OnShutdown()
    {
    }

    private void Tick()
    {
        var settings = _ctx.Plugin.Settings.Timetable;
        var data = TimetableDataBuilder.Build(_lessons, _profile, settings, DateTime.Now);

        if (data is null)
        {
            if (_lastStateCode != "empty")
            {
                RenderEmpty();
                _lastStateCode = "empty";
            }

            return;
        }

        if (data.StateCode != _lastStateCode)
        {
            _view.Rebuild(data, BuildDeps());
            _lastStateCode = data.StateCode;
        }
        else
        {
            _view.Refresh(data, BuildDeps());
        }
    }

    private void ForceRebuild()
    {
        _lastStateCode = "";
        Tick();
    }

    private void RenderEmpty()
    {
        _view.Rebuild(new TimetableViewModel { HasPlan = false }, BuildDeps());
    }

    /// <summary>
    /// 从窗口资源取画刷 / 字号（主题切换时 ReloadSettings 会强制整建换新引用）。
    /// 字号再乘课表专属缩放（设置页「课表字体缩放」，默认 100%，0.10.2 新增）。
    /// </summary>
    private TimetableViewDeps BuildDeps()
    {
        var scale = Math.Clamp(_ctx.Plugin.Settings.Timetable.FontScale, 0.7, 1.8);
        return new(
            GetDouble("SidebarFontNormal", 14) * scale,
            GetDouble("SidebarFontSmall", 12) * scale,
            GetDouble("SidebarFontLarge", 24) * scale,
            GetBrush("SidebarForegroundBrush", Color.Parse("#F2FFFFFF")),
            GetBrush("SidebarSubtleBrush", Color.Parse("#9AFFFFFF")),
            GetBrush("CardBrush", Color.Parse("#12FFFFFF")),
            GetBrush("AccentBrush", Color.Parse("#FF4CC2FF")),
            // 当前行高亮 = 强调色 × 40% Alpha（AdvancedTimeIsland 思路：不硬编码高亮色）
            DeriveHighlight(GetBrush("AccentBrush", Color.Parse("#FF4CC2FF"))));
    }

    private static IBrush DeriveHighlight(IBrush accent)
    {
        if (accent is ISolidColorBrush solid)
        {
            return new SolidColorBrush(Color.FromArgb(0x66, solid.Color.R, solid.Color.G, solid.Color.B));
        }

        return accent;
    }

    private double GetDouble(string key, double fallback) =>
        this.TryFindResource(key, out var value) && value is double d ? d : fallback;

    private IBrush GetBrush(string key, Color fallback) =>
        this.TryFindResource(key, out var value) && value is IBrush brush ? brush : new SolidColorBrush(fallback);
}
