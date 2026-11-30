using System;
using System.Collections.Generic;
using Avalonia;

namespace ClassSidePocket.Shell.Geometry;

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
}
