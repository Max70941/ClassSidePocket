
using System;
using Avalonia.Media;
using ClassSidePocket.Models;
using ClassSidePocket.Messaging;
using ClassSidePocket.Services.Notifications;
using ClassSidePocket.Shell.DisplayPolicy;
using ClassSidePocket.Shell.Sheet;

namespace ClassSidePocket.Cards;

/// <summary>
/// 卡片上下文：把外壳能力注入每张卡片。
/// 卡片通过它访问插件配置、弹层、总线与宿主桥，<b>不直接引用窗口类型</b>——
/// 这是未来「多窗口独立卡片」「滑动切换」两种呈现模式能复用同一批卡片的接口面。
/// </summary>
public sealed class CardContext
{
    public required PocketPlugin Plugin { get; init; }

    public required PocketBus Bus { get; init; }

    public required SheetService Sheets { get; init; }

    /// <summary>显示策略服务（通知卡片恢复显示时用）。</summary>
    public required DisplayPolicyService DisplayPolicy { get; init; }

    /// <summary>设置底部状态栏文字。</summary>
    public required Action<string> SetStatus { get; init; }

    /// <summary>读底部状态栏当前文字。</summary>
    public required Func<string> GetStatus { get; init; }

    /// <summary>解析主题画刷。</summary>
    public required Func<string, IBrush> GetBrush { get; init; }

    /// <summary>读窗口资源里的字号值（如 SidebarFontSmall）。</summary>
    public required Func<string, double> GetFontSize { get; init; }
}
