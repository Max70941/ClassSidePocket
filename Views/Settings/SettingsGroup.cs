namespace ClassSidePocket.Views.Settings;

/// <summary>
/// 设置页分组的公共信息。三个子页都挂在这个分组下，
/// 在 ClassIsland 的应用设置里会像「设置 → ClassSidePocket → 子项」这样展开。
/// </summary>
internal static class SettingsGroup
{
    public const string Id = "classisland.pocket.group";

    /// <summary>ClassSidePocket 分组名。</summary>
    public const string Name = "ClassSidePocket";

    /// <summary>分组图标（Fluent 图标字体的单字符写法）。</summary>
    public const string Icon = "\ue71d";
}
