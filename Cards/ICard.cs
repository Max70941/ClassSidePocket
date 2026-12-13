using System.Collections.Generic;
using Avalonia.Controls;
using ClassSidePocket.Models;

namespace ClassSidePocket.Cards;

/// <summary>
/// 一张功能卡片的抽象。业务单元统一为 Card：时间、快捷方式、控制面板、AI 问答、
/// 通知事项都是实现。呈现模式（普通选择 / 滑动切换 / 多窗口）通过这个接口消费卡片，
/// 卡片本身不知道自己被哪种模式呈现。
/// </summary>
public interface ICard
{
    /// <summary>卡片 id（稳定字符串，例如 "time"）。新卡片的持久化引用都用它。</summary>
    string Id { get; }

    /// <summary>
    /// 旧配置（0.9.x <c>Mode</c> 字段）里的编号。普通选择模式按它恢复上次选中的卡片；
    /// 新增卡片给 -1 表示没有旧编号。
    /// </summary>
    int LegacyIndex { get; }

    /// <summary>模式下拉框 / 切换器里显示的标题。</summary>
    string Title { get; }

    /// <summary>跟在标题后面的小字（如「尝鲜demo」），没有就留空。</summary>
    string Subtitle { get; }

    /// <summary>功能开关是否放行（读 FeatureSettings）。关掉 = 可见但锁住。</summary>
    bool IsEnabled { get; }

    /// <summary>开了「最简大小模式」时是否缩到紧凑尺寸（时间 / 通知 = true）。</summary>
    bool PreferCompact { get; }

    /// <summary>卡片内容视图（UserControl 实例）。</summary>
    Control Content { get; }

    /// <summary>
    /// 是否从卡片菜单里隐藏（0.11.0.0-dev.1）。默认 false。
    /// PockAi 问答用它在不满足启用条件时彻底隐身；传统 AI 卡用它给 PockAi 让位。
    /// </summary>
    bool IsHidden => false;

    /// <summary>
    /// 卡片锁定（不可选）时状态栏显示的提示。空 = 用默认的「请在主设置内开启」（0.11.0.0-dev.1）。
    /// 下拉框的锁形图标沿用 <see cref="IsEnabled"/>。
    /// </summary>
    string? LockedHint => null;

    /// <summary>切换到这张卡片时调用（重建列表、刷新数据、显示欢迎语等）。</summary>
    void OnActivated();

    /// <summary>底部状态栏提示（当前卡片激活时显示）。没有就返回 null，保留上一条文字。</summary>
    string? StatusHint => null;

    /// <summary>离开这张卡片时调用。</summary>
    void OnDeactivated();

    /// <summary>每秒一次（与窗口主计时器同拍）。AI 解锁检查、时钟刷新在这里做。</summary>
    void OnTick();

    /// <summary>
    /// 动画帧（约 50ms，仅在有通知事项时驱动）。滚动 / 打字机动画在这里做；
    /// 不需要动画的卡片留空即可。
    /// </summary>
    void OnAnimationTick(double speed);

    /// <summary>设置变化后让卡片按新配置重建内容（设置页「即时生效」）。</summary>
    void ReloadSettings();

    /// <summary>窗口关闭 / 插件卸载时清理（取消提醒、停计时器）。</summary>
    void OnShutdown();
}

/// <summary>
/// 卡片注册表：卡片的唯一清单。加一张新卡 = 注册一个新实现，不碰窗口代码。
/// 顺序即下拉框顺序，与旧配置 Mode 编号一一对应。
/// </summary>
public sealed class CardRegistry(IReadOnlyList<ICard> cards)
{
    public IReadOnlyList<ICard> Cards { get; } = cards;

    public ICard? ById(string id)
    {
        foreach (var card in Cards)
        {
            if (card.Id == id)
            {
                return card;
            }
        }

        return null;
    }

    public ICard? ByLegacyIndex(int index)
    {
        foreach (var card in Cards)
        {
            if (card.LegacyIndex == index)
            {
                return card;
            }
        }

        return null;
    }

    /// <summary>全部关掉时至少留一个能用的，避免窗口一片空白。</summary>
    public ICard FirstEnabled()
    {
        foreach (var card in Cards)
        {
            if (card.IsEnabled)
            {
                return card;
            }
        }

        return Cards[0];
    }
}
