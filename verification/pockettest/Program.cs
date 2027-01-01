// ClassSidePocket 0.10.3-dev 无头逻辑测试（纯逻辑层，不依赖 UI 渲染）
// 覆盖：SwipeMotion、CollapsedDragGesture（含 DPI 口径修复）、PocketGeometry、OobeProfiles
using Avalonia;
using ClassSidePocket.Models;
using ClassSidePocket.Cards.Timetable;
using ClassSidePocket.Oobe;
using ClassSidePocket.Migrations;
using ClassSidePocket.PresentationModes;
using ClassSidePocket.Services.Ai;
using ClassSidePocket.Services.Duty;
using ClassSidePocket.Shell.Bridge;
using ClassSidePocket.Shell.Drag;
using ClassSidePocket.Shell.Geometry;
using ClassSidePocket.Shell.Position;
using ClassSidePocket.Shell.Sidebar;

var passed = 0;
var failed = 0;
var group = "";

void G(string name) { group = name; Console.WriteLine($"—— {name} ——"); }

void T(string name, bool ok, string detail = "")
{
    if (ok) { passed++; Console.WriteLine($"  ✓ {name}"); }
    else { failed++; Console.WriteLine($"  ✗ {name}  {detail}"); }
}

// ============ SwipeMotion（0.10.3 新增，纯数学）============
G("SwipeMotion");
T("Ease(0)=0, Ease(1)=1", SwipeMotion.Ease(0) == 0 && Math.Abs(SwipeMotion.Ease(1) - 1) < 1e-9);

var monotonic = true;
var prev = -1.0;
for (var i = 0; i <= 20; i++)
{
    var v = SwipeMotion.Ease(i / 20.0);
    if (v < prev) { monotonic = false; }
    prev = v;
}
T("Ease 单调递增", monotonic);
T("Ease(0.5) 快启动 (>0.5)", SwipeMotion.Ease(0.5) > 0.5, $"{SwipeMotion.Ease(0.5):0.000}");
T("Ease 越界钳制", Math.Abs(SwipeMotion.Ease(-5) - 0) < 1e-9 && Math.Abs(SwipeMotion.Ease(5) - 1) < 1e-9);

T("左滑=下一张(+1)", SwipeMotion.JudgeSwipe(-60, 0) == 1);
T("右滑=上一张(-1)", SwipeMotion.JudgeSwipe(60, 0) == -1);
T("位移不足不翻页", SwipeMotion.JudgeSwipe(-30, 0) == 0);
T("纵向占优让路(课表滚动)", SwipeMotion.JudgeSwipe(-60, 80) == 0);
T("横向占优触发", SwipeMotion.JudgeSwipe(-80, 30) == 1);
T("滚轮向下=下一张", SwipeMotion.JudgeWheel(-1) == 1);
T("滚轮向上=上一张", SwipeMotion.JudgeWheel(1) == -1);
T("滚轮零位移忽略", SwipeMotion.JudgeWheel(0) == 0);
T("下一张从右侧滑入", SwipeMotion.StartOffset(1, 300) == 300);
T("上一张从左侧滑入", SwipeMotion.StartOffset(-1, 300) == -300);

// ============ CollapsedDragGesture（收起/展开共用手势）============
G("CollapsedDragGesture");

var g = new CollapsedDragGesture();
T("非左键不启动", !g.Begin(new PixelPoint(100, 100), new PixelPoint(90, 90), isLeftButton: false));

g = new CollapsedDragGesture();
T("左键启动", g.Begin(new PixelPoint(100, 100), new PixelPoint(90, 90), isLeftButton: true));
T("未过 4px 阈值不动", g.Move(new PixelPoint(102, 101), 1.0, false, new PixelRect(0, 0, 1920, 1040), 320, 240) is null);

// 核心公式：target = 指针屏幕位 − 按下偏移（按下偏移 = 100-90, 100-90 = 10,10）
var moved = g.Move(new PixelPoint(160, 140), 1.0, false, new PixelRect(0, 0, 1920, 1040), 320, 240);
T("公式: 指针−按下偏移", moved == new PixelPoint(150, 130), $"{moved}");
T("HasMoved", g.HasMoved);
T("End → Dragged", g.End() == CollapsedDragResult.Dragged);

// 展开态复用：同一状态机，新 Begin 重置
g = new CollapsedDragGesture();
g.Begin(new PixelPoint(500, 60), new PixelPoint(420, 20), true); // 标题栏左侧按下
var expanded = g.Move(new PixelPoint(380, 120), 1.25, false, new PixelRect(0, 0, 2400, 1300), 420, 300);
T("展开态复用公式(scale=1.25)", expanded == new PixelPoint(300, 80), $"{expanded}");

g = new CollapsedDragGesture();
g.Begin(new PixelPoint(100, 100), new PixelPoint(90, 90), true);
T("锁定位置不移动", g.Move(new PixelPoint(200, 200), 1.0, true, new PixelRect(0, 0, 1920, 1040), 320, 240) is null);

g = new CollapsedDragGesture();
g.Begin(new PixelPoint(100, 100), new PixelPoint(90, 90), true);
g.End();
System.Threading.Thread.Sleep(5);
g.Begin(new PixelPoint(100, 100), new PixelPoint(90, 90), true);
T("450ms 内两击=双击", g.End() == CollapsedDragResult.DoubleClicked);

g = new CollapsedDragGesture();
g.Begin(new PixelPoint(100, 100), new PixelPoint(90, 90), true);
g.Cancel();
T("Cancel 后不再拖", !g.IsDragging && g.Move(new PixelPoint(200, 200), 1.0, false, new PixelRect(0, 0, 1920, 1040), 320, 240) is null);

// ============ PocketGeometry（含 scale=1.5 DPI 口径）============
G("PocketGeometry");
T("ToPixels 四舍五入", PocketGeometry.ToPixels(320, 1.25) == 400);
T("KeepRightEdge 右缘不动", PocketGeometry.KeepRightEdge(new PixelPoint(1000, 200), 320, 240, 1.0) == new PixelPoint(1080, 200));

var area = new PixelRect(0, 0, 1920, 1040);
var clamped = PocketGeometry.ClampToScreen(new PixelPoint(1900, 500), 320, 240, 1.0, area);
T("钳制: 窗口至少 40px 留在屏内", clamped.X == area.Right - 40, $"{clamped}");

var halfOut = PocketGeometry.ClampToScreen(new PixelPoint(-300, 500), 320, 240, 1.0, area);
T("半露口径: 左缘最多出屏 40px", halfOut.X == -320 + 40, $"{halfOut}");

var full = PocketGeometry.ClampToScreen(new PixelPoint(-300, 500), 320, 240, 1.0, area, allowPartialEdge: false);
T("整窗口径: 完全拉回", full.X == 0, $"{full}");

