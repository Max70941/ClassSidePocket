using System.Collections.Generic;
using ClassSidePocket.Models;
using ClassSidePocket.Oobe;

namespace ClassSidePocket.Migrations;

/// <summary>
/// 设置迁移的唯一入口，顺序执行、逐级升级，不允许跳号。
/// <para>
/// 0.10-dev 的 v6 是「ClassSidePocket 重构」版本，包含三类显式迁移：
/// ① 语义迁移：新增 <see cref="PocketSettings.PresentationModeKey"/>（默认 normal）；
/// ② 路径迁移：设置页 URI 由 classisland.sidebar 换成 classisland.pocket（面板入口列表里存的旧值）；
/// ③ 兼容保留：FollowMainWindow / IsTopmost / Ai.PasswordHash 等旧字段仅为读取旧 JSON 保留，不再使用。
/// v7 是「通知事项循环提醒」版本：NoticeItem 新增结束方式/结束值/明天仍然提醒，
/// 旧值只做防御性校验（非法归「跟随默认」），运行期状态清零。
/// </para>
/// </summary>
public static class SettingsMigrator
{
    /// <summary>设置页 URI 的旧 → 新映射（v6 路径迁移用）。</summary>
    private const string LegacySettingsUriSegment = "classisland.sidebar";
    private const string SettingsUriSegment = "classisland.pocket";

