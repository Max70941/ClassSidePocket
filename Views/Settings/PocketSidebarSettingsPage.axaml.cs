using System;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Enums.SettingsWindow;
using ClassSidePocket.Models;
using ClassSidePocket.Shell.Sidebar;

namespace ClassSidePocket.Views.Settings;

/// <summary>
/// ClassSidePocket 的「侧边栏设置」页（0.12.0.5）：
/// 尺寸、层级、上课与收回、外观、底部（控制台 / 启动台）。
/// 全部即时生效并自动保存；只有在主设置里开启侧边栏后才显示内容。
/// </summary>
[SettingsPageInfo("classisland.pocket.sidebar", "侧边栏设置", SettingsPageCategory.External)]
[Group(SettingsGroup.Id)]
public partial class PocketSidebarSettingsPage : SettingsPageBase
{
    private bool _loading;

    public PocketSidebarSettingsPage()
    {
        InitializeComponent();

        _loading = true;
        LoadValues();
        _loading = false;

        WidthSlider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) { WidthText.Text = $"{WidthSlider.Value:0}"; Apply(); } };
        HeightSlider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) { HeightText.Text = $"{HeightSlider.Value:0}"; Apply(); } };
        TopMarginSlider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) { TopMarginText.Text = $"{TopMarginSlider.Value:0}"; Apply(); } };
        BottomMarginSlider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) { BottomMarginText.Text = $"{BottomMarginSlider.Value:0}"; Apply(); } };
        RadiusSlider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) { RadiusText.Text = $"{RadiusSlider.Value:0}"; Apply(); } };
        DelaySlider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) { DelayText.Text = $"{DelaySlider.Value:0} ms"; Apply(); } };
        OpacitySlider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) { OpacityText.Text = $"{OpacitySlider.Value:0}%"; Apply(); } };
        FontScaleSlider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) { FontScaleText.Text = $"{FontScaleSlider.Value:0.00}×"; Apply(); } };
        BlurSlider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) { BlurText.Text = $"{BlurSlider.Value:0}%"; Apply(); } };

        FillHeightCheck.IsCheckedChanged += (_, _) => Apply();
        RaiseCheck.IsCheckedChanged += (_, _) => Apply();
        BottomBarCheck.IsCheckedChanged += (_, _) => Apply();
        AcrylicCheck.IsCheckedChanged += (_, _) => Apply();
        LayerCombo.SelectionChanged += (_, _) => Apply();
        ClassCombo.SelectionChanged += (_, _) => Apply();
        ThemeCombo.SelectionChanged += (_, _) => Apply();
        ViewCombo.SelectionChanged += (_, _) => Apply();
        LayoutCombo.SelectionChanged += (_, _) => Apply();
    }

    private static PocketSettings? Settings => PocketPlugin.Current?.Settings;

    private static SidebarSettings? S => Settings?.Sidebar;

    private void LoadValues()
    {
        if (S is not { } s)
        {
            return;
        }

        DisabledCard.IsVisible = !s.Enabled;
        Body.IsVisible = s.Enabled;

        WidthSlider.Value = SidebarOptions.NormalizeWidth(s.Width);
        FillHeightCheck.IsChecked = s.FillHeight;
        HeightSlider.Value = SidebarOptions.NormalizeHeight(s.Height);
        TopMarginSlider.Value = SidebarOptions.NormalizeMargin(s.TopMargin);
        BottomMarginSlider.Value = SidebarOptions.NormalizeMargin(s.BottomMargin);
        RadiusSlider.Value = SidebarOptions.NormalizeCornerRadius(s.CornerRadius);
        LayerCombo.SelectedIndex = SidebarOptions.NormalizeLayer(s.LayerMode);
        RaiseCheck.IsChecked = s.RaiseOnEdgeHover;
        ClassCombo.SelectedIndex = SidebarPolicy.NormalizeClassBehavior(s.ClassBehavior);
        DelaySlider.Value = SidebarPolicy.NormalizeAutoCloseDelay(s.AutoCloseDelayMs);
        ThemeCombo.SelectedIndex = SidebarOptions.NormalizeTheme(s.Theme) + 1;
        OpacitySlider.Value = SidebarOptions.NormalizeOpacity(s.Opacity);
        FontScaleSlider.Value = SidebarOptions.NormalizeFontScale(s.FontScale);
        ViewCombo.SelectedIndex = SidebarOptions.NormalizeView(s.BottomView);
        LayoutCombo.SelectedIndex = SidebarOptions.NormalizeLayout(s.LaunchLayout);
        BottomBarCheck.IsChecked = s.ShowBottomBar;
        AcrylicCheck.IsChecked = s.UseAcrylic;
        BlurSlider.Value = Math.Clamp(s.BlurAmount, 0, 100);
        BackgroundPathBox.Text = s.BackgroundImagePath;

        WidthText.Text = $"{WidthSlider.Value:0}";
        HeightText.Text = $"{HeightSlider.Value:0}";
        TopMarginText.Text = $"{TopMarginSlider.Value:0}";
        BottomMarginText.Text = $"{BottomMarginSlider.Value:0}";
        RadiusText.Text = $"{RadiusSlider.Value:0}";
        DelayText.Text = $"{DelaySlider.Value:0} ms";
        OpacityText.Text = $"{OpacitySlider.Value:0}%";
        FontScaleText.Text = $"{FontScaleSlider.Value:0.00}×";
        BlurText.Text = $"{BlurSlider.Value:0}%";
    }

    private void Apply()
    {
        if (_loading || S is not { } s || PocketPlugin.Current is not { } plugin)
        {
            return;
        }

        s.Width = SidebarOptions.NormalizeWidth(WidthSlider.Value);
        s.FillHeight = FillHeightCheck.IsChecked == true;
        s.Height = SidebarOptions.NormalizeHeight(HeightSlider.Value);
        s.TopMargin = SidebarOptions.NormalizeMargin(TopMarginSlider.Value);
        s.BottomMargin = SidebarOptions.NormalizeMargin(BottomMarginSlider.Value);
        s.CornerRadius = SidebarOptions.NormalizeCornerRadius(RadiusSlider.Value);
        s.LayerMode = SidebarOptions.NormalizeLayer(LayerCombo.SelectedIndex);
        s.RaiseOnEdgeHover = RaiseCheck.IsChecked == true;
        s.ClassBehavior = SidebarPolicy.NormalizeClassBehavior(ClassCombo.SelectedIndex);
        s.AutoCloseDelayMs = SidebarPolicy.NormalizeAutoCloseDelay((int)Math.Round(DelaySlider.Value));
        s.Theme = SidebarOptions.NormalizeTheme(ThemeCombo.SelectedIndex - 1);
        s.Opacity = SidebarOptions.NormalizeOpacity(OpacitySlider.Value);
        s.FontScale = SidebarOptions.NormalizeFontScale(FontScaleSlider.Value);
        s.BottomView = SidebarOptions.NormalizeView(ViewCombo.SelectedIndex);
        s.LaunchLayout = SidebarOptions.NormalizeLayout(LayoutCombo.SelectedIndex);
        s.ShowBottomBar = BottomBarCheck.IsChecked == true;
        s.UseAcrylic = AcrylicCheck.IsChecked == true;
        s.BlurAmount = Math.Clamp(BlurSlider.Value, 0, 100);
        s.BackgroundImagePath = BackgroundPathBox.Text?.Trim() ?? "";

        HeightSlider.IsEnabled = !s.FillHeight;

        plugin.SaveSettings();
        plugin.ApplySidebarSettings();
    }

    private void Enable_OnClick(object? sender, RoutedEventArgs e)
    {
        if (S is not { } s || PocketPlugin.Current is not { } plugin)
        {
            return;
        }

        // 窗口模式独占：先回到普通模式再开侧边栏
        if (plugin.Settings.PresentationModeKey == "multi")
        {
            plugin.Settings.PresentationModeKey = "normal";
        }

        s.Enabled = true;
        plugin.SaveSettings();
        plugin.ApplyPresentationMode();

        _loading = true;
        LoadValues();
        _loading = false;
    }

    private async void PickBackground_OnClick(object? sender, RoutedEventArgs e)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top?.StorageProvider is null)
        {
            return;
        }

        if (!PickBackgroundButton.IsEnabled)
        {
            return;
        }

        var label = PickBackgroundButton.Content;
        var minimum = PickBackgroundButton.MinWidth;
        try
        {
            PickBackgroundButton.MinWidth = Math.Max(minimum, PickBackgroundButton.Bounds.Width);
            PickBackgroundButton.Content = new FluentAvalonia.UI.Controls.ProgressRing
                { Width = 16, Height = 16, IsActive = true };
            PickBackgroundButton.IsEnabled = false;

            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择侧边栏背景图片",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("图片")
                    {
                        Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp" }
                    }
                }
            });

            if (files.Count == 0)
            {
                return;
            }

            var path = files[0].TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            BackgroundPathBox.Text = path;
            Apply();
        }
        finally
        {
            PickBackgroundButton.Content = label;
            PickBackgroundButton.MinWidth = minimum;
            PickBackgroundButton.IsEnabled = true;
        }
    }

    private void DemoBackground_OnClick(object? sender, RoutedEventArgs e)
    {
        if (PocketPlugin.Current is not { } plugin)
        {
            return;
        }

        try
        {
            var path = Services.Appearance.DemoBackground.Create(
                Path.Combine(plugin.PluginConfigFolder, "Backgrounds"));
            BackgroundPathBox.Text = path;
            Apply();
        }
        catch
        {
            // 示例图生成失败时保持现状
        }
    }

    private void ClearBackground_OnClick(object? sender, RoutedEventArgs e)
    {
        BackgroundPathBox.Text = "";
        Apply();
    }

    private void Reset_OnClick(object? sender, RoutedEventArgs e)
    {
        if (S is not { } s || PocketPlugin.Current is not { } plugin)
        {
            return;
        }

        SidebarOptions.ResetAll(s);
        plugin.SaveSettings();
        plugin.ApplySidebarSettings();

        _loading = true;
        LoadValues();
        _loading = false;
    }
}