// 0.10.6-dev 回归：整窗口径右缘必须减去整窗宽（此前写死 -40，320 宽的窗只露 40px）
var fullRight = PocketGeometry.ClampToScreen(new PixelPoint(1900, 500), 320, 240, 1.0, area, allowPartialEdge: false);
T("整窗口径: 右缘减整窗宽", fullRight.X == area.Right - 320, $"{fullRight}");

// 0.10.6-dev 回归：整窗口径底缘必须减去整窗高（此前没有 height 参数）
var fullBottom = PocketGeometry.ClampToScreen(new PixelPoint(500, 1100), 320, 240, 1.0, area, allowPartialEdge: false);
T("整窗口径: 底缘减整窗高", fullBottom.Y == area.Bottom - 240, $"{fullBottom}");

// 收起态口径不变：底缘保留 40px 半露
var halfBottom = PocketGeometry.ClampToScreen(new PixelPoint(500, 1100), 320, 240, 1.0, area);
T("收起口径: 底缘保留 40px", halfBottom.Y == area.Bottom - 40, $"{halfBottom}");

// DPI 修复回归：scale=1.5 时 40px 半露口径不再被放大
var halfHi = PocketGeometry.ClampToScreen(new PixelPoint(-500, 500), 320, 240, 1.5, area);
var expectMinX = -PocketGeometry.ToPixels(320, 1.5) + 40;
T("scale=1.5 半露口径精确", halfHi.X == expectMinX, $"{halfHi} vs {expectMinX}");

var snapped = PocketGeometry.SnapRight(new PixelPoint(500, 300), 320, 1.0, area, 0, -1);
T("磁吸右缘: 12px 边距", snapped.X == 1920 - 320 - 12, $"{snapped}");

var def = PocketGeometry.DefaultPosition(320, 460, 1.0, area);
T("默认位置: 右缘居中", def == new PixelPoint(1920 - 320 - 12, (1040 - 460) / 2), $"{def}");

// 0.12.0.8：工作区无效（启动瞬间屏幕枚举未就绪）时所有摆位函数都不动窗口
var emptyArea = new PixelRect(0, 0, 0, 0);
T("空工作区: 钳制原样返回",
  PocketGeometry.ClampToScreen(new PixelPoint(2300, 500), 320, 240, 1.0, emptyArea) == new PixelPoint(2300, 500));
T("空工作区: 磁吸不摆位",
  PocketGeometry.SnapRight(new PixelPoint(2300, 500), 320, 1.0, emptyArea, 0, -1) == new PixelPoint(2300, 500));
T("空工作区: 收边不摆位",
  PocketGeometry.DockPosition(new PixelPoint(2300, 500), 460, 1.0, emptyArea) == new PixelPoint(2300, 500));
T("空工作区: 不判收边", !PocketGeometry.IsDockedPosition(new PixelPoint(0, 300), 1.0, emptyArea));

// ============ OobeProfiles（0.10.5-dev，OOBE 档位预设）============
G("OobeProfiles");
T("KeyOf/TryParse 往返",
  OobeProfiles.KeyOf(OobeProfile.Light) == "light"
  && OobeProfiles.KeyOf(OobeProfile.Standard) == "standard"
  && OobeProfiles.KeyOf(OobeProfile.Full) == "full"
  && OobeProfiles.TryParse("light", out var p1) && p1 == OobeProfile.Light
  && OobeProfiles.TryParse("standard", out var p2) && p2 == OobeProfile.Standard
  && OobeProfiles.TryParse("full", out var p3) && p3 == OobeProfile.Full);
T("预留 launcher key 解析为完整态",
  OobeProfiles.TryParse("launcher", out var p4) && p4 == OobeProfile.Full);
T("非法 key 返回 false", !OobeProfiles.TryParse("xxx", out _));

var lightS = new PocketSettings();
OobeProfiles.Apply(OobeProfile.Light, lightS);
T("轻量态: 通知/时间/控制面板三卡",
  lightS.Features.Clock && lightS.Features.Notices && lightS.Features.Panel
  && !lightS.Features.Shortcuts && !lightS.Features.Ai && !lightS.Features.Timetable);
T("轻量态: 置底 + 上课隐藏 + 普通模式",
  lightS.Layer == 2 && lightS.DisplayMode == 2 && lightS.PresentationModeKey == "normal");

var stdS = new PocketSettings();
OobeProfiles.Apply(OobeProfile.Standard, stdS);
T("标准态: 轻量 + 课表，无 AI/快捷",
  stdS.Features.Timetable && stdS.Features.Clock && stdS.Features.Notices
  && stdS.Features.Panel && !stdS.Features.Shortcuts && !stdS.Features.Ai);
T("标准态: 置底 + 跟随主界面", stdS.Layer == 2 && stdS.DisplayMode == 1);

var fullS = new PocketSettings();
OobeProfiles.Apply(OobeProfile.Full, fullS);
T("完整态: 全卡开启", fullS.Features.Clock && fullS.Features.Notices && fullS.Features.Panel
  && fullS.Features.Timetable && fullS.Features.Shortcuts && fullS.Features.Ai);
T("完整态: 滑动卡包 + 层级渐变 + 常显 + 置顶",
  fullS.PresentationModeKey == "swipe" && fullS.SwipeLayeredGradient
  && fullS.DisplayMode == 0 && fullS.Layer == 1);

// Apply 只动档位语义字段，不动用户数据
var userS = new PocketSettings { Left = 135, Top = 246, Width = 480, Height = 600 };
userS.Notices.Add(new NoticeItem { Text = "明天带跳绳" });
OobeProfiles.Apply(OobeProfile.Full, userS);
T("Apply 不动位置与尺寸", userS.Left == 135 && userS.Top == 246 && userS.Width == 480 && userS.Height == 600);
T("Apply 不动通知列表", userS.Notices.Count == 1 && userS.Notices[0].Text == "明天带跳绳");

// Apply 幂等：同一档重复应用结果一致
OobeProfiles.Apply(OobeProfile.Full, fullS);
T("Apply 幂等", fullS.Layer == 1 && fullS.PresentationModeKey == "swipe" && fullS.Features.Ai);

// ============ 放学判定（0.10.6-dev，明天课表切换兜底）============
G("AllTimeItemsPassed");
var ends = new[] { new TimeSpan(8, 0, 0), new TimeSpan(10, 0, 0), new TimeSpan(17, 5, 0) };
T("最后一项结束时刻即放学（≥ 判定）",
  TimetableDataBuilder.AllTimeItemsPassed(ends, new TimeSpan(17, 5, 0)));
T("最后一项未结束不算放学",
  !TimetableDataBuilder.AllTimeItemsPassed(ends, new TimeSpan(17, 4, 59)));
T("上午课中不算放学",
  !TimetableDataBuilder.AllTimeItemsPassed(ends, new TimeSpan(9, 0, 0)));
