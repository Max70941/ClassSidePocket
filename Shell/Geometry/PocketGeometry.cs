using System;
using System.Collections.Generic;
using Avalonia;

namespace ClassSidePocket.Shell.Geometry;

/// <summary>参与置底判定的一条 Z 序窗口描述（运行时由 DesktopLayer 从 Win32 收集）。</summary>
public readonly record struct ZOrderWindowInfo(bool IsOwnProcess, bool IsShell, bool IsTopmostBand, bool IsNoActivate);

/// <summary>
/// 窗口几何的纯函数集：DIP ↔ 物理像素换算、贴右缘磁吸、屏幕内钳制。
/// </summary>
/// <remarks>
/// 纯函数判定：不读 this、不碰控件、不看时钟。
/// DPI 口径红线：位置一律物理像素（PixelPoint），尺寸一律 DIP，
/// 换算必须过 <paramref name="scale"/>。这类 bug 无头渲染测不出来，只有
/// 125% / 150% 缩放或混合 DPI 多屏实机才炸——改这里的任何公式都要实机确认。
/// </remarks>
public static class PocketGeometry
{
    /// <summary>磁吸右缘时留出的空隙（DIP）。</summary>
    public const double EdgeMargin = 12;

    /// <summary>
    /// 把一个 DIP 尺寸换算成物理像素（四舍五入）。
    /// </summary>
    public static int ToPixels(double dip, double scale) => (int)Math.Round(dip * scale);

    /// <summary>
    /// 保持右缘不动，按新宽度重新计算窗口左上角 X。
    /// </summary>
    public static PixelPoint KeepRightEdge(PixelPoint current, double oldWidthDip, double newWidthDip, double scale)
    {
        var right = current.X + ToPixels(oldWidthDip, scale);
        return new PixelPoint(right - ToPixels(newWidthDip, scale), current.Y);
    }

    /// <summary>
    /// 磁吸右侧的目标位置：贴屏幕右缘，<paramref name="offsetXPx"/>（物理像素）向左微调，
    /// <paramref name="topPx"/> &lt; 0 时保持当前 Y。
    /// </summary>
    public static PixelPoint SnapRight(
        PixelPoint current, double widthDip, double scale,
        PixelRect workingArea, int offsetXPx, int topPx)
    {
        // 0.12.0.8：拿不到工作区（宽 / 高为 0，启动瞬间屏幕枚举未就绪）时不摆位，
        // 保持原位置——否则会按 0 算出负坐标把窗口丢出屏幕。
        if (workingArea.Width <= 0 || workingArea.Height <= 0)
        {
            return current;
        }

        var width = ToPixels(widthDip, scale);
        var margin = ToPixels(EdgeMargin, scale) + Math.Clamp(offsetXPx, 0, 400);
        var x = workingArea.Right - width - margin;
        var y = topPx >= 0 ? topPx : current.Y;
        y = Math.Clamp(y, workingArea.Y, Math.Max(workingArea.Y, workingArea.Bottom - 40));
        return new PixelPoint(x, y);
    }

    /// <summary>
    /// 钳制窗口位置到屏幕工作区内。
    /// <paramref name="allowPartialEdge"/> = true（默认，收起态口径）：允许左缘出屏 40px（半露），
    /// 顶 / 底各保留 40px 可见。false（正常态口径）：整窗必须可见——正常窗口没有拖动手段，
    /// 一旦被摆到屏外就再也拉不回来，必须整窗钳制。
    /// </summary>
    /// <remarks>
    /// 0.10.6-dev 修：右 / 下边界之前不分模式写死 <c>-40</c>，且没有 height 参数——
    /// <c>fullyVisible=true</c> 名不副实，一个 320px 宽的窗口可以只露 40px（「卡在右缘」
    /// 反复复发的根因）。现在右 / 下边界按口径分算：收起态保留 40px 半露，正常态减去整窗宽高。
    /// 区间用 <see cref="Math.Max"/> 防反转（窗口比屏幕还宽时钳制上限不能小于下限）。
    /// </remarks>
    public static PixelPoint ClampToScreen(
        PixelPoint current, double widthDip, double heightDip, double scale, PixelRect workingArea, bool allowPartialEdge = true)
    {
        // 屏幕信息异常（宽或高为 0，如启动瞬间 / 锁屏时刻的窗口管理器未就绪）：
        // 不钳制，直接把原位置返回——否则会把窗口压到 (0,0) 并落盘污染存档，
        // 之后每次重启都恢复到左上角（「重启跳左上角」的根因链）。
        if (workingArea.Width <= 0 || workingArea.Height <= 0)
        {
            return current;
        }

        var width = ToPixels(widthDip, scale);
        var height = ToPixels(heightDip, scale);

        var xMin = allowPartialEdge ? workingArea.X - width + 40 : workingArea.X;
        var xMax = allowPartialEdge
            ? workingArea.Right - 40
            : Math.Max(workingArea.X, workingArea.Right - width);
        var yMin = workingArea.Y;
        var yMax = allowPartialEdge
            ? Math.Max(workingArea.Y, workingArea.Bottom - 40)
            : Math.Max(workingArea.Y, workingArea.Bottom - height);

        var x = Math.Clamp(current.X, xMin, Math.Max(xMin, xMax));
        var y = Math.Clamp(current.Y, yMin, yMax);
        return new PixelPoint(x, y);
    }

