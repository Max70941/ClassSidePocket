using System;
using Avalonia.Controls;
using Avalonia.Threading;
using ClassIsland.Core;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Shared;

namespace ClassSidePocket.Services.Tray;

/// <summary>
/// Side Pocket 的托盘入口（0.10.4-dev 新增，0.10.6-dev 改造）。
/// <para>
/// 之前用 Avalonia 的 <see cref="TrayIcon"/> 自建独立托盘图标——和 ClassIsland 的图标并排挤在
/// 右下角，两个入口容易让用户困惑，也游离在宿主体系之外。现在改为把菜单项注册进
/// ClassIsland 主托盘菜单的「更多选项」区域（参考 AIIsland 的做法）：
/// <see cref="ITaskBarIconService.MoreOptionsMenuItems"/> 是 CI 2.1.0 起公开的插件注册口。
/// </para>
/// <para>
/// 菜单：显示 / 隐藏 / 退出 Side Pocket。「退出」只关掉本次会话的面板窗口，
/// ClassIsland 重启后插件照常自启 = 天然满足「退出后重启恢复」的语义。
/// </para>
/// </summary>
public sealed class CspTrayIcon : IDisposable
{
    private NativeMenuItem? _menuItem;
    private NativeMenuItem? _showItem;
    private NativeMenuItem? _hideItem;
    private readonly PocketPlugin _plugin;

    public CspTrayIcon(PocketPlugin plugin) => _plugin = plugin;

    /// <summary>
    /// 把「Side Pocket」子菜单注册进 ClassIsland 主托盘的更多选项菜单（须在 UI 线程调用）。
    /// 宿主服务未就绪（如设计器预览）时静默放弃，不阻塞插件启动。
    /// </summary>
    public void Attach()
    {
        if (_menuItem is not null)
        {
            return;
        }

        ITaskBarIconService? tray = null;
        try
        {
            tray = IAppHost.GetService<ITaskBarIconService>();
        }
        catch
        {
            tray = null;
        }

        if (tray is null)
        {
            return;
        }

        _showItem = new NativeMenuItem("显示 Side Pocket");
        _showItem.Click += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            _plugin.TerminateRequested = false;
            _plugin.ShowPocket();
        });

        _hideItem = new NativeMenuItem("隐藏 Side Pocket");
        _hideItem.Click += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            _plugin.HidePocket();
        });

        var exit = new NativeMenuItem("退出 Side Pocket（重启 ClassIsland 后恢复）");
        exit.Click += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            _plugin.HidePocket();
            _plugin.TerminateRequested = true;
        });

        var submenu = new NativeMenu();
        submenu.Add(_showItem);
        submenu.Add(_hideItem);
        submenu.Add(new NativeMenuItemSeparator());
        submenu.Add(exit);

        _menuItem = new NativeMenuItem("Side Pocket") { Menu = submenu };
        tray.MoreOptionsMenuItems.Add(_menuItem);

        // 0.10.6-dev 修「托盘不读当前状态」：窗口可见性由多种路径改变（上课自动隐藏、
        // 显示策略、OOBE 等），只靠菜单点击后的手动刷新永远拿旧值——点「隐藏」时
        // Hide() 还是二次 Post 异步执行，刷新跑在它前面，状态必然错。现在统一改成
        // 事件驱动：窗口 IsVisible 一变就广播（见 PocketWindow），这里随之重读。
        _plugin.MainWindowVisibilityChanged += OnMainWindowVisibilityChanged;
        RefreshToggleItems();
    }

    private void OnMainWindowVisibilityChanged(object? sender, EventArgs e)
        => Dispatcher.UIThread.Post(RefreshToggleItems);

    /// <summary>根据窗口当前可见性刷新「显示 / 隐藏」两菜单项的可用性。</summary>
    private void RefreshToggleItems()
    {
        var visible = _plugin.MainWindow is { IsVisible: true };
        if (_showItem is not null)
        {
            _showItem.IsEnabled = !visible;
        }

        if (_hideItem is not null)
        {
            _hideItem.IsEnabled = visible;
        }
    }

    /// <summary>从 ClassIsland 托盘菜单里摘掉注册的子菜单（插件停用时调用）。</summary>
    public void Dispose()
    {
        _plugin.MainWindowVisibilityChanged -= OnMainWindowVisibilityChanged;

        if (_menuItem is null)
        {
            return;
        }

        try
        {
            var tray = IAppHost.GetService<ITaskBarIconService>();
            tray?.MoreOptionsMenuItems.Remove(_menuItem);
        }
        catch
        {
            // 宿主正在关停时取服务可能失败，菜单随进程一起销毁，忽略即可
        }

        _menuItem = null;
        _showItem = null;
        _hideItem = null;
    }
}
