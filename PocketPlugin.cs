using System;
using System.IO;
using Avalonia.Threading;
using ClassIsland.Core;
using ClassIsland.Core.Abstractions;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Extensions.Registry;
using ClassIsland.Shared.Helpers;
using ClassSidePocket.Migrations;
using ClassSidePocket.Models;
using ClassSidePocket.Services.Notifications;
using ClassSidePocket.Views;
using ClassSidePocket.Views.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ClassSidePocket;

/// <summary>
/// 插件入口点。ClassIsland 会在启动时加载带有 <see cref="PluginEntranceAttribute"/> 的类。
/// </summary>
[PluginEntrance]
public class PocketPlugin : PluginBase
{
    /// <summary>
    /// 设置页 ID。面板里的「设置 ClassSidePocket」就是导航到
    /// classisland://app/settings/classisland.pocket 打开这一页。
    /// </summary>
    public const string SettingsPageId = "classisland.pocket";

    private PocketWindow? _window;

    /// <summary>
    /// 托盘「退出 Side Pocket」后的会话标志：本次 ClassIsland 运行期间不再自动弹窗，
    /// 重启 CI 后清零恢复显示（0.10.4-dev，托盘入口配套）。
    /// </summary>
    public bool TerminateRequested { get; set; }

    /// <summary>托盘入口（0.10.4-dev）。AppStarted 挂载、AppStopping 释放。</summary>
    private Services.Tray.CspTrayIcon? _trayIcon;

    /// <summary>面板主窗口（未显示时为 null）。窗口设置弹窗的「小幕布」用它的真实位置 / 大小做预览。</summary>
    public PocketWindow? MainWindow => _window;

    /// <summary>OOBE 引导窗口（0.10.5-dev）。重走时复用已有实例。</summary>
    private Views.OobeWindow? _oobe;

    /// <summary>
    /// 当前插件实例，供设置页读写配置使用。
    /// </summary>
    public static PocketPlugin? Current { get; private set; }

    /// <summary>
    /// 面板设置，保存在 <see cref="PluginBase.PluginConfigFolder"/> 目录下的 Settings.json 中。
    /// </summary>
    public PocketSettings Settings { get; private set; } = new();

    private string SettingsPath => Path.Combine(PluginConfigFolder, "Settings.json");

    /// <summary>
    /// 窗口位置 / 大小被拖动改变时触发，设置页用它把 X、Y、宽、高同步回输入框。
    /// </summary>
    public event EventHandler? WindowBoundsChanged;

    internal event Action? SettingsLayoutChanged;
    internal event Action? TimetableEnabledChanged;

    internal void SetTimetableEnabled(bool enabled)
    {
        if (Settings.Features.Timetable == enabled) return;
        Settings.Features.Timetable = enabled;
        TimetableEnabledChanged?.Invoke();
    }

    internal void ToggleSettingsLayout()
    {
        Settings.UseClassicSettings = !Settings.UseClassicSettings;
        SaveSettings();
        SettingsLayoutChanged?.Invoke();
    }

    /// <summary>
    /// 主窗口可见性变化时触发（UI 线程，0.10.6-dev 托盘状态修复配套）。
    /// 托盘菜单的「显示 / 隐藏」状态靠它实时跟上——窗口的隐藏路径不止托盘一条
    /// （上课自动隐藏、显示策略、OOBE 等），菜单必须在每次可见性变化后都重读。
    /// </summary>
    internal event EventHandler? MainWindowVisibilityChanged;

    internal void NotifyMainWindowVisibilityChanged()
        => MainWindowVisibilityChanged?.Invoke(this, EventArgs.Empty);

    public override void Initialize(HostBuilderContext context, IServiceCollection services)
    {
        Current = this;

        // 插件初始化时主程序还没启动完毕，这里只做配置加载（含 0.9.x 导入）和事件订阅
        Settings = LoadSettingsWithMigration();

        // 把设置页注册进 ClassIsland 的应用设置：一个 ClassSidePocket 分组，下面挂三个子页
        services.AddSettingsPageGroup(SettingsGroup.Id, SettingsGroup.Icon, SettingsGroup.Name);
        services.AddSettingsPage<PocketMainSettingsPage>();
        services.AddSettingsPage<PocketCardsSettingsPage>();

        // 注册提醒提供方。只有走过这一步，NotificationProviderBase 才能在
        // NotificationProviderRegistryService 里找到自己的注册信息，否则构造函数会抛异常。
        services.AddNotificationProvider<SidebarNotificationProvider>();

        // 注册岛上通知组件（0.10.4-dev，bug8）：ClassIsland 主界面组件区显示 Pocket 通知
        services.AddComponent<Components.PocketNoticesComponent>();

        AppBase.Current.AppStarted += OnAppStarted;
        AppBase.Current.AppStopping += OnAppStopping;
    }

