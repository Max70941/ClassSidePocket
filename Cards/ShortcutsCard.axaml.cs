using System;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using ClassSidePocket.Models;
using ClassSidePocket.Services.Shortcuts;

namespace ClassSidePocket.Cards;

/// <summary>
/// 快捷方式卡片。支持文件、文件夹、可执行程序和网址，点一下用系统默认方式打开。
/// </summary>
public partial class ShortcutsCard : UserControl, ICard
{
    private static readonly Color[] ShortcutColors =
    {
        Color.Parse("#FF4A90D9"), Color.Parse("#FF37A26B"), Color.Parse("#FFD9822B"),
        Color.Parse("#FF8E6BD1"), Color.Parse("#FFCC4B4B"), Color.Parse("#FF2F9E9E"),
        Color.Parse("#FFB8860B"), Color.Parse("#FF5B7BC4")
    };

    private readonly CardContext _ctx;
    private bool _editShortcuts;

    public ShortcutsCard(CardContext ctx)
    {
        _ctx = ctx;
        InitializeComponent();
        ShortcutPanel.SizeChanged += (_, _) => UpdateColumns();
    }

    private void UpdateColumns()
    {
        // 给五个汉字和按钮内边距留出空间，字号放大时自动减少列数。
        var width = Math.Max(72, Math.Ceiling(_ctx.GetFontSize("SidebarFontSmall") * 5) + 14);
        ShortcutPanel.Columns = Math.Max(1, (int)(ShortcutPanel.Bounds.Width / width));
    }

    public string Id => "shortcuts";
    public int LegacyIndex => 1;
    public string Title => "快捷方式";
    public string Subtitle => "";
    bool ICard.IsEnabled => _ctx.Plugin.Settings.Features.Shortcuts;
    bool ICard.PreferCompact => false;
    Control ICard.Content => this;

    public void OnActivated() => BuildShortcuts();

    public void OnDeactivated()
    {
    }

    public void OnTick()
    {
    }

    public void OnAnimationTick(double speed)
    {
    }

    public void ReloadSettings() => BuildShortcuts();

    public void OnShutdown()
    {
    }

    private void BuildShortcuts()
    {
        // 先把旧按钮上的弹出菜单关干净再移除，避免移除带打开菜单的控件时
        // 触发 Avalonia 逻辑树的异常（触摸屏上特别容易踩中）
        foreach (var old in ShortcutPanel.Children.OfType<Button>())
        {
            if (old.ContextMenu is { } menu)
            {
                menu.Close();
                menu.Items.Clear();
                old.ContextMenu = null;
            }
        }

        ShortcutPanel.Children.Clear();
        UpdateColumns();

        var shortcuts = _ctx.Plugin.Settings.Shortcuts;
        FilesCountText.Text = shortcuts.Count == 0 ? "文件与应用" : $"共 {shortcuts.Count} 项";
        FilesEmptyHint.IsVisible = shortcuts.Count == 0;
        EditShortcutsButton.IsVisible = shortcuts.Count > 0;
        EditShortcutsButton.Content = _editShortcuts ? "完成" : "编辑";

        foreach (var item in shortcuts)
        {
            ShortcutPanel.Children.Add(CreateShortcutButton(item));
        }
    }

    /// <summary>图标缓存目录（插件配置目录下的 Icons/）。</summary>
    private string IconFolder => Path.Combine(_ctx.Plugin.PluginConfigFolder, "Icons");