T("最后一节已下课、放学项未到也算放学",
  TimetableDataBuilder.AllTimeItemsPassed(new[] { new TimeSpan(17, 0, 0), new TimeSpan(17, 30, 0) },
    new TimeSpan(17, 10, 0)) == false
  && TimetableDataBuilder.AllTimeItemsPassed(new[] { new TimeSpan(17, 0, 0) }, new TimeSpan(17, 10, 0)));
T("空时间表视为已结束", TimetableDataBuilder.AllTimeItemsPassed(Array.Empty<TimeSpan>(), TimeSpan.Zero));

// ============ 位置存档防线（0.10.7-dev 修「重启跳左上角一直没修好」）============
G("IsPositionOnAnyScreen");
PixelRect[] dualAreas = { new(0, 0, 1920, 1040), new(-1920, 0, 1920, 1040) };
T("主屏界内有效", PocketGeometry.IsPositionOnAnyScreen(new PixelPoint(1350, 400), dualAreas));
T("左侧副屏（负坐标）有效", PocketGeometry.IsPositionOnAnyScreen(new PixelPoint(-800, 300), dualAreas));
T("完全出界无效（右外）", !PocketGeometry.IsPositionOnAnyScreen(new PixelPoint(5000, 400), dualAreas));
T("完全出界无效（下方）", !PocketGeometry.IsPositionOnAnyScreen(new PixelPoint(500, 5000), dualAreas));
T("空屏列表一律无效（调用方须短路放行）",
  !PocketGeometry.IsPositionOnAnyScreen(new PixelPoint(100, 100), Array.Empty<PixelRect>()));

// ============ 宿主可见性三态判定（0.10.9-dev 修「跟随主界面从不触发」）============
G("EvaluateHostVisibility");
// CI 2.1.0 隐藏主界面不 Hide() 窗口，只把内容根 GridRoot.IsVisible 置 false：
// 窗口可见 + 内容根不可见 = 宿主认为主界面已隐藏（旧实现只看窗口恒为可见 = 病根）
T("窗口隐藏 = 不可见",
  !HostBridge.EvaluateHostVisibility(false, true, null));
T("窗口可见但内容根隐藏 = 不可见（2.1.0 样式隐藏的真实形态）",
  !HostBridge.EvaluateHostVisibility(true, false, null));
T("窗口与内容根都可见 = 可见",
  HostBridge.EvaluateHostVisibility(true, true, null));
T("目标可见性 false（新版动画起播）= 立即判定隐藏",
  !HostBridge.EvaluateHostVisibility(true, true, false));
T("目标可见性 true 且内容根可见 = 可见",
  HostBridge.EvaluateHostVisibility(true, true, true));

// ============ 上课收边几何（0.10.9-dev 新功能）============
G("DockPosition");
var dockArea = new PixelRect(0, 0, 1920, 1040);
T("收边位 = 右缘留把手（y 不动）",
  PocketGeometry.DockPosition(new PixelPoint(1500, 300), 460, 1.0, dockArea)
  == new PixelPoint(1920 - 6, 300));
T("收边位 y 超出屏幕下缘时钳回",
  PocketGeometry.DockPosition(new PixelPoint(1500, 2000), 460, 1.0, dockArea).Y
  == dockArea.Bottom - 460);
T("125% 缩放把手 ≥ 6 物理像素",
  PocketGeometry.DockPosition(new PixelPoint(1500, 300), 460, 1.25, dockArea).X == 1920 - 8);
T("窗口比屏幕高时 y 钳到顶且区间不反转",
  PocketGeometry.DockPosition(new PixelPoint(1500, 500), 1600, 1.0, dockArea).Y == 0);
T("负坐标工作区（左侧副屏不适用收边，但公式不炸）",
  PocketGeometry.DockPosition(new PixelPoint(-1500, 300), 460, 1.0, new PixelRect(-1920, 0, 1920, 1040)).X
  == -1920 + 1920 - 6);

G("IsDockedPosition");
T("把手位判定命中",
  PocketGeometry.IsDockedPosition(new PixelPoint(1920 - 6, 300), 1.0, dockArea));
T("屏内普通位置不算收边",
  !PocketGeometry.IsDockedPosition(new PixelPoint(1500, 300), 1.0, dockArea));

// ============ 置底判定：下方有外来普通窗口才算被顶起（0.10.9-dev，ATI 思路）============
G("IsRaisedAboveForeignWindow");
T("下方只有桌面 Shell / 本进程窗口 = 没被顶起（不再每秒扰动 Z 序）",
  !PocketGeometry.IsRaisedAboveForeignWindow(new[]
  {
      new ZOrderWindowInfo(false, true, false, false),
      new ZOrderWindowInfo(true, false, false, false)
  }));
T("下方有外来普通窗口 = 被顶起，需要压回",
  PocketGeometry.IsRaisedAboveForeignWindow(new[]
  {
      new ZOrderWindowInfo(false, true, false, false),
      new ZOrderWindowInfo(false, false, false, false)
  }));
T("置顶带 / NOACTIVATE 窗口不算遮挡（跳过继续向下看）",
  PocketGeometry.IsRaisedAboveForeignWindow(new[]
  {
      new ZOrderWindowInfo(false, false, true, false),
      new ZOrderWindowInfo(false, false, false, true),
      new ZOrderWindowInfo(false, false, false, false)
  }));
T("下方只有置顶带窗口 = 没被顶起",
  !PocketGeometry.IsRaisedAboveForeignWindow(new[]
  {
      new ZOrderWindowInfo(false, false, true, false)
  }));

// ============ AIIsland 版本分级（0.10.10.0，三轨接入的判定核心）============
G("AiIsland 版本分级");
T("2.0.0.60000 = 深层（2.0+）", AiIslandBridge.ClassifyVersion("2.0.0.60000") == AiIslandLevel.Deep);
T("2.0.0.0 = 深层", AiIslandBridge.ClassifyVersion("2.0.0.0") == AiIslandLevel.Deep);
T("2.5.1.0 = 深层", AiIslandBridge.ClassifyVersion("2.5.1.0") == AiIslandLevel.Deep);
T("1.9.0.0 = 基础（开放 API 的起点）", AiIslandBridge.ClassifyVersion("1.9.0.0") == AiIslandLevel.Basic);
T("1.9.0.60000 = 基础", AiIslandBridge.ClassifyVersion("1.9.0.60000") == AiIslandLevel.Basic);
T("1.8.9.9 = 版本过低", AiIslandBridge.ClassifyVersion("1.8.9.9") == AiIslandLevel.TooOld);
T("1.0.0.0 = 版本过低", AiIslandBridge.ClassifyVersion("1.0.0.0") == AiIslandLevel.TooOld);
T("空字符串 = 未知（不误判可用）", AiIslandBridge.ClassifyVersion("") == AiIslandLevel.Unknown);
T("null = 未知", AiIslandBridge.ClassifyVersion(null) == AiIslandLevel.Unknown);
T("乱写的版本 = 未知", AiIslandBridge.ClassifyVersion("abc") == AiIslandLevel.Unknown);