    private void OnAppStarted(object? sender, EventArgs e)
    {
        ApplyTraySettings();

        // 0.10.10.0：AIIsland 只读探测（读安装状态与版本号，不改它任何配置）。
        // 插件加载已完成，这里拿到的 LoadedPlugins 是完整的；用户关掉「启动时检测」就跳过。
        if (Settings.Ai.DetectAiIslandOnStartup)
        {
            try
            {
                Services.Ai.AiIslandBridge.Refresh();
            }
            catch
            {
                // 探测失败只影响 AIIsland 轨道的可用性提示，不能影响插件启动
            }
        }

        // 托盘「退出」后的本会话不再自动弹窗（重启 CI 后恢复）
        if (TerminateRequested)
        {
            return;
        }

        // 0.10.5-dev：没走过 OOBE 的新装先弹引导，完成后再开主窗
        if (Settings.OobeCompleted)
        {
            Dispatcher.UIThread.Post(ShowPocket);
        }
        else
        {
            Dispatcher.UIThread.Post(ShowOobe);
        }
    }

    /// <summary>
    /// 按设置挂载 / 移除托盘图标（0.10.4-dev）。设置页开关与启动时都会调用。
    /// </summary>
    public void ApplyTraySettings()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (Settings.TrayIconEnabled)
            {
                _trayIcon ??= new Services.Tray.CspTrayIcon(this);
                _trayIcon.Attach();
            }
            else
            {
                _trayIcon?.Dispose();
                _trayIcon = null;
            }
        });
    }

    private void OnAppStopping(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() => _trayIcon?.Dispose());
        SaveSettings();
    }

    /// <summary>
    /// 加载设置并执行迁移；新配置目录为空而旧目录（ClassIsland.Sidebar）存在时，
    /// 执行首启导入：读旧 Settings.json → 迁移 → 写入新目录，旧目录原样保留作天然备份。
    /// 这是 0.10-dev 改插件 id 后「配置跟人走」的关键一步。
    /// </summary>
    private PocketSettings LoadSettingsWithMigration()
    {
        var settings = ConfigureFileHelper.LoadConfig<PocketSettings>(SettingsPath);

        // 首启导入：新目录里还没有 Settings.json，但旧插件目录里有
        if (!File.Exists(SettingsPath))
        {
            var legacyPath = FindLegacySettingsPath();
            if (legacyPath is not null)
            {
                try
                {
                    var imported = ConfigureFileHelper.LoadConfig<PocketSettings>(legacyPath);
                    imported.ConfigVersion = Math.Min(imported.ConfigVersion, 5);
                    SettingsMigrator.Migrate(imported);

                    // 0.10.5-dev：导入者也是老用户，不打扰——默认档不弹 OOBE，设置页可重走
                    imported.OobeCompleted = true;
                    ConfigureFileHelper.SaveConfig(SettingsPath, imported);
                    return imported;
                }
                catch
                {
                    // 导入失败不阻断启动：按新装处理（Settings 已是默认值）
                }
            }

            SettingsMigrator.Migrate(settings);
            SaveSettings();
            return settings; // 全新安装：OobeCompleted 保持 false → 启动时弹 OOBE
        }

        SettingsMigrator.Migrate(settings);

        // 0.10.5-dev：设置文件已存在 = 升级老用户（或导入过 0.9.x 的配置），
        // 不弹 OOBE；幂等——之后每次启动再置无副作用，设置页随时可重走
        settings.OobeCompleted = true;
        return settings;
    }

    /// <summary>
    /// 旧插件（0.9.x ClassIsland.Sidebar）的 Settings.json 路径；不存在返回 null。
    /// 目录名由插件 id 决定，新 id 换了目录，旧目录与本目录同级。
    /// </summary>
    private string? FindLegacySettingsPath()
    {
        try
        {
            var parent = Directory.GetParent(PluginConfigFolder)?.FullName;
            if (string.IsNullOrEmpty(parent))
            {
                return null;
            }

            var legacy = Path.Combine(parent, "ClassIsland.Sidebar", "Settings.json");
            return File.Exists(legacy) ? legacy : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 显示面板窗口（如果已经打开则激活它）。
    /// </summary>
    public void ShowPocket()
    {
        // 0.10.6-dev：显式显示 = 清除「用户手动隐藏」，否则「上课时隐藏」轮询会把它再藏回去
        _window?.DisplayPolicy.SetUserHidden(false);

        if (_window is { IsVisible: true })
        {
            _window.Activate();
            return;
        }

        // 隐藏（托盘「隐藏」）过的窗口实例直接复用：重新 Show 并再放一次渐显
        if (_window is { } existing)
        {
            existing.Show();
            existing.PlayShowFade();
            return;
        }

        _window = new PocketWindow(this);
        _window.Closed += (_, _) => _window = null; // 已关闭的窗口不能重新 Show，置空走新建
        _window.Show();
    }

    /// <summary>
    /// 显示 OOBE 引导（0.10.5-dev）：首启自动弹，设置页「重走 OOBE」按钮也走这里。
    /// 窗口关闭（完成或中途退出）时统一由 <see cref="CompleteOobe"/> 收尾。
    /// </summary>
    public void ShowOobe()
    {
        if (_oobe is { IsVisible: true })
        {
            _oobe.Activate();
            return;
        }

        _oobe = new Views.OobeWindow(this);
        _oobe.Show();
    }

    /// <summary>
    /// OOBE 收尾（OobeWindow.Closed 调用，UI 线程）：标记完成、存档、开主窗。
    /// 中途点 × 退出也一样——避免新装用户关掉 OOBE 后没有主窗可找。
    /// </summary>
    public void CompleteOobe()
    {
        Settings.OobeCompleted = true;
        SaveSettings();
        ShowPocket();
    }

    /// <summary>
    /// 隐藏面板窗口（托盘「隐藏」入口用；窗口实例保留，「显示」直接复用）。
    /// 0.10.6-dev：同步置「用户手动隐藏」标志——必须先于异步 Hide 置位，否则轮询
    /// 会在 Hide 真正执行前后把窗口 Restore 回来（表现为托盘隐藏没反应 / 窗口自己回来）。
    /// 0.10.9-dev：上课收边态先无动画还原位置再藏——否则下次「显示」窗口还停在把手位（屏外）。
    /// </summary>
    public void HidePocket()
    {
        if (_window is { IsVisible: true })
        {
            _window.DisplayPolicy.SetUserHidden(true);
            Dispatcher.UIThread.Post(() =>
            {
                _window?.UndockForHide();
                _window?.Hide();
            });
        }
    }

    /// <summary>
    /// 让已经打开的窗口重新读取外观设置（设置页保存后调用）。
    /// </summary>
    public void ApplyAppearance()
    {
        if (_window is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => _window?.ApplyAppearance());
    }

    /// <summary>
    /// 让已经打开的窗口按最新设置重新套用窗口尺寸（设置页改完尺寸后调用）。
    /// force = true 时跳过“不打断用户拖拽”的保护，设置页的显式应用必须传 true。
    /// </summary>
    public void ApplyWindowMetrics(bool force = false)
    {
        if (_window is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => _window?.ApplySizeForCurrentMode(force));
    }

    /// <summary>
    /// 让窗口按显示策略（常显 / 跟随主界面 / 上课时隐藏）立即校正可见性。
    /// </summary>
    public void ApplyDisplayPolicy()
    {
        if (_window is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => _window?.ApplyDisplayPolicy());
    }

    /// <summary>
    /// 让窗口按最新设置重新套用窗口层级（普通 / 置顶 / 置底）。
    /// </summary>
    public void ApplyWindowLayer()
    {
        if (_window is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => _window?.ApplyWindowLayer());
    }

    /// <summary>
    /// 让窗口把设置里的 X / Y 坐标应用上去。
    /// </summary>
    public void ApplyWindowPosition()
    {
        if (_window is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => _window?.ApplyPositionFromSettings());
    }

    /// <summary>
    /// 设置页改了位置模式 / 磁吸坐标后立即套用。
    /// </summary>
    public void ApplyWindowPositionMode()
    {
        if (_window is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => _window?.ApplyPositionMode());
    }

    /// <summary>
    /// 设置页改了收起尺寸后立即套用。
    /// </summary>
    public void ApplyCollapsedSize()
    {
        if (_window is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => _window?.ApplyCollapsedSizeImpl());
    }

    /// <summary>
    /// 设置页改了呈现模式后立即切换。
    /// </summary>
    public void ApplyPresentationMode()
    {
        if (_window is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => _window?.ApplyPresentationMode());
    }

    /// <summary>
    /// 卡片设置改完后，让窗口按新配置重建内容。
    /// </summary>
    public void ApplyRuntimeSettings()
    {
        if (_window is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => _window?.ReloadSettings());
    }

    /// <summary>
    /// 窗口被拖动 / 缩放过了（位置服务广播；设置页用它同步输入框）。
    /// </summary>
    public void NotifyBoundsChanged() => WindowBoundsChanged?.Invoke(this, EventArgs.Empty);

    public void SaveSettings() => ConfigureFileHelper.SaveConfig(SettingsPath, Settings);
}
