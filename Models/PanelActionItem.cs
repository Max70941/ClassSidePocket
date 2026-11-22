namespace ClassSidePocket.Models;

/// <summary>
/// 面板模式里的一个入口。Target 以 <c>builtin:</c> 开头表示内置命令，
/// 否则当作 URI 或可执行文件路径处理。
/// </summary>
public class PanelActionItem
{
    public string Title { get; set; } = "";

    public string Target { get; set; } = "";

    /// <summary>图标里显示的字符（一到两个）。</summary>
    public string Glyph { get; set; } = "";
}