T("解析 v2.0.0.60000（带 v 前缀）",
  AiIslandBridge.TryParseVersion("v2.0.0.60000", out var v1) && v1 == new Version(2, 0, 0, 60000));
T("解析 1.9.0.0-dev（去后缀）",
  AiIslandBridge.TryParseVersion("1.9.0.0-dev", out var v2) && v2 == new Version(1, 9, 0, 0));
T("解析失败返回 false", !AiIslandBridge.TryParseVersion("not-a-version", out _));

T("未检测过的状态不可用", !AiIslandStatus.Unknown.Usable);
T("2.0 状态可用且文案含版本",
  new AiIslandStatus(AiIslandLevel.Deep, "2.0.0.60000", true, true, true).Usable);
T("版本过低状态不可用",
  !new AiIslandStatus(AiIslandLevel.TooOld, "1.8.0.0", true, true, false).Usable);

// ============ PockAi 隐藏卡的门槛（0.11.0.0-dev.1）============
G("PockAi 隐藏卡门槛");

var pockSettings = new PocketSettings();
pockSettings.Ai.PockAi.Enabled = true;

T("版本不足 → 菜单隐藏（即使开关开）",
  !PockAiGate.VisibleInMenu(AiIslandLevel.Basic, pockSettings));
T("版本不足 → 不可用",
  !PockAiGate.Active(AiIslandLevel.Basic, pockSettings));

pockSettings.Ai.PockAi.Enabled = false;
T("开关关（未切换）→ 菜单隐藏",
  !PockAiGate.VisibleInMenu(AiIslandLevel.Deep, pockSettings));

pockSettings.Ai.PockAi.Enabled = true;
pockSettings.Ai.Backend = AiBackend.Custom;
T("版本够+开关开+自定义数据源 → 菜单可见",
  PockAiGate.VisibleInMenu(AiIslandLevel.Deep, pockSettings));
T("……但锁定不可用（提示切数据源）",
  !PockAiGate.Active(AiIslandLevel.Deep, pockSettings));
T("锁定提示指向数据源", PockAiGate.LockedHint.Contains("直连 AIIsland 公开 API"));

pockSettings.Ai.Backend = AiBackend.AiIslandApi;
T("三条件齐 → 可用（替换传统卡）",
  PockAiGate.Active(AiIslandLevel.Deep, pockSettings));

// ============ 动画参数（对齐 AIIsland WindowsMotion）============
G("PocketMotion / SpringMotion");

T("AIIsland 时长四档（83/167/250/333）",
  PocketMotion.FadeMs == 83 && PocketMotion.FastMs == 167 &&
  PocketMotion.NormalMs == 250 && PocketMotion.SlowMs == 333);
T("Ease(0)=0, Ease(1)=1",
  Math.Abs(SpringMotion.Ease(0)) < 1e-9 && Math.Abs(SpringMotion.Ease(1) - 1) < 1e-9);
T("越界钳制",
  Math.Abs(SpringMotion.Ease(-2)) < 1e-9 && Math.Abs(SpringMotion.Ease(2) - 1) < 1e-9);

var springMonotonic = true;
var springMax = 0.0;
var springPrev = -1.0;
for (var i = 0; i <= 100; i++)
{
  var v = SpringMotion.Ease(i / 100.0);
  if (v < springPrev) springMonotonic = false;
  springPrev = v;
  springMax = Math.Max(springMax, v);
}
T("Entrance 单调递增且不过冲（≤1）", springMonotonic && springMax <= 1 + 1e-9, $"max={springMax:0.000}");
T("前端快速起步（Ease(0.3) > 线性）", SpringMotion.Ease(0.3) > 0.3);

// ============ 语音 WAV 封装（0.11.0.1-dev1）============
G("WavRecorder WAV 封装");

var oneSecondPcm = new byte[WavRecorder.BytesPerSecond]; // 1 秒静音
var wav = WavRecorder.BuildWav(oneSecondPcm);

int W16(byte[] b, int o) => b[o] | (b[o + 1] << 8);
int W32(byte[] b, int o) => b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
string WAscii(byte[] b, int o) => new(new[] { (char)b[o], (char)b[o + 1], (char)b[o + 2], (char)b[o + 3] });

T("总长 = 44 字节头 + PCM", wav.Length == 44 + oneSecondPcm.Length, $"{wav.Length}");
T("RIFF / WAVE 标记", WAscii(wav, 0) == "RIFF" && WAscii(wav, 8) == "WAVE");
T("RIFF 长度 = 36 + data", W32(wav, 4) == 36 + oneSecondPcm.Length, $"{W32(wav, 4)}");
T("fmt 块标记与长度", WAscii(wav, 12) == "fmt " && W32(wav, 16) == 16);
T("PCM 格式 = 1", W16(wav, 20) == 1);
T("单声道", W16(wav, 22) == 1);
T("采样率 = 16000", W32(wav, 24) == 16000);
T("字节率 = 32000", W32(wav, 28) == 32000);
T("块对齐 = 2", W16(wav, 32) == 2);
T("位深 = 16", W16(wav, 34) == 16);
T("data 块标记与长度", WAscii(wav, 36) == "data" && W32(wav, 40) == oneSecondPcm.Length);
T("PCM 负载原样复制", wav.Length == 44 + oneSecondPcm.Length && wav[44] == 0);

T("空 PCM → 仅 44 字节头", WavRecorder.BuildWav(Array.Empty<byte>()).Length == 44);
T("1 秒换算 = 1.0s", Math.Abs(WavRecorder.DurationOfPcm(WavRecorder.BytesPerSecond).TotalSeconds - 1) < 1e-9);
T("60 秒缓冲 = 1,920,000 字节", WavRecorder.MaxPcmBytes == 1_920_000, $"{WavRecorder.MaxPcmBytes}");
T("接口参数常量", WavRecorder.SampleRate == 16000 && WavRecorder.BitsPerSample == 16 && WavRecorder.Channels == 1);
T("时长换算与录制上限同口径",
  WavRecorder.DurationOfPcm(WavRecorder.MaxPcmBytes).TotalSeconds == WavRecorder.MaxSeconds);

// ============ Agent 状态文案（0.11.0.2-dev1）============
G("Agent 状态文案");

