namespace ClassSidePocket.Shell.Position;

/// <summary>本次保存要把当前几何写进哪一组尺寸字段。</summary>
public enum BoundsTarget
{
    /// <summary>不写尺寸（收起态启动还原等场合）。</summary>
    Skip,

    /// <summary>写 Width / Height（正常尺寸）。</summary>
    Normal,

    /// <summary>写 CompactWidth / CompactHeight（最简尺寸，红线 §2⑥：别覆盖正常尺寸）。</summary>
    Compact
}