    private Control CreateShortcutButton(ShortcutItem item)
    {
        var initial = string.IsNullOrWhiteSpace(item.Name) ? "?" : item.Name[..1].ToUpperInvariant();
        var bitmap = ShortcutIconLoader.TryLoad(item, IconFolder);

        var icon = new Border
        {
            Width = 38,
            Height = 38,
            CornerRadius = new Avalonia.CornerRadius(10),
            // 有真实图标时不铺色块，直接显示图标本身
            Background = bitmap is null ? new SolidColorBrush(ColorFromName(item.Name)) : Brushes.Transparent,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            Child = bitmap is null
                ? new TextBlock
                {
                    Text = initial,
                    FontSize = 18,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                }
                : new Image
                {
                    Source = bitmap,
                    Width = 36,
                    Height = 36,
                    Stretch = Stretch.Uniform
                }
        };

        var label = new TextBlock
        {
            Text = item.Name,
            FontSize = _ctx.GetFontSize("SidebarFontSmall"),
            MaxLines = 2,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            Margin = new Avalonia.Thickness(0, 8, 0, 0)
        };

        var content = new StackPanel { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center };
        content.Children.Add(icon);
        content.Children.Add(label);

        // 一次性决定按钮内容：编辑模式套一层带删除角标的 Grid。
        // 千万不要先 button.Content = content 再换 Content（或反过来），
        // 同一个控件被换两次逻辑父，挂到窗口上时 Avalonia 会抛
        // “AttachedToLogicalTreeCore … has no logical parent”然后整个插件被禁用。
        Control buttonContent;
        if (_editShortcuts)
        {
            var grid = new Grid();
            grid.Children.Add(content);

            var remove = new Button
            {
                Content = "×",
                Width = 18,
                Height = 18,
                MinHeight = 0,
                Padding = new Avalonia.Thickness(0),
                FontSize = 11,
                CornerRadius = new Avalonia.CornerRadius(9),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
                Margin = new Avalonia.Thickness(0, -4, -4, 0),
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.Parse("#FFCC4B4B")),
                Foreground = Brushes.White,
                BorderThickness = new Avalonia.Thickness(0)
            };
            remove.Click += (_, e) =>
            {
                e.Handled = true;
                RemoveShortcut(item);
            };
            grid.Children.Add(remove);

            buttonContent = grid;
        }
        else
        {
            buttonContent = content;
        }

        var button = new Button { Content = buttonContent, Tag = item };
        button.Classes.Add("shortcut");
        ToolTip.SetTip(button, ShortcutLauncher.Describe(item));

        // 右键：重命名 / 修改 / 删除，不用先进入编辑模式
        var menu = new ContextMenu();
        menu.Items.Add(_ctx.Sheets.MenuItem("重命名…", () => OpenShortcutRename(item)));
        menu.Items.Add(_ctx.Sheets.MenuItem("修改…", () => OpenShortcutEditor(item)));
        menu.Items.Add(new Separator());
        menu.Items.Add(_ctx.Sheets.MenuItem("删除", () => RemoveShortcut(item)));
        button.ContextMenu = menu;

        button.Click += (_, _) =>
        {
            if (_editShortcuts)
            {
                OpenShortcutEditor(item);
            }
            else
            {
                OpenShortcut(item);
            }
        };

