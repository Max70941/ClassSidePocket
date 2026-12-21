using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using ClassSidePocket.PresentationModes;

namespace ClassSidePocket.Views.Settings;

internal static class SettingsNavigation
{
    // 始终保留四个页面的实例。切换只改变可见性和位移，不重新加载表单。
    public static void Connect(TabStrip tabs, Panel pages, Border indicator, TextBlock hint)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        var line = new TranslateTransform();
        indicator.RenderTransform = line;
        var index = 0;
        var incoming = new TranslateTransform();
        var outgoing = new TranslateTransform();
        var previous = 0;
        var started = 0L;
        var origin = 0d;
        double Position() => (index + .5) * tabs.Bounds.Width / pages.Children.Count - indicator.Width / 2;

        void Finish()
        {
            timer.Stop();
            for (var i = 0; i < pages.Children.Count; i++)
            {
                var page = pages.Children[i];
                page.IsVisible = i == index;
                page.IsHitTestVisible = i == index;
                page.Opacity = 1;
                page.RenderTransform = null;
            }
            line.X = Position();
        }

        void Draw(double elapsed)
        {
            var progress = PocketMotion.Progress(elapsed, PocketMotion.NormalMs);
            if (progress >= 1)
            {
                Finish();
                return;
            }
            var shift = Math.Sign(index - previous) * PocketMotion.Slide;
            incoming.X = shift * (1 - PocketMotion.Entrance.Ease(progress));
            outgoing.X = -shift * PocketMotion.Entrance.Ease(PocketMotion.Progress(elapsed, PocketMotion.FastMs));
            var fade = PocketMotion.Progress(elapsed, PocketMotion.FadeMs);
            pages.Children[index].Opacity = fade;
            pages.Children[previous].Opacity = 1 - fade;
            line.X = origin + (Position() - origin) * PocketMotion.Reposition.Ease(progress);
        }

        timer.Tick += (_, _) => Draw(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        tabs.SizeChanged += (_, _) => Finish();
        tabs.DetachedFromVisualTree += (_, _) => Finish();
        tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source != tabs || tabs.SelectedIndex < 0 || tabs.SelectedIndex == index) return;
            origin = line.X;
            previous = index;
            index = tabs.SelectedIndex;
            hint.Text = index == 2 ? "AI 设置需手动保存" : "更改自动保存";
            Finish();
            if (!tabs.IsLoaded || !PocketMotion.Enabled) return;
            pages.Children[previous].IsVisible = true;
            pages.Children[previous].RenderTransform = outgoing;
            pages.Children[index].RenderTransform = incoming;
            started = Stopwatch.GetTimestamp();
            Draw(0);
            timer.Start();
        };
    }
}
