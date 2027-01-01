using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using ClassSidePocket.Models;

namespace ClassSidePocket.Shell.Sidebar;

/// <summary>
/// 侧边栏的三个状态。所有入口（指针进出、把手、按钮、上课策略、托盘唤醒）
/// 只改状态，不各自操作控件——这是 0.12.0.4 把侧边栏从主窗口里独立出来后的统一口径。
/// </summary>
public enum SidebarState
{
    /// <summary>整窗不可见（上课「完全隐藏」/ 托盘隐藏）。</summary>
    Hidden,

    /// <summary>只剩右缘一条把手（上课「保持把手」的静止态 / 指针离开后自动收回）。</summary>
    Handle,

    /// <summary>展开。</summary>
    Open
}

/// <summary>
/// 侧边栏的行为判定（纯函数，无控件依赖，pockettest 锁住）：
/// 上课状态、是否允许自动收回、是否浮到最上层、卡片布局解析。
/// </summary>
public static class SidebarPolicy
{
    /// <summary>默认展开几张卡（「上面固定几张，其余折叠」）。</summary>
    public const int DefaultExpandedCount = 2;

    /// <summary>把上课行为夹到合法范围（0 保持把手 / 1 完全隐藏 / 2 不受影响）。</summary>
    public static int NormalizeClassBehavior(int value) => Math.Clamp(value, 0, 2);

    /// <summary>
    /// 上课时侧边栏应该停在什么状态（静止态，指针悬停仍然可以临时展开）。
    /// </summary>
    /// <param name="classBehavior">侧边栏自己的上课行为设置。</param>
    /// <param name="inClass">当前是否上课。</param>
    /// <param name="userWoke">本节课用户是否已经手动唤醒过（托盘显示 / 点把手）。</param>
    public static SidebarState ResolveRestingState(int classBehavior, bool inClass, bool userWoke)
    {
        if (!inClass)
        {
            return SidebarState.Open;
        }

        return NormalizeClassBehavior(classBehavior) switch
        {
            SidebarSettings.ClassHide => userWoke ? SidebarState.Open : SidebarState.Hidden,
            SidebarSettings.ClassIgnore => SidebarState.Open,
            _ => SidebarState.Handle
        };
    }

    /// <summary>指针离开后是否允许自动收回（正在操作时一律不收）。</summary>
    public static bool ShouldAutoClose(bool pointerOver, bool busy) => !pointerOver && !busy;

    /// <summary>是否应该临时浮到最上层（鼠标碰到右缘 / 指针在侧边栏里）。</summary>
    public static bool ShouldRaise(bool enabled, bool pointerNearEdge, bool pointerOver)
        => enabled && (pointerNearEdge || pointerOver);

    /// <summary>自动收回延迟（毫秒）夹到合理范围，避免 0 / 负数 / 过长。</summary>
    public static int NormalizeAutoCloseDelay(int milliseconds)
        => Math.Clamp(milliseconds <= 0 ? 850 : milliseconds, 200, 10000);

    /// <summary>
    /// 侧边栏里应该出现哪些卡片、按什么顺序：
    /// 先按存档顺序（过滤掉已拿掉 / 已不存在的），再把新出现的卡片按默认顺序补到末尾。
    /// </summary>
    public static IReadOnlyList<string> ResolveCards(
        IEnumerable<string> available,
        IReadOnlyCollection<string>? order,
        IReadOnlyCollection<string>? removed)
    {
        var all = available.ToList();
        var gone = removed is null ? new HashSet<string>() : new HashSet<string>(removed);
        var result = new List<string>();
        var seen = new HashSet<string>();

        foreach (var id in order ?? Array.Empty<string>())
        {
            if (!all.Contains(id) || gone.Contains(id) || !seen.Add(id))
            {
                continue;
            }

            result.Add(id);
        }

        foreach (var id in all)
        {
            if (gone.Contains(id) || !seen.Add(id))
            {
                continue;
            }

            result.Add(id);
        }

        return result;
    }

    /// <summary>
    /// 哪些卡片展开显示。存档为空 = 默认展开前 <paramref name="defaultCount"/> 张；
    /// 存档里有但已经不在侧边栏里的自动忽略。
    /// </summary>
    public static IReadOnlyList<string> ResolveExpanded(
        IReadOnlyList<string> cards,
        IReadOnlyCollection<string>? expanded,
        int defaultCount = DefaultExpandedCount)
    {
        if (expanded is null || expanded.Count == 0)
        {
            return cards.Take(Math.Max(0, defaultCount)).ToList();
        }

        var wanted = new HashSet<string>(expanded);
        return cards.Where(wanted.Contains).ToList();
    }

