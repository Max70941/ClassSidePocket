using ClassSidePocket.Models;

namespace ClassSidePocket.Services.Ai;

/// <summary>
/// PockAi 问答的启用条件判定（0.11.0.0-dev.1）。纯读逻辑，无副作用，方便无头测试。
/// </summary>
/// <remarks>
/// 三个条件的组合决定卡片菜单的形态（「隐藏卡」设计）：
/// <list type="bullet">
/// <item><b>版本</b>：AIIsland ≥ 2.0.0.0（<see cref="AiIslandLevel.Deep"/>）。不满足 → 卡片彻底隐藏，
/// 设置里的开关也禁用。</item>
/// <item><b>开关</b>：<see cref="PockAiSettings.Enabled"/>。关着 = 未切换，菜单只有传统 AI 问答卡。</item>
/// <item><b>数据源</b>：必须「直连 AIIsland 公开 API」。版本 + 开关满足但数据源不对 →
/// 卡片在菜单里可见但锁定；两者都满足 → 替换掉传统 AI 问答卡。</item>
/// </list>
/// </remarks>
public static class PockAiGate
{
    /// <summary>AIIsland 版本是否达到 2.0.0.0+（PockAi 的硬门槛）。</summary>
    public static bool VersionOk => AiIslandBridge.Current.Level == AiIslandLevel.Deep;

    /// <summary>设置里的「启用 PockAi 问答」开关是否打开。</summary>
    public static bool SwitchOn(PocketSettings settings) => settings.Ai.PockAi.Enabled;

    /// <summary>AI 数据源是否为直连 AIIsland 公开 API。</summary>
    public static bool ApiSelected(PocketSettings settings)
        => settings.Ai.EffectiveBackend == AiBackend.AiIslandApi;

    /// <summary>
    /// PockAi 是否出现在卡片菜单里（可见）。版本或开关不满足时彻底隐身。
    /// </summary>
    public static bool VisibleInMenu(PocketSettings settings) => VisibleInMenu(AiIslandBridge.Current.Level, settings);

    /// <summary>
    /// PockAi 是否可以真正使用（可选 / 可替换传统卡）。三个条件全部满足。
    /// </summary>
    public static bool Active(PocketSettings settings) => Active(AiIslandBridge.Current.Level, settings);

    /// <summary>
    /// 纯函数版本（无头测试用）：按显式给定的 AIIsland 等级判定菜单可见性。
    /// </summary>
    public static bool VisibleInMenu(AiIslandLevel level, PocketSettings settings)
        => level == AiIslandLevel.Deep && settings.Ai.PockAi.Enabled;

    /// <summary>
    /// 纯函数版本（无头测试用）：三个条件全部满足才可选。
    /// </summary>
    public static bool Active(AiIslandLevel level, PocketSettings settings)
        => VisibleInMenu(level, settings) && ApiSelected(settings);

    /// <summary>传统 AI 问答卡是否应该让位（PockAi 完全接管时隐藏）。</summary>
    public static bool ReplacesLegacy(PocketSettings settings) => Active(settings);

    /// <summary>PockAi 锁定（可见但不可选）时的提示文案。</summary>
    public const string LockedHint = "PockAi 问答需要把 AI 数据源切换为「直连 AIIsland 公开 API」（1.9+，2.0+ 体验完整）";

    /// <summary>版本不满足时，设置页开关旁的说明。</summary>
    public const string VersionHint = "需要 AIIsland 2.0.0.0 及以上版本（检测到后会解锁）";
}