T("Completed → 空提示", AiIslandBridge.ExplainAgentStatus("Completed", null) == "");
T("Busy → 指向岛上助手", AiIslandBridge.ExplainAgentStatus("Busy", null).Contains("岛上助手"));
T("NotConfigured → 指向 API Key", AiIslandBridge.ExplainAgentStatus("NotConfigured", null).Contains("API Key"));
T("AuthorizationDenied → 提示被拒", AiIslandBridge.ExplainAgentStatus("AuthorizationDenied", null).Contains("拒绝"));
T("Failed 带原因", AiIslandBridge.ExplainAgentStatus("Failed", "boom").Contains("boom"));
T("InvalidPrompt → 提到长度上限", AiIslandBridge.ExplainAgentStatus("InvalidPrompt", null).Contains("8 万"));
T("Unavailable → 提到不可用", AiIslandBridge.ExplainAgentStatus("Unavailable", null).Contains("不可用"));
T("未知状态兜底带状态名", AiIslandBridge.ExplainAgentStatus("Weird", null).Contains("Weird"));
T("Incomplete 优先用附带原因", AiIslandBridge.ExplainAgentStatus("Incomplete", "上下文超限").Contains("上下文超限"));

// Agent 进度记录默认值（事件字段按需填充）
var agentEvent = new AiAgentUpdate("ToolStarted", "", "文件搜索", "t1", "桌面", null, null);
T("AiAgentUpdate 字段保存", agentEvent.Kind == "ToolStarted" && agentEvent.ToolName == "文件搜索"
  && agentEvent.ToolCallId == "t1" && agentEvent.ToolTarget == "桌面" && agentEvent.ApprovalSource is null);

// ============ 流式累积（0.12.0.2，BUGS-2026-12-26 Bug3 思考乱码回归）============
G("AiStreamAccumulator 流式累积");

{
    var acc = new AiStreamAccumulator();
    acc.PushReasoning(null, "我");
    acc.PushReasoning(null, "在");
    acc.PushReasoning(null, "想");
    T("思考增量逐字累积", acc.Thought == "我在想", acc.Thought);

    // alpha.34 回归：Reasoning 属性每帧只给「最新一两个字」，旧实现直接覆盖 → 原地重复单字
    var acc2 = new AiStreamAccumulator();
    foreach (var piece in new[] { "我", "在", "想", "什", "么" })
    {
        acc2.PushReasoning(piece, piece);
    }
    T("Reasoning 属性给增量也不回退", acc2.Thought == "我在想什么", acc2.Thought);

    var acc3 = new AiStreamAccumulator();
    acc3.PushReasoning("第一段", null);
    acc3.PushStatus("answering");
    acc3.PushReasoning(null, "补充");
    T("answering 不清思考缓冲", acc3.Thought == "第一段补充", acc3.Thought);

    var acc4 = new AiStreamAccumulator();
    acc4.PushContent(null, "a");
    acc4.PushContent(null, "b");
    T("正文 delta 累积", acc4.Text == "ab", acc4.Text);

    acc4.PushContent("全量快照", null);
    T("正文快照优先覆盖", acc4.Text == "全量快照", acc4.Text);

    acc4.PushStatus("answering");
    acc4.PushContent(null, "x");
    acc4.PushStatus("answering"); // 第二个 answering 不应再清
    acc4.PushContent(null, "y");
    T("answering 只首次清正文", acc4.Text == "xy", acc4.Text);

    var acc5 = new AiStreamAccumulator();
    acc5.PushReasoning(null, null);
    acc5.PushContent(null, null);
    acc5.PushStatus(null);
    T("空值不破坏累积", acc5.Text == "" && acc5.Thought == "");
    T("AnsweringStarted 标志", acc4.AnsweringStarted && !acc5.AnsweringStarted);
}

// ============ 历史折叠（0.12.0.2，BUGS-2026-12-26 Bug4 直连无上下文）============
G("AiService 历史折叠");

{
    var single = new List<(string Role, string Content)> { ("system", "sys"), ("user", "你好") };
    T("无历史原样返回", AiService.FoldHistoryForSingleTurn(single) == "你好");

    var multi = new List<(string Role, string Content)>
    {
        ("system", "sys"),
        ("user", "我叫小明"),
        ("assistant", "好的，小明"),
        ("user", "我叫什么")
    };
    var folded = AiService.FoldHistoryForSingleTurn(multi);
    T("多轮折叠含历史", folded.Contains("我叫小明") && folded.Contains("好的，小明"));
    T("多轮折叠以当前提问结尾", folded.TrimEnd().EndsWith("我叫什么"));
    T("system 不进历史", !folded.Contains("sys"));

    T("无 user 返回空",
      AiService.FoldHistoryForSingleTurn(new List<(string Role, string Content)> { ("system", "s") }) == "");

    // 超长历史从旧到新丢弃
    var longHistory = new List<(string Role, string Content)> { ("system", "s") };
    for (var i = 0; i < 20; i++)
    {
        longHistory.Add(("user", new string('x', 1000)));
    }

    longHistory.Add(("user", "最后的问题"));
    var foldedLong = AiService.FoldHistoryForSingleTurn(longHistory);
    T("超长历史被裁剪", foldedLong.Length < 8000, foldedLong.Length.ToString());
    T("裁剪后仍保留当前提问", foldedLong.EndsWith("最后的问题"));

    var withEmpty = new List<(string Role, string Content)>
    {
        ("system", "s"), ("user", "  "), ("assistant", "回答"), ("user", "问题")
    };
    T("空白历史条目跳过", !AiService.FoldHistoryForSingleTurn(withEmpty).Contains("用户：  "));
}

// ============ 多窗口摆位闸门（0.12.0.3，BUGS-2026-12-26 Bug1 防线） ============
{
    G("多窗口摆位闸门 CardPlacementGuard");
    var screens = new[]
    {
        new PixelRect(-1920, 0, 1920, 1040),   // 左侧副屏（负坐标）
        new PixelRect(0, 0, 1920, 1040),       // 主屏工作区
        new PixelRect(1920, 0, 1920, 1040)     // 右侧副屏
    };
    PixelRect[] none = Array.Empty<PixelRect>();

    // —— 落盘闸门 ——
    T("启动稳定期内拒写", !CardPlacementGuard.ShouldPersist(new PixelPoint(100, 100), screens, true, false));
    T("稳定期内拖动收尾可强制落盘",
        CardPlacementGuard.ShouldPersist(new PixelPoint(100, 100), screens, true, true));
    T("稳定期后屏内位置放行",
        CardPlacementGuard.ShouldPersist(new PixelPoint(100, 100), screens, false, false));
    T("屏外瞬态位置拒写",
        !CardPlacementGuard.ShouldPersist(new PixelPoint(5000, 5000), screens, false, false));
    T("副屏位置放行",
        CardPlacementGuard.ShouldPersist(new PixelPoint(2000, 200), screens, false, false));
    T("拿不到屏幕信息时放行（无法判定）",
        CardPlacementGuard.ShouldPersist(new PixelPoint(5000, 5000), none, false, false));
    T("强制落盘也拦屏外位置",
        !CardPlacementGuard.ShouldPersist(new PixelPoint(5000, 5000), screens, true, true));

    // —— 存档判废 ——
    T("正常存档有效", CardPlacementGuard.IsArchiveValid(100, 100, screens, false));
    T("左副屏负坐标有效（0.12.0.8）", CardPlacementGuard.IsArchiveValid(-500, 100, screens, false));
    T("无交集判废", !CardPlacementGuard.IsArchiveValid(5000, 5000, screens, false));
    T("磁吸模式 (0,0) 判废", !CardPlacementGuard.IsArchiveValid(0, 0, screens, true));
    T("自由模式 (0,0) 保留", CardPlacementGuard.IsArchiveValid(0, 0, screens, false));
    T("拿不到屏幕信息时放行", CardPlacementGuard.IsArchiveValid(5000, 5000, none, false));
    T("拿不到屏幕信息时负坐标也放行", CardPlacementGuard.IsArchiveValid(-8, 0, none, false));
}

