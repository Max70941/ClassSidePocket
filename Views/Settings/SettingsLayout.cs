using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using ClassSidePocket.PresentationModes;

namespace ClassSidePocket.Views.Settings;

// 两套模板只替换分组外框。输入控件、校验逻辑、未提交的 AI 设置均由原页面持有。
public sealed class SettingsSection : ContentControl
{
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<SettingsSection, string>(nameof(Title), "");
    public static readonly StyledProperty<string> DescriptionProperty =
        AvaloniaProperty.Register<SettingsSection, string>(nameof(Description), "");
    public static readonly StyledProperty<string> SummaryProperty =
        AvaloniaProperty.Register<SettingsSection, string>(nameof(Summary), "");
    public static readonly StyledProperty<Geometry?> IconProperty =
        AvaloniaProperty.Register<SettingsSection, Geometry?>(nameof(Icon));
    public static readonly StyledProperty<bool> IsExpandedProperty =
        AvaloniaProperty.Register<SettingsSection, bool>(nameof(IsExpanded));

    public string Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Description { get => GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    public string Summary { get => GetValue(SummaryProperty); set => SetValue(SummaryProperty, value); }
    public Geometry? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public bool IsExpanded { get => GetValue(IsExpandedProperty); set => SetValue(IsExpandedProperty, value); }
}

internal static class SettingsLayout
{
    public static void Connect(Control root, Button toggle, CheckBox? timetable = null)
    {
        PocketPlugin? instance = null;
        var motion = new PageMotion();
        void ResolveTheme()
        {
            root.Classes.Set("motionOff", !PocketMotion.Enabled);
            root.Classes.Set("fluentMotion", PocketMotion.Enabled &&
                root.TryFindResource("ExpanderWinUIAnimationStyle", root.ActualThemeVariant, out var theme) &&
                theme is Avalonia.Styling.ControlTheme);
            // 仅映射本插件自己的资源名，宿主未提供时沿用明暗主题备用色。
            void Brush(string local, string host)
            {
                if (root.TryFindResource(host, root.ActualThemeVariant, out var value) && value is IBrush brush)
                    root.Resources[local] = brush;
                else root.Resources.Remove(local);
            }
            Brush("PocketSettingsCard", "CardBackgroundFillColorDefaultBrush");
            Brush("PocketSettingsStroke", "CardStrokeColorDefaultBrush");
            Brush("PocketSettingsInk", "TextFillColorPrimaryBrush");
            Brush("PocketSettingsHint", "TextFillColorSecondaryBrush");
            Brush("PocketSettingsAccent", "AccentTextFillColorPrimaryBrush");
        }
        root.ActualThemeVariantChanged += (_, _) => ResolveTheme();
        root.AttachedToVisualTree += (_, _) => ResolveTheme();
        root.DetachedFromVisualTree += (_, _) => motion.Finish();
        void SyncTimetable()
        {
            if (timetable != null && instance != null)
                timetable.IsChecked = instance.Settings.Features.Timetable;
        }
        if (timetable != null)
            timetable.Click += (_, _) => PocketPlugin.Current?.SetTimetableEnabled(timetable.IsChecked == true);
        void Refresh()
        {
            var classic = PocketPlugin.Current?.Settings.UseClassicSettings == true;
            var changed = root.Classes.Contains("classicSettings") != classic;
            root.Classes.Set("classicSettings", classic);
            root.Classes.Set("modernSettings", !classic);
            toggle.Content = classic ? "返回新版" : "旧版设置";
            ToolTip.SetTip(toggle, classic ? "使用新版分组布局" : "切换为旧版平铺布局");
            if (changed && root.IsLoaded && root is ContentControl { Content: Control content })
                motion.Enter(content, classic ? 1 : -1);
        }

        root.SizeChanged += (_, e) =>
        {
            root.Classes.Set("narrowSettings", e.NewSize.Width < 380);
            root.Classes.Set("wideSettings", e.NewSize.Width >= 570);
        };
        Refresh();
        void Subscribe()
        {
            if (instance != null)
            {
                instance.SettingsLayoutChanged -= Refresh;
                instance.TimetableEnabledChanged -= SyncTimetable;
            }
            instance = PocketPlugin.Current;
            if (instance != null)
            {
                instance.SettingsLayoutChanged += Refresh;
                instance.TimetableEnabledChanged += SyncTimetable;
                SyncTimetable();
            }
            Refresh();
        }
        if (toggle.IsAttachedToVisualTree()) Subscribe();
        toggle.AttachedToVisualTree += (_, _) => Subscribe();
        toggle.DetachedFromVisualTree += (_, _) =>
        {
            if (instance != null)
            {
                instance.SettingsLayoutChanged -= Refresh;
                instance.TimetableEnabledChanged -= SyncTimetable;
            }
            instance = null;
        };
        toggle.Click += (_, _) => PocketPlugin.Current?.ToggleSettingsLayout();
    }
}
