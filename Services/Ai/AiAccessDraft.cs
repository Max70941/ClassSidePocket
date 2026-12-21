using ClassSidePocket.Models;

namespace ClassSidePocket.Services.Ai;

// 两个设置入口先校验整组输入，再允许修改共享配置。切换布局也会保存共享配置。
internal readonly record struct AiAccessDraft(AiUnlockMode Mode, string Pin, string Password,
    bool ClearPassword, string Minutes, string Daily, string Monthly)
{
    public string? Validate(PocketSettings settings)
    {
        var hasPassword = AiGuard.HasAdminPassword(settings);
        if (hasPassword && !AdminUnlockSession.IsUnlocked) return "请先解锁 AI 设置";
        if (Password.Length > 0 && !AiGuard.IsValidPasswordFormat(Password))
            return "AI 管理密码必须是六位数字";
        if (Mode == AiUnlockMode.SameAsAdmin && Password.Length == 0 && (ClearPassword || !hasPassword))
            return "请先设置管理密码，或更换问答解锁方式";
        if (Mode == AiUnlockMode.CustomPin)
        {
            if (Pin.Length == 0 && !AiGuard.HasCustomPin(settings.Ai)) return "请先设置六位问答 PIN";
            if (Pin.Length > 0 && !AiGuard.IsValidPasswordFormat(Pin)) return "PIN 必须是六位数字";
        }
        if (Mode != AiUnlockMode.None && (!int.TryParse(Minutes, out var duration) || duration is < 0 or > 240))
            return "可用时间需填写 0 到 240 的整数";
        if (!int.TryParse(Daily, out var day) || day < 0 || !int.TryParse(Monthly, out var month) || month < 0)
            return "每日和每月限额需填写非负整数，0 表示不限";
        return null;
    }

    public void Apply(PocketSettings settings)
    {
        var ai = settings.Ai;
        ai.DailyTokenLimit = int.Parse(Daily);
        ai.MonthlyTokenLimit = int.Parse(Monthly);
        var changePin = Mode == AiUnlockMode.CustomPin && Pin.Length > 0;
        if (changePin) ai.QuestionPinHash = AiGuard.HashPassword(Pin);
        if (ClearPassword || Password.Length > 0)
        {
            settings.AdminPasswordHash = Password.Length > 0 ? AiGuard.HashPassword(Password) : "";
            AdminUnlockSession.Unlock();
        }
        var minutes = Mode == AiUnlockMode.None ? ai.UnlockMinutes : int.Parse(Minutes);
        if (Mode != ai.UnlockMode || minutes != ai.UnlockMinutes || changePin ||
            (Mode == AiUnlockMode.SameAsAdmin && Password.Length > 0))
            AiUnlockSession.Lock();
        ai.UnlockMode = Mode;
        ai.UnlockMinutes = minutes;
    }
}