// ============ 位置存档标记（0.12.0.8，v12 迁移） ============
{
    G("位置存档标记 HasSavedPosition");
    // 用 v11 旧档验证迁移（ConfigVersion 设 11 触发 v12 迁移）
    var oldPos = new PocketSettings { ConfigVersion = 11, Left = 120, Top = 80 };
    SettingsMigrator.Migrate(oldPos);
    T("旧档正坐标 → 有存档", oldPos.HasSavedPosition && oldPos.ConfigVersion == 12);

    var oldEmpty = new PocketSettings { ConfigVersion = 11, Left = -1, Top = -1 };
    SettingsMigrator.Migrate(oldEmpty);
    T("旧档未保存 → 无存档", !oldEmpty.HasSavedPosition && oldEmpty.ConfigVersion == 12);

    var oldNeg = new PocketSettings { ConfigVersion = 11, Left = -1920, Top = 100 };
    SettingsMigrator.Migrate(oldNeg);
    T("旧档负坐标按旧口径判废（迁移只认旧语义）", !oldNeg.HasSavedPosition);

    var fresh = new PocketSettings();
    T("新档默认无存档且已是 v12", !fresh.HasSavedPosition && fresh.ConfigVersion == 12);
}

// ============ 侧边栏盒子（0.12.0.4，独立外壳的纯函数） ============
{
    G("侧边栏几何 SidebarGeometry");
    var sbArea = new PixelRect(0, 0, 1920, 1040);

    T("宽度低于下限夹到 240", SidebarGeometry.ClampWidth(100, sbArea, 1) == 240);
    T("宽度高于上限夹到 720", SidebarGeometry.ClampWidth(900, sbArea, 1) == 720);
    T("窄屏按可用宽度夹取", Math.Abs(SidebarGeometry.ClampWidth(700, new PixelRect(0, 0, 600, 800), 1) - 600) < 1e-9);
    T("窄到比下限还窄时仍保底 240", SidebarGeometry.ClampWidth(700, new PixelRect(0, 0, 200, 800), 1) == 240);
    T("150% 缩放按 DIP 换算可用宽度",
        Math.Abs(SidebarGeometry.ClampWidth(720, new PixelRect(0, 0, 1200, 800), 1.5) - 720) < 1e-9);

    T("收回态只剩把手宽度", SidebarGeometry.Width(340, 0) == SidebarGeometry.HandleWidth);
    T("全展开等于完整宽度", SidebarGeometry.Width(340, 1) == 340);
    // HandleWidth 0.12.0.6 起由 8 → 18（梯形把手）：中点值随把手宽度同步变化
    T("半展开取中间值", Math.Abs(SidebarGeometry.Width(340, 0.5) - 179) < 1e-9);
    T("进度越界被钳制", SidebarGeometry.Width(340, -3) == SidebarGeometry.HandleWidth &&
        SidebarGeometry.Width(340, 7) == 340);

    var sbPos = SidebarGeometry.Position(sbArea, 1, 340);
    T("永远贴工作区右缘", sbPos.X == sbArea.Right - 340);
    T("顶部留 8 DIP", sbPos.Y == 8);
    T("150% 缩放按物理像素贴右缘",
        SidebarGeometry.Position(sbArea, 1.5, 340).X == sbArea.Right - 510);

    T("高度撑满工作区减上下留白", Math.Abs(SidebarGeometry.Height(sbArea, 1) - 1024) < 1e-9);
    T("矮屏保底最小高度", SidebarGeometry.Height(new PixelRect(0, 0, 1920, 200), 1) == SidebarGeometry.MinHeight);

    T("贴右缘算碰到", SidebarGeometry.IsNearRightEdge(new PixelPoint(1915, 500), sbArea));
    T("离右缘远不算", !SidebarGeometry.IsNearRightEdge(new PixelPoint(1800, 500), sbArea));
    T("右缘但在工作区外不算", !SidebarGeometry.IsNearRightEdge(new PixelPoint(1915, -20), sbArea));

    G("侧边栏策略 SidebarPolicy");
    T("非上课一律展开",
        SidebarPolicy.ResolveRestingState(SidebarSettings.ClassKeepHandle, false, false) == SidebarState.Open);
    T("上课默认保持把手",
        SidebarPolicy.ResolveRestingState(SidebarSettings.ClassKeepHandle, true, false) == SidebarState.Handle);
    T("上课完全隐藏",
        SidebarPolicy.ResolveRestingState(SidebarSettings.ClassHide, true, false) == SidebarState.Hidden);
    T("上课隐藏但用户唤醒过则展开",
        SidebarPolicy.ResolveRestingState(SidebarSettings.ClassHide, true, true) == SidebarState.Open);
    T("上课不受影响",
        SidebarPolicy.ResolveRestingState(SidebarSettings.ClassIgnore, true, false) == SidebarState.Open);
    T("越界的上课行为按夹取处理（负数→保持把手，越大→不受影响）",
        SidebarPolicy.ResolveRestingState(-5, true, false) == SidebarState.Handle &&
        SidebarPolicy.ResolveRestingState(99, true, false) == SidebarState.Open);

    T("指针在窗口内不收回", !SidebarPolicy.ShouldAutoClose(true, false));
    T("忙碌时不收回", !SidebarPolicy.ShouldAutoClose(false, true));
    T("离开且空闲才收回", SidebarPolicy.ShouldAutoClose(false, false));

    T("关掉浮起开关后一律不浮", !SidebarPolicy.ShouldRaise(false, true, true));
    T("碰到右缘浮起", SidebarPolicy.ShouldRaise(true, true, false));
    T("指针在侧边栏里浮起", SidebarPolicy.ShouldRaise(true, false, true));
    T("都不到则不浮", !SidebarPolicy.ShouldRaise(true, false, false));

    T("收回延迟非法值回落 850", SidebarPolicy.NormalizeAutoCloseDelay(0) == 850 &&
        SidebarPolicy.NormalizeAutoCloseDelay(-5) == 850);
    T("收回延迟夹在 200~10000",
        SidebarPolicy.NormalizeAutoCloseDelay(10) == 200 && SidebarPolicy.NormalizeAutoCloseDelay(99999) == 10000);

    var sbAvailable = new[] { "time", "shortcuts", "panel", "ai", "notices", "timetable" };
    var sbOrder = new[] { "panel", "time", "notices" };

    var sbResolved = SidebarPolicy.ResolveCards(sbAvailable, sbOrder, Array.Empty<string>());
    T("存档顺序优先", sbResolved.Take(3).SequenceEqual(sbOrder));
    T("新卡片补到末尾", sbResolved.Count == sbAvailable.Length && sbResolved[^1] == "timetable");
    T("已拿掉的不出现",
        !SidebarPolicy.ResolveCards(sbAvailable, sbOrder, new[] { "time", "notices" }).Contains("time"));
    T("存档里的陌生 id 被忽略",
        SidebarPolicy.ResolveCards(sbAvailable, new[] { "ghost", "time" }, Array.Empty<string>())[0] == "time");
    T("存档顺序重复只留一个",
        SidebarPolicy.ResolveCards(sbAvailable, new[] { "time", "time" }, Array.Empty<string>()).Count(id => id == "time") == 1);

    T("默认展开前两张",
        SidebarPolicy.ResolveExpanded(sbResolved, Array.Empty<string>()).SequenceEqual(new[] { "panel", "time" }));
    T("存档展开按侧边栏顺序输出",
        SidebarPolicy.ResolveExpanded(sbResolved, new[] { "time", "panel" }).SequenceEqual(new[] { "panel", "time" }));
    T("存档展开里已不存在的卡被忽略",
        SidebarPolicy.ResolveExpanded(sbResolved, new[] { "ghost" }).Count == 0);

    T("切换卡片挑还没放进去的",
        SidebarPolicy.NextCardId("panel", sbAvailable, sbResolved, Array.Empty<string>()) == null ||
        !sbResolved.Contains(SidebarPolicy.NextCardId("panel", sbAvailable, sbResolved, Array.Empty<string>())!));
    T("切走一张后能换到它",
        SidebarPolicy.NextCardId("panel", sbAvailable, new[] { "panel", "time", "notices" }, Array.Empty<string>()) == "shortcuts");
    T("已拿掉的不参与切换",
        SidebarPolicy.NextCardId("panel", sbAvailable, new[] { "panel" }, new[] { "shortcuts" }) == "time");
    T("全部占满时无可切换",
        SidebarPolicy.NextCardId("panel", sbAvailable, sbAvailable, Array.Empty<string>()) == null);

    var sbSettings = new SidebarSettings { CardOrder = { "time", "panel" }, ExpandedCards = { "time" } };
    SidebarPolicy.RemoveCard(sbSettings, "time");
    T("拿掉后从顺序与展开里消失",
        !sbSettings.CardOrder.Contains("time") && !sbSettings.ExpandedCards.Contains("time"));
    T("拿掉会被记住", sbSettings.RemovedCards.Contains("time"));
    SidebarPolicy.RemoveCard(sbSettings, "time");
    T("重复拿掉不重复记", sbSettings.RemovedCards.Count(x => x == "time") == 1);
    SidebarPolicy.RestoreCard(sbSettings, "time");
    T("控制台可加回", !sbSettings.RemovedCards.Contains("time") && sbSettings.CardOrder.Contains("time"));
    SidebarPolicy.ResetLayout(sbSettings);
    T("恢复默认布局清空三项",
        sbSettings.CardOrder.Count == 0 && sbSettings.ExpandedCards.Count == 0 && sbSettings.RemovedCards.Count == 0);
}

