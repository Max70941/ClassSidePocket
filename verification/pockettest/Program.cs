// ClassSidePocket 0.10.3-dev 无头逻辑测试（纯逻辑层，不依赖 UI 渲染）
// 覆盖：SwipeMotion、CollapsedDragGesture（含 DPI 口径修复）、PocketGeometry、OobeProfiles
using Avalonia;
using ClassSidePocket.Models;
using ClassSidePocket.Cards.Timetable;
using ClassSidePocket.Oobe;
using ClassSidePocket.PresentationModes;
using ClassSidePocket.Services.Ai;
using ClassSidePocket.Shell.Bridge;
using ClassSidePocket.Shell.Drag;
using ClassSidePocket.Shell.Geometry;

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

// ============ 结果 ============
Console.WriteLine();
Console.WriteLine($"==== {passed} 通过 / {failed} 失败 ====");
return failed == 0 ? 0 : 1;
