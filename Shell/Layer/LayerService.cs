using System;
using System.Collections.Generic;
using System.Diagnostics;
using Avalonia.Controls;
using ClassSidePocket.Models;
using ClassSidePocket.Shell.Bridge;

namespace ClassSidePocket.Shell.Layer;

/// <summary>
/// 窗口层级服务：普通 / 置顶 / 置底 / 跟随主窗口四种模式的套用与校正。
/// </summary>
/// <remarks>
/// 红线（HANDOFF §2③）：置底时必须先查 Z 序、再按需压底——
/// 盲发 <c>SetWindowPos(HWND_BOTTOM)</c> 会扰动整个桌面窗口 Z 序，表现为周期性闪烁、
/// 主程序和托盘跟着被压底。Win32 细节见 <see cref="DesktopLayer"/>。
/// <para>
/// 0.10.9-dev 修「上课一直顶层」的层级部分：
/// ① 新增「跟随主窗口」档并设为默认——镜像宿主 Settings.WindowLayer（CI：0 置底 / 1 置顶），
///    宿主是置底插件就跟着置底；之前 CSP 默认置顶 + 宿主/ATI 都藏了，只剩它压在课件上；
/// ② 置底判定从「必须紧挨主窗正后方」改为「下方有外来普通窗口」（ATI 思路）——
///    任何窗口插进 Z 序不再误判、不再每秒扰动 Z 序；
/// ③ 机会性压底节流 1.5s + 竞争让步（10s 内压 4 次 = 有东西在抢，主动放弃防频闪）。
/// </para>
/// </remarks>
public sealed class LayerService(Func<PocketSettings?> settings, Func<Window?> window)
{
    /// <summary>两次实际压底之间的最小间隔（毫秒）。</summary>
    private const int ReassertMinIntervalMs = 1500;

    /// <summary>竞争让步阈值：10 秒窗口内压底达到该次数即判定“有东西在跟我们抢层级”。</summary>
    private const int ContentionLimit = 4;

    private bool _backingOff;
    private DateTime _lastReassert = DateTime.MinValue;
    private readonly Queue<DateTime> _recentReasserts = new();

    /// <summary>
    /// 按设置解析实际层级。「跟随主窗口」读宿主设置；拿不到宿主时按置底处理——
    /// 班机大屏下置顶会压住课件 / 主界面，置底才是安全兜底（0.12.0.6 起）。
    /// </summary>
    private WindowLayer ResolveLayer()
    {
        var value = Math.Clamp(settings()?.Layer ?? (int)WindowLayer.FollowHost, 0, (int)WindowLayer.FollowHost);
        if (value != (int)WindowLayer.FollowHost)
        {
            return (WindowLayer)value;
        }

        var hostLayer = HostBridge.GetHostWindowLayer();
        if (hostLayer is null)
        {
            return WindowLayer.Bottom;
        }

        return hostLayer == 0 ? WindowLayer.Bottom : WindowLayer.Topmost;
    }

    /// <summary>
    /// 按设置套用窗口层级：普通 / 置顶 / 置底 / 跟随主窗口。
    /// 置底 = 贴在 ClassIsland 主窗口正后方，只和主窗口比 Z 序，
    /// 不去和桌面图标、任务栏抢最底位（那样会连累主程序和托盘一起被压底）。
    /// </summary>
    public void Apply()
    {
        var win = window();
        if (win is null)
        {
            return;
        }

        // 用户在设置页显式切层级 = 重新参与竞争判定
        _backingOff = false;
        _recentReasserts.Clear();

        var layer = ResolveLayer();
        win.Topmost = layer == WindowLayer.Topmost;

        if (layer == WindowLayer.Bottom)
        {
            Reassert();
        }
    }

    /// <summary>
    /// 校正置底：先判「是否真的被外来普通窗口顶起」，只有需要时才调一次 SetWindowPos。
    /// 节流 + 竞争让步见类注释。
    /// </summary>
    public void Reassert()
    {
        var win = window();
        if (win is null || ResolveLayer() != WindowLayer.Bottom)
        {
            return;
        }

        if (_backingOff)
        {
            return; // 已让步：不再参与竞争（下次设置页显式 Apply 时重置）
        }

        if ((DateTime.Now - _lastReassert).TotalMilliseconds < ReassertMinIntervalMs)
        {
            return;
        }

        if (!DesktopLayer.IsRaisedAboveForeignWindow(win))
        {
            return; // 没被顶起：零动作（这是「不闪」的关键）
        }

        _recentReasserts.Enqueue(DateTime.Now);
        while (_recentReasserts.Count > 0 && (DateTime.Now - _recentReasserts.Peek()).TotalSeconds > 10)
        {
            _recentReasserts.Dequeue();
        }

        if (_recentReasserts.Count >= ContentionLimit)
        {
            // 有别的窗口在反复跟我们抢层级：主动让步，避免无限互压（ATI 同款策略）
            _backingOff = true;
            Debug.WriteLine("[ClassSidePocket] 置底竞争让步：10 秒内压底 4 次，放弃继续压（下次设置页切换层级时重置）");
            return;
        }

        var main = HostBridge.GetMainWindow();
        var mainHandle = main?.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

        if (mainHandle != IntPtr.Zero && mainHandle != DesktopLayer.HandleOf(win))
        {
            DesktopLayer.SendBehind(win, mainHandle);
        }
        else if (!DesktopLayer.IsAtBottom(win))
        {
            DesktopLayer.SendToBottom(win);
        }

        _lastReassert = DateTime.Now;
    }
}