// ============ 侧边栏专属设置（0.12.0.5） ============
{
    G("侧边栏选项 SidebarOptions");
    T("宽度夹取", SidebarOptions.NormalizeWidth(100) == 240 && SidebarOptions.NormalizeWidth(900) == 720);
    T("宽度非法值回落 340", SidebarOptions.NormalizeWidth(double.NaN) == 340);
    T("高度夹取", SidebarOptions.NormalizeHeight(100) == SidebarGeometry.MinHeight &&
        SidebarOptions.NormalizeHeight(99999) == 2400);
    T("留白夹取", SidebarOptions.NormalizeMargin(-5) == 0 && SidebarOptions.NormalizeMargin(999) == 160);
    T("圆角夹取", SidebarOptions.NormalizeCornerRadius(-1) == 0 && SidebarOptions.NormalizeCornerRadius(99) == 28);
    T("不透明度夹取", SidebarOptions.NormalizeOpacity(5) == 20 && SidebarOptions.NormalizeOpacity(150) == 100);
    T("字号缩放夹取", Math.Abs(SidebarOptions.NormalizeFontScale(0.2) - 0.8) < 1e-9 &&
        Math.Abs(SidebarOptions.NormalizeFontScale(9) - 1.4) < 1e-9);
    T("主题 / 层级 / 视图 / 排列夹取",
        SidebarOptions.NormalizeTheme(-9) == -1 && SidebarOptions.NormalizeTheme(9) == 2 &&
        SidebarOptions.NormalizeLayer(-1) == 0 && SidebarOptions.NormalizeLayer(9) == 3 &&
        SidebarOptions.NormalizeView(9) == 1 && SidebarOptions.NormalizeLayout(9) == 2);

    T("普通模式可与侧边栏共存",
        SidebarOptions.ResolveShells("normal", true) == (true, true));
    T("卡包模式可与侧边栏共存",
        SidebarOptions.ResolveShells("swipe", true) == (true, true));
    T("窗口模式独占侧边栏",
        SidebarOptions.ResolveShells("multi", true) == (true, false));
    T("没开侧边栏就只有主窗口",
        SidebarOptions.ResolveShells("normal", false) == (true, false));

    T("旧存档：侧边栏模式 → 普通模式 + 开关打开",
        SidebarOptions.MigrateMode("sidebar", false) == ("normal", true));
    T("旧存档：其它模式保持不变",
        SidebarOptions.MigrateMode("swipe", false) == ("swipe", false));
    T("旧存档：未知模式回落普通",
        SidebarOptions.MigrateMode("ghost", true) == ("normal", true));

    var sbArea2 = new PixelRect(0, 0, 1920, 1040);
    T("撑满高度扣掉上下留白",
        Math.Abs(SidebarOptions.Height(sbArea2, 1, true, 720, 8, 8) - 1024) < 1e-9);
    T("自定义高度在可用范围内生效",
        Math.Abs(SidebarOptions.Height(sbArea2, 1, false, 700, 8, 8) - 700) < 1e-9);
    T("自定义高度不会超出工作区",
        Math.Abs(SidebarOptions.Height(sbArea2, 1, false, 5000, 8, 8) - 1024) < 1e-9);
    T("留白加大后高度变矮",
        Math.Abs(SidebarOptions.Height(sbArea2, 1, true, 720, 40, 40) - 960) < 1e-9);
    T("顶端位置 = 工作区顶 + 上留白", SidebarOptions.Top(sbArea2, 1.5, 8) == 12);

    var sbSettings2 = new SidebarSettings
    {
        Width = 500, FillHeight = false, Height = 900, TopMargin = 30, BottomMargin = 40,
        CornerRadius = 20, Opacity = 60, Theme = 1, FontScale = 1.2, LayerMode = 3,
        ClassBehavior = SidebarSettings.ClassHide, AutoCloseDelayMs = 2000, RaiseOnEdgeHover = false,
        BottomView = SidebarOptions.ViewLaunchpad, LaunchLayout = SidebarOptions.LayoutGrid,
        ShowBottomBar = false, Enabled = true
    };
    sbSettings2.CardOrder.Add("time");
    SidebarOptions.ResetAll(sbSettings2);
    T("恢复默认：尺寸 / 层级 / 外观 / 上课全部回默认",
        sbSettings2.Width == 340 && sbSettings2.FillHeight && sbSettings2.Height == 720 &&
        sbSettings2.TopMargin == SidebarGeometry.VerticalMargin &&
        sbSettings2.BottomMargin == SidebarGeometry.VerticalMargin &&
        sbSettings2.CornerRadius == 8 && Math.Abs(sbSettings2.Opacity - 100) < 1e-9 &&
        sbSettings2.Theme == -1 && Math.Abs(sbSettings2.FontScale - 1) < 1e-9 &&
        sbSettings2.LayerMode == 0 && sbSettings2.ClassBehavior == SidebarSettings.ClassKeepHandle &&
        sbSettings2.AutoCloseDelayMs == 850 && sbSettings2.RaiseOnEdgeHover);
    T("恢复默认：底部视图与排列回默认",
        sbSettings2.BottomView == SidebarOptions.ViewConsole &&
        sbSettings2.LaunchLayout == SidebarOptions.LayoutRows && sbSettings2.ShowBottomBar);
    T("恢复默认：卡片布局清空", sbSettings2.CardOrder.Count == 0);
    T("恢复默认：总开关保持不动", sbSettings2.Enabled);
}