    /// <summary>
    /// 表头「切换卡片」：把当前槽位换成下一张还没放进侧边栏的卡片。
    /// 没有可换的返回 null（按钮置灰）。
    /// </summary>
    public static string? NextCardId(
        string currentId,
        IEnumerable<string> available,
        IReadOnlyCollection<string> inSidebar,
        IReadOnlyCollection<string>? removed)
    {
        var gone = removed is null ? new HashSet<string>() : new HashSet<string>(removed);
        var used = new HashSet<string>(inSidebar) { currentId };

        foreach (var id in available)
        {
            if (!gone.Contains(id) && !used.Contains(id))
            {
                return id;
            }
        }

        return null;
    }

    /// <summary>「拿掉并记住」：从顺序里移除并写进已拿掉清单（去重）。</summary>
    public static void RemoveCard(SidebarSettings settings, string id)
    {
        settings.CardOrder.RemoveAll(x => x == id);
        settings.ExpandedCards.RemoveAll(x => x == id);
        if (!settings.RemovedCards.Contains(id))
        {
            settings.RemovedCards.Add(id);
        }
    }

    /// <summary>从控制台加回一张卡（从已拿掉清单里删掉，顺序里没有就补到末尾）。</summary>
    public static void RestoreCard(SidebarSettings settings, string id)
    {
        settings.RemovedCards.RemoveAll(x => x == id);
        if (!settings.CardOrder.Contains(id))
        {
            settings.CardOrder.Add(id);
        }
    }

    /// <summary>恢复默认布局：顺序、展开、已拿掉清单全部清空（运行时回落默认值）。</summary>
    public static void ResetLayout(SidebarSettings settings)
    {
        settings.CardOrder.Clear();
        settings.ExpandedCards.Clear();
        settings.RemovedCards.Clear();
    }
}

/// <summary>
/// 侧边栏的几何（纯函数）：宽度夹取、把手宽度、贴右缘的位置。
/// 口径与 0.12.0.3 之前的 <c>LayoutSidebar</c> 一致（位置物理像素、宽高 DIP）。
/// </summary>
public static class SidebarGeometry
{
    /// <summary>收回态露出的梯形把手宽度（DIP）。0.12.0.6 起加宽到 18，放得下一个可点中的梯形把手。</summary>
    public const double HandleWidth = 18;

    /// <summary>侧边栏最小 / 最大宽度（DIP）。设置页滑条上限与运行时夹取用同一个口径。</summary>
    public const double MinWidth = 240;

    /// <summary>侧边栏最大宽度（DIP）。</summary>
    public const double MaxWidth = 720;

    /// <summary>最小高度（DIP）。</summary>
    public const double MinHeight = 260;

    /// <summary>上下留白（DIP）。</summary>
    public const double VerticalMargin = 8;

    /// <summary>鼠标离右缘多近算「碰到右缘」（物理像素）。</summary>
    public const int EdgeThreshold = 24;

    /// <summary>把设置里的宽度夹到 [最小, min(最大, 屏幕可用宽度)]。</summary>
    public static double ClampWidth(double requested, PixelRect area, double scale)
    {
        var available = area.Width / (scale <= 0 ? 1 : scale);
        return Math.Clamp(requested, MinWidth, Math.Max(MinWidth, Math.Min(MaxWidth, available)));
    }

    /// <summary>窗口高度（DIP）：撑满工作区高度减上下留白。</summary>
    public static double Height(PixelRect area, double scale)
        => Math.Max(MinHeight, area.Height / (scale <= 0 ? 1 : scale) - VerticalMargin * 2);

    /// <summary>按展开进度（0 = 把手，1 = 全展开）算真实窗口宽度（DIP）。</summary>
    public static double Width(double full, double amount)
        => Math.Round(HandleWidth + (full - HandleWidth) * Math.Clamp(amount, 0, 1));

    /// <summary>贴右缘的位置（物理像素）：右缘永远贴工作区右缘。</summary>
    public static PixelPoint Position(PixelRect area, double scale, double widthDip)
    {
        var s = scale <= 0 ? 1 : scale;
        return new PixelPoint(
            area.Right - (int)Math.Round(widthDip * s),
            area.Y + (int)Math.Round(VerticalMargin * s));
    }

    /// <summary>指针是否贴着工作区右缘（用于「鼠标碰到右缘就浮上来」）。</summary>
    public static bool IsNearRightEdge(PixelPoint cursor, PixelRect area, int threshold = EdgeThreshold)
        => cursor.X >= area.Right - threshold && cursor.Y >= area.Y && cursor.Y <= area.Bottom;
}
