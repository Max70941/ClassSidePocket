// 侧边栏盒子（SidebarWindow）的无头渲染：真实实例化窗口 + Skia 截图。
// 用法：dotnet run --project verification/headless -c Release -- --cards --sidebar [输出目录]
// 说明：无头平台的屏幕是虚拟的（默认 1280x800），侧边栏按工作区右缘实时布局；
//       折叠 / 展开等状态直接调私有状态机（与真实按钮同一入口），动画关掉以便截图稳定。
using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using ClassSidePocket;
using ClassSidePocket.Models;
using ClassSidePocket.Shell.Sidebar;
using ClassSidePocket.Views;

public static class SidebarShots
{
    public static void Run(PocketPlugin plugin, string output)
    {
        var settings = plugin.Settings;
        settings.Appearance.Theme = SidebarTheme.White;
        settings.EnableShowAnimation = false;
        settings.PresentationModeKey = "sidebar";
        settings.Sidebar.CardOrder.Clear();
        settings.Sidebar.ExpandedCards.Clear();
        settings.Sidebar.RemovedCards.Clear();

        var window = new SidebarWindow(plugin);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var setState = typeof(SidebarWindow).GetMethod("SetState",
            BindingFlags.NonPublic | BindingFlags.Instance)!;
        var toggleFold = typeof(SidebarWindow).GetMethod("ToggleFold",
            BindingFlags.NonPublic | BindingFlags.Instance)!;

        var motion = (DispatcherTimer)typeof(SidebarWindow)
            .GetField("_motion", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        var slotMotion = (DispatcherTimer)typeof(SidebarWindow)
            .GetField("_slotMotion", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;

        var onMotionTick = typeof(SidebarWindow).GetMethod("OnMotionTick",
            BindingFlags.NonPublic | BindingFlags.Instance)!;
        var onSlotTick = typeof(SidebarWindow).GetMethod("OnSlotMotionTick",
            BindingFlags.NonPublic | BindingFlags.Instance)!;

        // 弹簧动画按真实时间推进：无头环境的 DispatcherTimer 不会随 RunJobs 触发，
        // 这里按真实时间手动驱动同一批步进入口，等它停稳再截图。
        void Settle()
        {
            var deadline = Stopwatch.GetTimestamp() + 3 * Stopwatch.Frequency;
            while (Stopwatch.GetTimestamp() < deadline)
            {
                Thread.Sleep(16);
                Dispatcher.UIThread.RunJobs();
                onMotionTick.Invoke(window, new object?[] { null, EventArgs.Empty });
                onSlotTick.Invoke(window, new object?[] { null, EventArgs.Empty });

                if (!motion.IsEnabled && !slotMotion.IsEnabled)
                {
                    break;
                }
            }

            Thread.Sleep(32);
            Dispatcher.UIThread.RunJobs();
        }

        void ShotNow(string name)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            using var frame = window.CaptureRenderedFrame()!;
            frame.Save(Path.Combine(output, name + ".png"));
            Console.WriteLine("sidebar-shot " + name + " " + frame.PixelSize + " bounds=" + window.Bounds);
        }

        void Shot(string name)
        {
            Settle();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            using var frame = window.CaptureRenderedFrame()!;
            frame.Save(Path.Combine(output, name + ".png"));
            Console.WriteLine("sidebar-shot " + name + " " + frame.PixelSize + " bounds=" + window.Bounds);
        }

        Shot("01-展开-控制台");

        toggleFold.Invoke(window, new object?[] { "time" });
        Shot("02-展开-下卡折叠");

        // 启动台（简约模式）：三种排列
        settings.Sidebar.BottomView = SidebarOptions.ViewLaunchpad;
        settings.Sidebar.LaunchLayout = SidebarOptions.LayoutRows;
        window.ApplySidebarSettings();
        Shot("03-启动台-大行列表");

        settings.Sidebar.LaunchLayout = SidebarOptions.LayoutGrid;
        window.ApplySidebarSettings();
        Shot("04-启动台-图标网格");

        settings.Sidebar.LaunchLayout = SidebarOptions.LayoutChips;
        window.ApplySidebarSettings();
        Shot("05-启动台-胶囊");

        settings.Sidebar.BottomView = SidebarOptions.ViewConsole;
        settings.Sidebar.LaunchLayout = SidebarOptions.LayoutRows;
        settings.Appearance.Theme = SidebarTheme.Black;
        window.ApplySidebarSettings();
        Shot("06-展开-深色");

        settings.Appearance.Theme = SidebarTheme.White;
        window.ApplySidebarSettings();
        setState.Invoke(window, new object?[] { SidebarState.Handle, false });
        Shot("07-收回-把手");

        setState.Invoke(window, new object?[] { SidebarState.Hidden, false });
        Shot("08-完全隐藏");

        // 收尾：状态机回到展开，避免下个场景读到隐藏态
        setState.Invoke(window, new object?[] { SidebarState.Open, false });

        // 侧边栏自己的背景图（与卡片各存各的）+ 模糊
        try
        {
            var bg = ClassSidePocket.Services.Appearance.DemoBackground.Create(Path.Combine(output, "bg"));
            settings.Sidebar.BackgroundImagePath = bg;
            settings.Sidebar.BlurAmount = 20;
            settings.Sidebar.Opacity = 75;
            window.ApplySidebarSettings();
            Shot("09-自定义背景");
            settings.Sidebar.BackgroundImagePath = "";
            settings.Sidebar.BlurAmount = 60;
            settings.Sidebar.Opacity = 100;
            window.ApplySidebarSettings();
        }
        catch (Exception ex)
        {
            Console.WriteLine("background demo skipped: " + ex.Message);
        }

        // 动画中途：内容不显示，只动盒子宽度（截图时故意不等动画结束）
        setState.Invoke(window, new object?[] { SidebarState.Handle, false });
        Settle();
        setState.Invoke(window, new object?[] { SidebarState.Open, true });
        for (var i = 0; i < 4; i++)
        {
            Thread.Sleep(16);
            Dispatcher.UIThread.RunJobs();
            onMotionTick.Invoke(window, new object?[] { null, EventArgs.Empty });
        }

        ShotNow("10-展开动画中途");
        Settle();

        window.Close();

        // 侧边栏专属设置页
        SidebarSettingsShot.Run(plugin, output);
        Console.WriteLine("sidebar shots done -> " + output);
    }
}
