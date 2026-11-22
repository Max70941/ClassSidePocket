namespace ClassSidePocket.Models;

/// <summary>
/// 快捷方式的类型。
/// </summary>
public enum ShortcutKind
{
    /// <summary>用系统默认程序打开的文件。</summary>
    File,

    /// <summary>在资源管理器里打开的文件夹。</summary>
    Folder,

    /// <summary>可执行程序（可带启动参数）。</summary>
    App,

    /// <summary>网址。</summary>
    Url
}

/// <summary>
/// 一个快捷方式：文件、文件夹、程序或网址。
/// </summary>
public class ShortcutItem
{
    public string Name { get; set; } = "";

    /// <summary>文件路径、程序路径或网址。</summary>
    public string Path { get; set; } = "";

    public ShortcutKind Kind { get; set; } = ShortcutKind.File;

    /// <summary>启动程序时传给它的参数。</summary>
    public string Arguments { get; set; } = "";

    /// <summary>程序的工作目录，留空则用程序所在目录。</summary>
    public string WorkingDirectory { get; set; } = "";

    /// <summary>自定义图标文件（.ico / .png）。留空时自动读取目标程序或文件类型的系统图标。</summary>
    public string IconPath { get; set; } = "";
}
