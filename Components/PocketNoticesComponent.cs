using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ClassSidePocket.Components;

/// <summary>
/// 岛上通知组件的设置（0.10.4-dev）。轮换秒数实际存储在
/// <see cref="PocketSettings.Notices"/>（IslandRotateSeconds），由 Side Pocket 自己的设置页管理，
/// 这里只占位满足 <see cref="ComponentBase{TSettings}"/> 的泛型契约。
/// </summary>
public sealed class PocketNoticesComponentSettings : ObservableObject
{
}

/// <summary>
/// ClassIsland 主界面（岛）上的「Pocket 通知」组件（0.10.4-dev，bug8）：
/// 把 Side Pocket 的通知事项同步到主界面组件区——
/// 多条通知按设置的秒数自动轮换；没有通知时显示「没有新的通知哦」。
/// 数据源直接读 PocketPlugin.Current.Settings（同进程，无需 IPC），
/// 组件自身每秒轻量刷新，轮换间隔到点才换内容。
/// </summary>
[ComponentInfo("7c1f2a94-5e6b-4b7d-9a31-0c8d2e6f4b18", "Pocket 通知", "\uE7E7",
    "在 ClassIsland 主界面上同步显示 Side Pocket 的通知事项；多条通知自动轮换显示")]
public sealed class PocketNoticesComponent : ComponentBase<PocketNoticesComponentSettings>
{
    private readonly TextBlock _main = new()
    {
        TextWrapping = TextWrapping.Wrap,
        TextTrimming = TextTrimming.CharacterEllipsis,
        MaxLines = 3
    };

    private readonly TextBlock _meta = new() { Opacity = 0.6, FontSize = 11 };

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    private int _secondsLeft;
    private int _index = -1;

    public PocketNoticesComponent()
    {
        Content = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 2,
            Children = { _main, _meta }
        };

        _timer.Tick += (_, _) => Tick();
        AttachedToVisualTree += (_, _) =>
        {
            _timer.Start();
            Tick();
        };
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    private void Tick()
    {
        var plugin = PocketPlugin.Current;
        var notices = plugin?.Settings.Notices
            .Where(n => !string.IsNullOrWhiteSpace(n.Text))
            .ToList();

        if (plugin is null || notices is not { Count: > 0 })
        {
            _main.Text = "没有新的通知哦";
            _main.Opacity = 0.5;
            _meta.Text = "";
            _index = -1;
            return;
        }

        _main.Opacity = 1.0;

        // 轮换：间隔 = 设置的秒数（2–120，读 Side Pocket 自己的通知设置）
        var rotateSeconds = Math.Clamp(plugin.Settings.Notice.IslandRotateSeconds, 2, 120);
        if (_secondsLeft <= 0 || _index < 0 || _index >= notices.Count)
        {
            _index = (_index + 1) % notices.Count;
            _secondsLeft = rotateSeconds;
        }

        var notice = notices[_index];
        _main.Text = notice.Text;
        _meta.Text = $"{_index + 1}/{notices.Count} · {notice.DisplayTime} · {rotateSeconds}s 后换下一条";
        _secondsLeft--;
    }
}