// ============ 侧边栏弹簧动画（0.12.0.6） ============
{
    G("侧边栏弹簧 SidebarSpring");
    var sp0 = SidebarSpring.Evaluate(0, 1, 0, 0);
    T("t=0 时位置与速度不变", sp0.Position == 0 && sp0.Velocity == 0);

    var sp1 = SidebarSpring.Evaluate(0, 1, 0, 0.05);
    T("起步阶段向目标靠近", sp1.Position > 0 && sp1.Position < 1);
    T("起步阶段速度为正", sp1.Velocity > 0);

    var sp2 = SidebarSpring.Evaluate(0, 1, 0, 0.5);
    T("0.5 秒后基本到位", Math.Abs(sp2.Position - 1) < 0.02);
    T("0.5 秒后速度很小", Math.Abs(sp2.Velocity) < 0.2);
    T("足够久之后停稳", SidebarSpring.IsSettled(
        SidebarSpring.Evaluate(0, 1, 0, 3).Position,
        SidebarSpring.Evaluate(0, 1, 0, 3).Velocity, 1));

    T("中途不会掉帧跳变（帧率无关）",
        Math.Abs(SidebarSpring.Evaluate(0, 1, 0, 0.20).Position -
                 SidebarSpring.Evaluate(0, 1, 0, 0.21).Position) < 0.08);

    var peak = 0.0;
    for (var ms = 0; ms <= 600; ms += 5)
    {
        peak = Math.Max(peak, SidebarSpring.Evaluate(0, 1, 0, ms / 1000.0).Position);
    }

    T("带一点过冲（弹簧感）", peak > 1.0 && peak < 1.08);

    T("向下收同样成立",
        SidebarSpring.Evaluate(1, 0, 0, 0.05).Position < 1 &&
        SidebarSpring.Evaluate(1, 0, 0, 0.5).Position < 0.02);

    T("负时间按未开始处理",
        SidebarSpring.Evaluate(0.3, 1, 0, -1) == (0.3, 0));

    T("未到位不算停稳", !SidebarSpring.IsSettled(0.9, 0.5, 1));
    T("位置贴近但还在动也不算停稳", !SidebarSpring.IsSettled(0.9999, 0.5, 1));
    T("到位且静止算停稳", SidebarSpring.IsSettled(0.9999, 0.0001, 1));

    T("显示进度夹在 0~1（过冲不拉宽窗口）",
        SidebarSpring.ToProgress(1.05) == 1 && SidebarSpring.ToProgress(-0.2) == 0);
}

// ============ DutyIsland 轮换推演（0.12.0.6，纯函数）============
G("DutyIsland 轮换推演 ComputeRollIndex");

{
    var mon = new DateOnly(2026, 12, 21);   // 周一
    var fri = new DateOnly(2026, 12, 18);   // 周五

    T("无轮换项 → 索引不变",
        DutyIslandBridge.ComputeRollIndex(mon, 2, mon.AddDays(-1), 0, 1, true, false) == 2);
    T("目标=基准日 → 不变",
        DutyIslandBridge.ComputeRollIndex(mon, 3, mon, 3, 1, true, false) == 3);
    T("目标在过去 → 不变",
        DutyIslandBridge.ComputeRollIndex(mon.AddDays(-1), 3, mon, 5, 1, true, false) == 3);

    T("每天轮换 +1 天 → +1",
        DutyIslandBridge.ComputeRollIndex(mon.AddDays(1), 0, mon, 5, 1, true, false) == 1);
    T("跳周末：周五→周一 只 +1（跳过周六日）",
        DutyIslandBridge.ComputeRollIndex(fri.AddDays(3), 0, fri, 5, 1, true, true) == 1);
    T("两天一组：+2 天 → +1",
        DutyIslandBridge.ComputeRollIndex(mon.AddDays(2), 0, mon, 5, 2, true, false) == 1);

    T("非逐日：未超间隔 → 不变",
        DutyIslandBridge.ComputeRollIndex(mon.AddDays(1), 0, mon, 5, 2, false, false) == 0);
    T("非逐日：超过间隔 → +1",
        DutyIslandBridge.ComputeRollIndex(mon.AddDays(3), 0, mon, 5, 2, false, false) == 1);
    T("非逐日：目标在周末且跳周末 → 不变",
        DutyIslandBridge.ComputeRollIndex(new DateOnly(2026, 12, 20), 0, fri, 5, 1, false, true) == 0);

    T("取模回绕：末组 +1 → 0",
        DutyIslandBridge.ComputeRollIndex(mon.AddDays(1), 4, mon, 5, 1, true, false) == 0);
}

// ============ 结果 ============
Console.WriteLine();
Console.WriteLine($"==== {passed} 通过 / {failed} 失败 ====");
return failed == 0 ? 0 : 1;
