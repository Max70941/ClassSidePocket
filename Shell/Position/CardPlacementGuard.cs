using Avalonia;
using ClassSidePocket.Shell.Geometry;

namespace ClassSidePocket.Shell.Position;

/// <summary>
/// 多窗口卡片摆位的落盘 / 恢复闸门（0.12.0.3 从 <c>PocketWindow.Layouts</c> 抽出的纯函数）。
/// <para>
/// 0.12.0.2 修「重启后窗口跳 (0,0)」时，这两段判定是直接写在窗口代码里的——窗口几何在无头环境里
/// 测不出来，逻辑回归也够不着，所以下一次大 PR 很容易「顺手」又绕开（PR #2 就是这么把防线跳掉的）。
/// 抽成纯函数后由 <c>verification/pockettest</c> 锁住语义：改坏了会当场红。
/// </para>
/// <para>对应文档：<c>docs/BUGS-2026-12-26.md</c> Bug1。</para>
/// </summary>
public static class CardPlacementGuard
{
    /// <summary>
    /// 落盘闸门：启动稳定期（warmup）内不写存档，除非是用户拖动收尾的 <paramref name="force"/>；
    /// 与所有屏幕工作区都没有交集的位置一律拒写（WM 抢位的瞬态坐标典型就是 (0,0)）。
    /// </summary>
    /// <param name="workingAreas">所有屏幕的工作区；空数组表示「拿不到」，按无法判定放行。</param>
    public static bool ShouldPersist(PixelPoint position, IReadOnlyList<PixelRect> workingAreas, bool inWarmup, bool force)
    {
        if (!force && inWarmup)
        {
            return false;
        }

        if (workingAreas.Count > 0 && !PocketGeometry.IsPositionOnAnyScreen(position, workingAreas))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// 存档判废：与所有屏幕工作区无交集 / 磁吸模式下的 (0,0) 属于启动期污染档，
    /// 恢复时应丢弃存档、回退到自动网格。
    /// <para>
    /// 0.12.0.8：不再因为负坐标判废——左侧 / 上方副屏（X 或 Y 为负）是合法位置，
    /// 存档是否存在由字典里有无该卡片条目决定。只认「是否落在某块屏幕内」。
    /// </para>
    /// </summary>
    public static bool IsArchiveValid(int left, int top, IReadOnlyList<PixelRect> workingAreas, bool magnetMode)
    {
        if (workingAreas.Count > 0 &&
            !PocketGeometry.IsPositionOnAnyScreen(new PixelPoint(left, top), workingAreas))
        {
            return false;
        }

        // 磁吸模式下 (0,0) 必为污染档：磁吸位置由屏幕边缘推出，不会正好落在原点。
        if (magnetMode && left == 0 && top == 0)
        {
            return false;
        }

        return true;
    }
}
