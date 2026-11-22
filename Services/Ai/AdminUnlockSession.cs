using System;

namespace ClassSidePocket.Services.Ai;

/// <summary>
/// AI 管理密码的解锁状态，侧边栏窗口和插件设置页共用。
/// 它只影响 AI 问答设置区域，解锁后其它功能的行为完全不变。
/// 一次解锁在本次运行内一直有效，重启 ClassIsland 后失效。
/// </summary>
public static class AdminUnlockSession
{
    /// <summary>
    /// 当前是否已解锁管理密码。
    /// </summary>
    public static bool IsUnlocked { get; private set; }

    /// <summary>标记为已解锁。</summary>
    public static void Unlock() => IsUnlocked = true;

    /// <summary>重新上锁。</summary>
    public static void Lock() => IsUnlocked = false;
}
