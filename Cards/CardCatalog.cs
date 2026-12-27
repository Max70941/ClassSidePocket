using System;

namespace ClassSidePocket.Cards;

/// <summary>
/// 卡片清单的唯一创建入口（0.12.0.4）：主窗口与侧边栏盒子都从这里拿同一批卡片实现，
/// 保证「加一张卡 = 只改一处」，也避免两个外壳各自维护一份注册顺序。
/// </summary>
public static class CardCatalog
{
    /// <summary>
    /// 按默认顺序创建全部卡片。顺序即下拉框顺序，LegacyIndex 与 0.9.x 的 Mode 编号一致。
    /// </summary>
    /// <param name="context">按卡片 id 取上下文（每个外壳自己提供弹层 / 状态栏 / 画刷）。</param>
    public static ICard[] Create(Func<string, CardContext> context) =>
    [
        new TimeCard(context("time")),
        new ShortcutsCard(context("shortcuts")),
        new PanelCard(context("panel")),
        new AiCard(context("ai")),
        new PockAiCard(context("pockai")),
        new NoticesCard(context("notices")),
        new TimetableCard(context("timetable")),
        new DutyCard(context("duty"))
    ];
}