    /// <summary>
    /// 位置存档有效性判定（0.10.7-dev 修「重启跳左上角」）：
    /// 一个位置只有落在<b>任意一块</b>屏幕工作区内才算有效（窗口左上角可见）。
    /// 多屏含负坐标（左侧副屏）天然覆盖。
    /// </summary>
    /// <remarks>
    /// 调用方约定：<paramref name="workingAreas"/> 为空 = 拿不到屏幕信息，
    /// 由调用方短路放行（本函数对空列表一律返回 false，保持纯函数语义）。
    /// </remarks>
    public static bool IsPositionOnAnyScreen(PixelPoint position, IReadOnlyList<PixelRect> workingAreas)
    {
        foreach (var area in workingAreas)
        {
            if (area.Contains(position))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 首次启动（没有存档）时的默认位置：主屏工作区右缘居中。
    /// </summary>
    public static PixelPoint DefaultPosition(double widthDip, double heightDip, double scale, PixelRect workingArea)
    {
        var width = ToPixels(widthDip, scale);
        var height = ToPixels(heightDip, scale);
        return new PixelPoint(
            workingArea.Right - width - ToPixels(EdgeMargin, scale),
            workingArea.Y + Math.Max(0, (workingArea.Height - height) / 2));
    }

    /// <summary>
    /// 上课收边留在屏幕里的把手宽度（DIP，0.10.9-dev）。
    /// 6 DIP 在 125% / 150% 缩放下 ≥ 6 物理像素，可点中、可悬停。
    /// </summary>
    public const double DockStripDip = 6;

    /// <summary>
    /// 上课收边的目标位置：整窗滑出右缘，只留 <see cref="DockStripDip"/> 把手露在工作区内。
    /// y 保持当前高度并钳制在屏幕内。独立于「磁吸右侧」位置模式——收边是上课期间的临时态，
    /// 收边前位置由 PositionStore 记忆，下课 / 悬停拉回时恢复。
    /// </summary>
    public static PixelPoint DockPosition(PixelPoint current, double heightDip, double scale, PixelRect workingArea)
    {
        // 0.12.0.8：工作区无效时不摆位，避免把窗口推到屏外
        if (workingArea.Width <= 0 || workingArea.Height <= 0)
        {
            return current;
        }

        var height = ToPixels(heightDip, scale);
        var x = workingArea.Right - ToPixels(DockStripDip, scale);
        var y = Math.Clamp(current.Y, workingArea.Y, Math.Max(workingArea.Y, workingArea.Bottom - height));
        return new PixelPoint(x, y);
    }

    /// <summary>
    /// 判定窗口当前是否处于收边位（左缘已滑到把手带内，主体出屏）。
    /// 容差 2 物理像素，吸收 SetWindowPos 的取整偏差。
    /// </summary>
    public static bool IsDockedPosition(PixelPoint position, double scale, PixelRect workingArea)
    {
        if (workingArea.Width <= 0 || workingArea.Height <= 0)
        {
            return false;
        }

        var target = workingArea.Right - ToPixels(DockStripDip, scale);
        return Math.Abs(position.X - target) <= 2;
    }

    /// <summary>
    /// 置底判定的纯函数核心（ATI IsRaisedAboveForeignWindow 思路，0.10.9-dev）：
    /// 沿 Z 序向下扫，只有下方存在“别的进程的普通窗口”才算被顶起来——
    /// 桌面 Shell / 本进程 / 置顶带 / NOACTIVATE 窗口不构成遮挡，跳过继续向下看。
    /// 不再要求“紧挨主窗正后方”：CI 设置窗、语音通知窗等任何窗口插进 Z 序时
    /// 不会误判“不在后方”，也就不会每秒真发 SetWindowPos 扰动 Z 序（闪烁的温床）。
    /// </summary>
    public static bool IsRaisedAboveForeignWindow(IReadOnlyList<ZOrderWindowInfo> windowsBelow)
    {
        foreach (var w in windowsBelow)
        {
            if (w.IsShell || w.IsOwnProcess || w.IsTopmostBand || w.IsNoActivate)
            {
                continue;
            }

            return true;
        }

        return false;
    }
}
