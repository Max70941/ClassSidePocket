using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.VisualTree;
using ClassIsland.Core;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Shared;

namespace ClassSidePocket.Shell.Bridge;

/// <summary>
/// 对 ClassIsland 宿主能力的封装：取主窗口、读宿主可见性 / 层级设置、走 URI 导航、重启本体、打开外部目标。
/// 这些调用都要考虑“不在 ClassIsland 里”（例如单元测试）的情况，所以全部做了空值保护。
/// </summary>
/// <remarks>
/// 0.10.9-dev 新增宿主可见性探测（修「跟随主界面从不触发」）：
/// CI 2.x 隐藏主界面<b>不调 Hide()</b>，而是用样式选择器把内容根 <c>GridRoot.IsVisible</c> 置 false
/// （MainWindow.axaml:135-164，五条隐藏规则全部作用于 GridRoot），窗口本身恒 <c>IsVisible == true</c>。
/// 只看窗口可见性永远判“可见”——之前几轮修复都在修 mode 2 的判定口径，mode 1 的读数源从头没动过。
/// </remarks>
public static class HostBridge
{
    /// <summary>
    /// 取 ClassIsland 主窗口。宿主还没初始化好时返回 null。
    /// 0.10.9-dev 加回退查找：早期启动 / 主窗重建期 <c>AppBase.MainWindow</c> 可能为 null，
    /// 按类型名在已开窗口里找（ATI ResolveHostMainWindowAv 同思路），排除 Splash。
    /// </summary>
    public static Window? GetMainWindow()
    {
        try
        {
            if (AppBase.Current?.MainWindow is { } main)
            {
                return main;
            }

            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                foreach (var w in desktop.Windows)
                {
                    var name = w.GetType().Name;
                    if (name.Contains("MainWindow") && !name.Contains("Splash"))
                    {
                        return w;
                    }
                }
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 宿主主界面可见性三态评估（纯函数，无头测试用）。
    /// </summary>
    /// <param name="windowVisible">宿主主窗口本身是否可见（Window.IsVisible）。</param>
    /// <param name="contentRootVisible">内容根 GridRoot 是否可见（2.1.0 的隐藏就是把它置 false）。</param>
    /// <param name="requestedVisible">
    /// 新版 CI（2.1.1+）的“目标可见性”附加属性：隐藏是 250ms 过场动画，起播即翻转，
    /// 读它才能与主界面同步起播；2.1.0 没有这个属性，传 null 按 GridRoot 现值算。
    /// </param>
    public static bool EvaluateHostVisibility(bool windowVisible, bool contentRootVisible, bool? requestedVisible)
        => windowVisible && contentRootVisible && (requestedVisible ?? true);

    // 内容根缓存：主窗重建（换实例）时才重扫视觉树，平时只读属性
    private static Window? _contentRootOwner;
    private static Control? _contentRoot;
    private static MethodInfo? _requestedGetter;
    private static bool _requestedGetterResolved;

    /// <summary>
    /// 宿主主界面当前是否“对用户可见”。返回 null = 拿不到宿主主窗（早期启动 / 非 CI 环境），
    /// 调用方应保持现状不动。
    /// </summary>
    /// <remarks>
    /// 判定链与 ATI HostMainWindowIsVisibleAv 同构：窗口 → 内容根 GridRoot → 目标可见性。
    /// 有 <c>GetIsContentVisibleRequested</c> 附加属性（新版 CI）以它为准，没有（2.1.0）看 GridRoot 现值。
    /// 故意不反射复算宿主隐藏规则（HideMode / HideRules...）：观测“结果”比复算“过程”稳，
    /// 宿主将来加新隐藏规则（如 OverlayOpened）这里零成本跟进。
    /// </remarks>
    public static bool? GetHostContentVisible()
    {
        try
        {
            var main = GetMainWindow();
            if (main is null)
            {
                return null;
            }

            if (!main.IsVisible)
            {
                return false;
            }

            var root = GetContentRoot(main);
            if (root is null)
            {
                return true; // 找不到内容根（宿主结构变了）：退回窗口口径，不误隐藏
            }

            var requested = TryGetRequestedContentVisible(root);
            return EvaluateHostVisibility(true, root.IsVisible, requested);
        }
        catch
        {
            return null;
        }
    }

    private static Control? GetContentRoot(Window main)
    {
        if (_contentRoot is not null && ReferenceEquals(_contentRootOwner, main))
        {
            return _contentRoot;
        }

        Control? found = null;
        foreach (var v in main.GetVisualDescendants())
        {
            if (v is Control { Name: "GridRoot" } c)
            {
                found = c;
                break;
            }
        }

        _contentRoot = found;
        _contentRootOwner = main;
        return found;
    }

    /// <summary>
    /// 反射读新版 CI 的目标可见性附加属性（ClassIsland.MainWindow.GetIsContentVisibleRequested(Visual)）。
    /// 2.1.0 没有这个方法，缓存一次 null 不再重试。
    /// </summary>
    private static bool? TryGetRequestedContentVisible(Control root)
    {
        if (!_requestedGetterResolved)
        {
            _requestedGetterResolved = true;
            try
            {
                var windowType = root.GetType().Assembly.GetType("ClassIsland.MainWindow");
                _requestedGetter = windowType?.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(m => m.Name == "GetIsContentVisibleRequested" && m.GetParameters().Length == 1);
            }
            catch
            {
                _requestedGetter = null;
            }
        }

        if (_requestedGetter is null)
        {
            return null;
        }

        try
        {
            return _requestedGetter.Invoke(null, [root]) as bool?;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 翻转 ClassIsland 的「显示主界面」设置（0.10.9-dev）。
    /// CI 2.x 自己从不 Hide/Show 主窗口（隐藏 = GridRoot 样式），翻转 <c>Settings.IsMainWindowVisible</c>
    /// 是它的正规开关路径（主界面右键菜单同款，MainWindow.axaml.cs:1172）。
    /// 之前直接 mainWindow.Hide()/Show() 会把宿主的可见性绑定、ExplicitShowed、置底逻辑全部搞乱。
    /// 返回 false = 拿不到宿主设置（非 CI 环境或结构变更），调用方给出提示，不要硬 Hide。
    /// </summary>
    public static bool ToggleHostMainWindow()
    {
        try
        {
            var app = AppBase.Current;
            var settings = app?.GetType().GetProperty("Settings")?.GetValue(app);
            var prop = settings?.GetType().GetProperty("IsMainWindowVisible");
            if (prop is null || !prop.CanWrite)
            {
                return false;
            }

            var current = prop.GetValue(settings) as bool? ?? true;
            prop.SetValue(settings, !current);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 宿主主窗口的层级设置（0.10.9-dev，「跟随主窗口」模式的读数源）。
    /// CI <c>Settings.WindowLayer</c>：0 = 置底，1 = 置顶（CI 没有“普通”档，默认 1 = 置顶）。
    /// 只读设置字段，天然不镜像通知时的临时置顶（ExplicitShowed）——CSP 不需要跟宿主弹通知。
    /// 拿不到返回 null。
    /// </summary>
    public static int? GetHostWindowLayer()
    {
        try
        {
            var app = AppBase.Current;
            var settings = app?.GetType().GetProperty("Settings")?.GetValue(app);
            if (settings?.GetType().GetProperty("WindowLayer")?.GetValue(settings) is int layer)
            {
                return Math.Clamp(layer, 0, 1);
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 用 ClassIsland 自己的 URI 路由打开窗口 / 设置页。
    /// </summary>
    public static void Navigate(string uri)
    {
        IAppHost.GetService<IUriNavigationService>().NavigateWrapped(new Uri(uri));
    }

    /// <summary>
    /// 重启 ClassIsland。
    /// </summary>
    public static void Restart()
    {
        var app = AppBase.Current;
        if (app is null)
        {
            throw new InvalidOperationException("不在 ClassIsland 里，无法重启。");
        }

        app.Restart();
    }

    /// <summary>
    /// 打开任意目标：ClassIsland URI、网址、本机文件或目录。
    /// 返回 false 表示这个目标无法识别。
    /// </summary>
    public static bool OpenTarget(string target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return false;
        }

        if (target.StartsWith("classisland://", StringComparison.OrdinalIgnoreCase))
        {
            Navigate(target);
            return true;
        }

        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }

        if (File.Exists(target) || Directory.Exists(target))
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }

        return false;
    }
}
