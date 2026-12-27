namespace ClassSidePocket.Shell.Position;

/// <summary>本次保存要把当前几何写进哪一组尺寸字段。</summary>
public enum BoundsTarget
{
    /// <summary>不写尺寸（收起态启动还原等场合）。</summary>
    Skip,

    /// <summary>写 Width / Height（正常尺寸）。</summary>
    Normal,

    /// <summary>写 CompactWidth / CompactHeight（最简尺寸，红线 §2⑥：别覆盖正常尺寸）。</summary>
    Compact,

    /// <summary>
    /// 写 Timetable.TimetableWidth / TimetableHeight（完整课表专用尺寸）。
    /// 0.12.0.2（BUGS-2026-12-12 #1）：课表态下保存链路以前走 Normal，把课表尺寸写进主尺寸，
    /// 切回普通卡就缩不回去；课表尺寸从此记进课表自己的设置组。
    /// </summary>
    Timetable
}
