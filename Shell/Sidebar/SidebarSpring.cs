namespace ClassSidePocket.Shell.Sidebar;

/// <summary>
/// 侧边栏用的弹簧曲线（解析解，与帧率无关）。
///
/// 为什么不用「固定时长 + 缓动」：固定时长在掉帧时会一次性跳一大段，看起来卡；
/// 弹簧按真实经过的时间算位置，掉帧只会少画几帧，轨迹不变，所以不卡。
///
/// 做法：欠阻尼二阶系统 x'' = -2ζω x' - ω² (x - target) 的闭式解。
/// 每帧从「起点 + 初速度 + 已经过时间」直接算出位置与速度，不需要逐帧积分，
/// 因此不会累积误差，也不会因为某一帧特别慢而把动画拖长或拉抖。
/// </summary>
public static class SidebarSpring
{
    /// <summary>固有频率（Hz）。越大越快。</summary>
    public const double Frequency = 3.2;

    /// <summary>阻尼比。&lt;1 会有一点点过冲，也就是「弹簧感」；越大越接近直接到位。</summary>
    public const double Damping = 0.72;

    /// <summary>位置误差小于它就算到位。</summary>
    public const double PositionEpsilon = 0.002;

    /// <summary>速度小于它才算真的停稳（避免在过冲顶点误判结束）。</summary>
    public const double VelocityEpsilon = 0.02;

    private static double Omega => 2 * Math.PI * Frequency;

    /// <summary>
    /// 从 (from, velocity) 出发、目标为 to，经过 <paramref name="seconds"/> 秒后的位置与速度。
    /// </summary>
    public static (double Position, double Velocity) Evaluate(double from, double to, double velocity, double seconds)
    {
        if (seconds <= 0 || double.IsNaN(seconds))
        {
            return (from, velocity);
        }

        var w = Omega;
        var zeta = Math.Clamp(Damping, 0.01, 0.999);
        var wd = w * Math.Sqrt(1 - zeta * zeta);

        var x0 = from - to;
        var b = (velocity + zeta * w * x0) / wd;
        var decay = Math.Exp(-zeta * w * seconds);
        var sin = Math.Sin(wd * seconds);
        var cos = Math.Cos(wd * seconds);

        var offset = decay * (x0 * cos + b * sin);
        var speed = decay * (-zeta * w * (x0 * cos + b * sin) + (-x0 * wd * sin + b * wd * cos));

        return (to + offset, speed);
    }

    /// <summary>是否已经停稳：位置贴近目标且速度很小。</summary>
    public static bool IsSettled(double position, double velocity, double target) =>
        Math.Abs(position - target) < PositionEpsilon && Math.Abs(velocity) < VelocityEpsilon;

    /// <summary>把弹簧进度换算成 0~1 的显示进度（过冲会被夹住，避免窗口被拉得比目标更宽）。</summary>
    public static double ToProgress(double value) => Math.Clamp(value, 0, 1);
}