        return button;
    }

    private void AddShortcut_OnClick(object? sender, RoutedEventArgs e)
    {
        var body = new StackPanel { Spacing = 4 };
        body.Children.Add(_ctx.Sheets.Hint("快捷方式可以是文件、文件夹、程序，也可以是一个网址。"));

        body.Children.Add(_ctx.Sheets.Buttons(
            ("选择文件…", async () => await PickShortcutAsync(ShortcutKind.File)),
            ("选择文件夹…", async () => await PickShortcutAsync(ShortcutKind.Folder)),
            ("选择程序…", async () => await PickShortcutAsync(ShortcutKind.App)),
            ("添加网址…", OpenUrlShortcutForm)));

        _ctx.Sheets.Open("添加快捷方式", body);
    }

    private async System.Threading.Tasks.Task PickShortcutAsync(ShortcutKind kind)
    {
        try
        {
            if (kind == ShortcutKind.Folder)
            {
                var folders = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFolderPickerAsync(
                    new FolderPickerOpenOptions { Title = "选择文件夹", AllowMultiple = true });

                foreach (var folder in folders)
                {
                    var path = folder.TryGetLocalPath();
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        AddShortcut(path, Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar)), kind);
                    }
                }
            }
            else
            {
                var options = new FilePickerOpenOptions
                {
                    Title = kind == ShortcutKind.App ? "选择要启动的程序" : "选择文件",
                    AllowMultiple = true
                };

                if (kind == ShortcutKind.App)
                {
                    options.FileTypeFilter = new[]
                    {
                        new FilePickerFileType("程序")
                        {
                            Patterns = new[] { "*.exe", "*.bat", "*.cmd", "*.lnk" }
                        },
                        FilePickerFileTypes.All
                    };
                }

                var files = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(options);
                foreach (var file in files)
                {
                    var path = file.TryGetLocalPath();
                    if (string.IsNullOrWhiteSpace(path))
                    {
                        continue;
                    }

                    var name = Path.GetFileNameWithoutExtension(path);
                    AddShortcut(path, name, kind);
                }
            }

            _ctx.Sheets.Close();
            _ctx.Plugin.SaveSettings();
            BuildShortcuts();
            _ctx.SetStatus("已添加快捷方式");
        }
        catch (Exception ex)
        {
            _ctx.SetStatus($"添加失败：{ex.Message}");
        }
    }

    private void OpenUrlShortcutForm()
    {
        var (nameField, getName) = _ctx.Sheets.TextField("名称", "", "例如：班级相册");
        var (urlField, getUrl) = _ctx.Sheets.TextField("网址", "https://", "https://example.com");

        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(nameField);
        body.Children.Add(urlField);

        _ctx.Sheets.Open("添加网址", body, () =>
        {
            var url = getUrl();
            if (string.IsNullOrWhiteSpace(url))
            {
                _ctx.SetStatus("网址不能为空");
                return;
            }

            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                url = "https://" + url;
            }

            var name = getName();
            if (string.IsNullOrWhiteSpace(name))
            {
                name = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : url;
            }

            AddShortcut(url, name, ShortcutKind.Url);
            _ctx.Plugin.SaveSettings();
            BuildShortcuts();
            _ctx.Sheets.Close();
            _ctx.SetStatus("已添加快捷方式");
        }, "添加");
    }

    private void AddShortcut(string path, string name, ShortcutKind kind)
    {
        if (_ctx.Plugin.Settings.Shortcuts.Any(s =>
                string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        _ctx.Plugin.Settings.Shortcuts.Add(new ShortcutItem
        {
            Path = path,
            Name = name,
            Kind = kind
        });
    }

    /// <summary>
    /// 只改名字的轻量对话框（右键菜单里的「重命名」）。
    /// </summary>
    private void OpenShortcutRename(ShortcutItem item)
    {
        var (nameField, getName) = _ctx.Sheets.TextField("名称", item.Name, "显示在图标下面的文字");

        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(_ctx.Sheets.Hint("只想改显示名称的话用这里；目标路径不会动。"));
        body.Children.Add(nameField);

        _ctx.Sheets.Open("重命名快捷方式", body, () =>
        {
            var name = getName();
            if (string.IsNullOrWhiteSpace(name))
            {
                _ctx.SetStatus("名称不能为空");
                return;
            }

            item.Name = name;
            _ctx.Plugin.SaveSettings();
            BuildShortcuts();
            _ctx.Sheets.Close();
            _ctx.SetStatus("已重命名");
        }, "保存");
    }

    private void OpenShortcutEditor(ShortcutItem item)
    {
        var (nameField, getName) = _ctx.Sheets.TextField("名称", item.Name);
        var (targetField, getTarget) = _ctx.Sheets.TextField("目标", item.Path, "文件路径或网址");
        var (argsField, getArgs) = _ctx.Sheets.TextField("启动参数（仅程序需要）", item.Arguments, "可以留空");
        var (workField, getWork) = _ctx.Sheets.TextField("工作目录（可留空）", item.WorkingDirectory, "默认用程序所在目录");
        var iconBox = new TextBox
        {
            Text = item.IconPath,
            FontSize = 12,
            MinHeight = 30,
            Watermark = "留空自动使用目标文件或程序的系统图标"
        };

        var iconPanel = new StackPanel { Spacing = 4 };
        iconPanel.Children.Add(_ctx.Sheets.Label("图标文件（.ico / .png，可留空）"));
        iconPanel.Children.Add(iconBox);
        iconPanel.Children.Add(_ctx.Sheets.Buttons(
            ("选择图标文件…", new Action(() => { _ = PickShortcutIconAsync(iconBox); })),
            ("恢复系统图标", new Action(() => { iconBox.Text = ""; }))));

        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(_ctx.Sheets.Hint(DescribeKind(item.Kind)));
        body.Children.Add(nameField);
        body.Children.Add(targetField);
        body.Children.Add(argsField);
        body.Children.Add(workField);
        body.Children.Add(iconPanel);

        _ctx.Sheets.Open("修改快捷方式", body, () =>
        {
            var target = getTarget();
            if (string.IsNullOrWhiteSpace(target))
            {
                _ctx.SetStatus("目标不能为空");
                return;
            }

            item.Name = string.IsNullOrWhiteSpace(getName()) ? target : getName();
            item.Path = target;
            item.Arguments = getArgs();
            item.WorkingDirectory = getWork();
            item.IconPath = iconBox.Text?.Trim() ?? "";

            _ctx.Plugin.SaveSettings();
            BuildShortcuts();
            _ctx.Sheets.Close();
        }, "保存", "删除", () =>
        {
            RemoveShortcut(item);
            _ctx.Sheets.Close();
        });
    }

    private static string DescribeKind(ShortcutKind kind) => kind switch
    {
        ShortcutKind.App => "这是一个程序，可以带启动参数和工作目录。",
        ShortcutKind.Folder => "这是一个文件夹，会用资源管理器打开。",
        ShortcutKind.Url => "这是一个网址，会用默认浏览器打开。",
        _ => "这是一个文件，会用系统默认程序打开。"
    };

    private async System.Threading.Tasks.Task PickShortcutIconAsync(TextBox target)
    {
        try
        {
            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider is null)
            {
                return;
            }

            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择图标",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("图标 / 图片")
                    {
                        Patterns = new[] { "*.ico", "*.png", "*.jpg", "*.jpeg", "*.bmp" }
                    }
                }
            });

            var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
            if (!string.IsNullOrWhiteSpace(path))
            {
                target.Text = path;
            }
        }
        catch (Exception ex)
        {
            _ctx.SetStatus($"选择图标失败：{ex.Message}");
        }
    }

    private void EditShortcuts_OnClick(object? sender, RoutedEventArgs e)
    {
        _editShortcuts = !_editShortcuts;
        BuildShortcuts();
        _ctx.SetStatus(_editShortcuts ? "点条目修改，点右上角 × 删除" : "");
    }

    private void RemoveShortcut(ShortcutItem item)
    {
        _ctx.Plugin.Settings.Shortcuts.Remove(item);
        _ctx.Plugin.SaveSettings();
        BuildShortcuts();

        if (_ctx.Plugin.Settings.Shortcuts.Count == 0)
        {
            _editShortcuts = false;
            BuildShortcuts();
        }
    }

    private void OpenShortcut(ShortcutItem item)
    {
        try
        {
            ShortcutLauncher.Launch(item);
        }
        catch (FileNotFoundException)
        {
            _ctx.SetStatus("目标已不存在");
        }
        catch (Exception ex)
        {
            _ctx.SetStatus($"打开失败：{ex.Message}");
        }
    }

    private static Color ColorFromName(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return ShortcutColors[0];
        }

        var hash = 0;
        foreach (var c in name)
        {
            hash = hash * 31 + c;
        }

        return ShortcutColors[(hash & 0x7FFFFFFF) % ShortcutColors.Length];
    }
}