    /// <summary>
    /// 把旧版本配置迁移到当前结构。幂等：重复执行结果一致。
    /// </summary>
    public static void Migrate(PocketSettings settings)
    {
        // UseClassicSettings 是可选的界面偏好，缺失时由模型默认值处理，不改动已有设置。
        if (settings.ConfigVersion < 1)
        {
            // 1.7 版本只有四种模式，新版在最前面插入了「时间」模式，
            // 所以旧配置里的模式编号要整体后移一位。
            settings.Mode = settings.Mode < 0 ? 0 : System.Math.Clamp(settings.Mode + 1, 0, 4);
            settings.ConfigVersion = 1;
        }

        if (settings.ConfigVersion < 2)
        {
            // 0.9.1 起「AI 设置密码」升级为全局管理密码
            if (string.IsNullOrWhiteSpace(settings.AdminPasswordHash)
                && !string.IsNullOrWhiteSpace(settings.Ai.PasswordHash))
            {
                settings.AdminPasswordHash = settings.Ai.PasswordHash;
            }

            settings.Ai.PasswordHash = "";
            settings.Ai.UnlockMinutes = System.Math.Clamp(settings.Ai.UnlockMinutes, 0, 240);
            settings.ConfigVersion = 2;
        }

        if (settings.ConfigVersion < 3)
        {
            // 0.9.3 起用「窗口层级」取代单纯的置顶开关
            if (!settings.IsTopmost && settings.Layer == (int)WindowLayer.Topmost)
            {
                settings.Layer = (int)WindowLayer.Normal;
            }

            settings.CollapsedSize = System.Math.Clamp(settings.CollapsedSize, 36, 160);
            settings.ConfigVersion = 3;
        }

        if (settings.ConfigVersion < 4)
        {
            // 0.9.5 起位置由「自由 / 磁吸右侧」两种模式管理
            settings.PositionMode = System.Math.Clamp(settings.PositionMode, 0, 1);
            settings.SnapOffsetX = System.Math.Clamp(settings.SnapOffsetX, 0, 400);
            if (settings.SnapTop is < -1)
            {
                settings.SnapTop = -1;
            }
            settings.ConfigVersion = 4;
        }

        if (settings.ConfigVersion < 5)
        {
            // 0.9.6 起「跟随主界面」开关升级为三档显示策略（常显 / 跟随主界面 / 上课时隐藏）
            settings.DisplayMode = settings.FollowMainWindow ? 1 : 0;
            settings.ConfigVersion = 5;
        }

        if (settings.ConfigVersion < 6)
        {
            // 0.10-dev（ClassSidePocket 重构）：
            // ① 新增呈现模式 key；非法值（含未迁移的空值）一律归到普通选择模式
            if (settings.PresentationModeKey is not ("normal" or "swipe" or "multi" or "sidebar"))
            {
                settings.PresentationModeKey = "normal";
            }

            // ② 面板入口列表里存的设置页 URI 是旧 id 的路径，显式替换成新 id 的
            foreach (var action in settings.PanelActions)
            {
                if (!string.IsNullOrEmpty(action.Target))
                {
                    action.Target = action.Target.Replace(LegacySettingsUriSegment, SettingsUriSegment);
                }
            }

            settings.ConfigVersion = 6;
        }

        if (settings.ConfigVersion < 7)
        {
            // 0.10-dev（通知事项循环提醒）：NoticeItem 新增 EndMode/EndValue/RepeatDaily 等字段，
            // 旧数据反序列化即得安全默认值（EndMode=0 跟随默认、不循环），这里只做防御性收敛：
            // ① 设置页默认节数限幅（0 = 不启用）
            settings.Notice.DefaultStopAfterPeriod = System.Math.Clamp(settings.Notice.DefaultStopAfterPeriod, 0, 20);

            // ② 每条通知的结束方式与结束值校验，非法一律归「跟随默认」
            foreach (var notice in settings.Notices)
            {
                if (notice.EndMode is < 0 or > 3)
                {
                    notice.EndMode = 0;
                }

                if (notice.EndMode is (int)NoticeEndMode.UntilPeriod or (int)NoticeEndMode.AfterPeriods)
                {
                    // 节数字段存的是字符串，非法或超限归「跟随默认」
                    if (!int.TryParse(notice.EndValue, out var periods) || periods is < 0 or > 20)
                    {
                        notice.EndMode = 0;
                        notice.EndValue = "";
                    }
                }
                else if (notice.EndMode == (int)NoticeEndMode.UntilTime)
                {
                    // 时刻字段必须能解析成 HH:mm，否则归「跟随默认」
                    if (!TimeSpan.TryParse(notice.EndValue, out _))
                    {
                        notice.EndMode = 0;
                        notice.EndValue = "";
                    }
                }

                // ReminderDate / TodayRemindedCount 是运行期状态：换版本后清零重来最稳
                notice.ReminderDate = "";
                notice.TodayRemindedCount = 0;
            }

            settings.ConfigVersion = 7;
        }

        if (settings.ConfigVersion < 8)
        {
            // 0.10-dev 课表卡：
            // ① TomorrowMode 枚举档位，非法值（脏数据）归位安全默认
            if (settings.Timetable.TomorrowMode is < 0 or > 2)
            {
                settings.Timetable.TomorrowMode = 1;
            }

            if (settings.Timetable.NameStyle is < 0 or > 1)
            {
                settings.Timetable.NameStyle = 0;
            }

            // ② CurrentCardKey 校验：只认已知卡 id，非法值清空（回退旧 Mode 编号）
            // 0.10.4-dev 起不再有 timetable-compact，白名单同步更新
            string[] knownCardIds = { "time", "shortcuts", "panel", "ai", "notices", "timetable" };
            if (System.Array.IndexOf(knownCardIds, settings.CurrentCardKey) < 0)
            {
                settings.CurrentCardKey = "";
            }

            // ③ 课表窗口尺寸限幅
            settings.Timetable.TimetableWidth = System.Math.Clamp(settings.Timetable.TimetableWidth, 240, 1200);
            settings.Timetable.TimetableHeight = System.Math.Clamp(settings.Timetable.TimetableHeight, 320, 1600);

            settings.ConfigVersion = 8;
        }

        if (settings.ConfigVersion < 9)
        {
            // 0.10.4-dev：
            // ① 删除「课表（简洁）」卡：旧配置停在简洁卡（Mode=6 / CurrentCardKey）的回退到完整课表
            if (settings.CurrentCardKey == "timetable-compact")
            {
                settings.CurrentCardKey = "timetable";
            }

            if (settings.Mode == 6)
            {
                settings.Mode = 5;
            }

            // ② 课间休息行默认改为不显示（电教反馈：课表太长、课间行信息密度低）。
            //    旧配置统一关闭，需要的话在设置里重新打开。
            settings.Timetable.ShowBreakRows = false;

            settings.ConfigVersion = 9;
        }

        if (settings.ConfigVersion < 10)
        {
            // 0.10.5-dev（OOBE）：档位 key 防御收敛（非法值 = 未选档）。
            // OobeCompleted 不在这里置 true——「升级老用户」与「全新安装」的区分依据是
            // 设置文件是否存在，迁移器只见数据不见文件，由 PocketPlugin 加载时判定。
            if (!OobeProfiles.TryParse(settings.ProfileKey, out _))
            {
                settings.ProfileKey = "";
            }

            settings.ConfigVersion = 10;
        }

        if (settings.ConfigVersion < 11)
        {
            // 0.12.0.2（BUGS-2026-12-12 #3）：收起图标大小引入 -1 = 跟随屏幕分辨率。
            // 老存档里的 62 是旧默认值（非用户手动值），迁移成 -1 让 4K 一体机也自动适配；
            // 其它数值视为用户意图，保留不动。
            if (System.Math.Abs(settings.CollapsedSize - 62) < 0.01)
            {
                settings.CollapsedSize = -1;
            }

            settings.ConfigVersion = 11;
        }

        if (settings.ConfigVersion < 12)
        {
            // 0.12.0.8：位置存档改用独立标记 HasSavedPosition，负坐标（左 / 上方副屏）合法。
            // 旧档按原口径判定：只有 Left 与 Top 都 >= 0 才算存过位置。
            settings.HasSavedPosition = settings.Left >= 0 && settings.Top >= 0;
            settings.ConfigVersion = 12;
        }
    }

    /// <summary>
    /// 面板入口列表是否含旧 id 的 URI（诊断 / 导入日志用）。
    /// </summary>
    public static bool HasLegacyPanelUris(PocketSettings settings)
    {
        foreach (var action in settings.PanelActions)
        {
            if (action.Target is not null && action.Target.Contains(LegacySettingsUriSegment))
            {
                return true;
            }
        }

        return false;
    }
}
