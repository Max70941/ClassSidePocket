# ClassSidePocket 开发交接（HANDOFF）· PockAi 猫的小本本

> 面向「下一次接手本项目的人 / 会话」。代码注释里的「红线（HANDOFF §2①）」等引用**指向本文档**。
> 写于 2026-12-12，对应版本 **0.11.0.3-dev1**（开发版，未发布）。
>
> （耳朵竖起来）这本小本本是 PockAi 猫自己记的交接笔记：技术内容照常写，偶尔夹两句猫话，不碍事。

## 0. 现状速览

| 项 | 值 |
|---|---|
| 当前版本 | **0.12.0.5**（`manifest.yml`，PR #2 合并后的 main + 四轮修复，本地构建未发 GitHub）；适配 ClassIsland 2.1.0+ / PluginSdk 2.1.0 |
| Git | 分支 `main`：… → `5886cdb`（PR #1）→ PR #2（qbw101 多窗口 / 会话 / 动效 / 设置页重构）→ 本轮 0.12.0.2 修复（未推送） |
| 验证状态 | 逻辑回归 **231/231** 通过（**必跑**，0.12.0.5 +24 项侧边栏专属设置纯函数）；无头卡片套件 **131/131**；设置页审计 **主设置 77 字段 + 侧边栏设置页 16 字段 × 两种布局** + 动效检查通过（可选增强验证，见 §6）；`--cards` 全量套件在 0.12.0.3 对照树上同样停在「Session metadata」（既有环境限制，非本轮回归）；**窗口几何 / 侧边栏层级类改动仍需实机复验** |
| 待办 | 窗口模式重构「一主多副」（Bug5，形态已确认待开版）→ [`docs/BUGS-2026-12-26.md`](docs/BUGS-2026-12-26.md)；PockAi 形象系统一期；侧边栏已独立成板块（0.12.0.4）并有专属设置页 + 启动台（0.12.0.5，见 [`docs/SIDEBAR-重构蓝图.md`](docs/SIDEBAR-重构蓝图.md) §八 / §九），待实机验证清单见该文 |

---

## 1. 架构地图

```
PocketPlugin.cs            插件入口：设置加载/迁移、OOBE、托盘、退出落盘
Views/
  PocketWindow.*.cs        主窗口，按职责拆 partial：.axaml.cs 主干 / .Collapse 收起态 /
                           .Dock 上课收边 / .Ticker 秒针 / .Appearance 外观
  Settings/                插件设置页、窗口设置独立弹窗（含小幕布预览）
  OobeWindow.*             首次启动引导
Shell/
  Position/                位置与尺寸中枢：PositionStore（恢复/保存/磁吸/钳制）、
                           SaveGate（启动稳定期）、BoundsTarget（写哪组尺寸）、IDockController
  Geometry/PocketGeometry  纯函数几何：DIP↔像素、贴右缘、钳制、收边位、置底 Z 序判定
  Drag/                    DragService（手势）+ DragPositionPacer（渲染帧节拍）
  Layer/                   DesktopLayer（Win32 Z 序）、LayerService、OskShiftGuard
  DisplayPolicy/           显示策略三态（常显 / 跟随主界面 / 自定义上课行为）
  Sheet/                   卡片内设置弹层服务
  Bridge/HostBridge        与 ClassIsland 宿主的桥接
Cards/                     6 张卡：Time / Shortcuts / Panel / AiCard / PockAiCard / Notices / Timetable
PresentationModes/         呈现模式：NormalStack（完整）、SwipeCards（卡包）、Placeholder（预留）
Services/Ai/               AI 全家：AiService、AiIslandBridge（反射桥）、PockAiGate、AiAskParser、
                           AiMarkdown、AiSettingsSheet、WavRecorder、AiGuard、两个 UnlockSession
Models/ · Migrations/      配置模型与版本迁移（v1→v9）
Messaging/                 PocketBus 消息总线
verification/              pockettest（纯函数逻辑回归）+ headless（无头渲染 + 截图）
```

**分层原则**：判定逻辑尽量沉到纯函数（`PocketGeometry` / `SwipeMotion` / `SpringMotion` / `TimetableDataBuilder` / `NoticeReminderEvaluator` / `AiAskParser`），不读 this、不碰控件、不看时钟——这样才能被逻辑回归稳定覆盖（无头渲染则属于可选增强验证）。视图只做装配。

---

## 2. 红线（改代码前必读）

> 这些是踩过坑、复发过多次才收敛的约束。**删掉或绕开其中任何一条，对应 bug 会原样回来。**
> （肉垫按住）这一节是本猫一次次复现换来的，别手滑。

| 编号 | 红线 | 位置 |
|---|---|---|
| §2① | 窗口管理器可能在 `OnLoaded` **之后**覆盖窗口位置 → 恢复后必须二次校验（`EnsureRestoredPosition`）+ 启动校正。删了这步，插件 / 宿主重启后窗口跳屏幕左上角 | `PositionStore` |
| §2② | *（代码中无引用，编号保留）* 疑与窗口尺寸 / 主窗口可见性判定相关，待补 | — |
| §2③ | 置底必须**先查 Z 序、再按需压底**。盲发 `SetWindowPos` 会扰动桌面图标和主程序，表现为周期性闪烁 | `LayerService` |
| §2④ | **不用 `BeginMoveDrag`**——触摸屏上经常不响应；自己实现手势（指针屏幕像素 − 按下偏移） | `DragService` |
| §2⑤ | 窗口内坐标是 **DIP**、屏幕/窗口位置是**物理像素**，换算必须过缩放比。125% / 150% / 混合 DPI 多屏实机才炸，无头测不出来 | `DragService` / `PocketGeometry` |
| §2⑥ | 紧凑尺寸写 `CompactWidth/Height`，**绝不覆盖正常尺寸** `Width/Height` | `BoundsTarget` |
| §2⑦ | 显示策略是**三态不是布尔**，退回布尔会丢掉「上课时隐藏」 | `DisplayPolicyService` |
| 附 | 收边（上课收到右缘）位置是**临时态，绝不写入存档**——0.10.8 存档污染教训的直接应用 | `PocketWindow.Dock.cs` / `PositionStore.Save` |
| 附 | 帧节拍间隔约 15.6ms，拿它做 `<16ms` 判断会稳定跳拍、锁 32fps（ATI 踩过的坑） | `DragPositionPacer` |
| §2⑧ | **多窗口（multi / sidebar）必须走与普通模式同款的位置防线**：启动稳定期 + 无交集拒写 + 污染档判废 + 启动校正。PR #2 的 `SaveCardPlacement` 直接写档、且 `SpecialLayout` 下跳过 `BeginStartupCorrection` / `EnsureRestoredPosition` → 重启偶发跳 (0,0) | `PocketWindow.Layouts.cs` / `PositionStore` |
| §2⑨ | 流式桥接与气泡层的约定：**sink 永远输出全量文本**（桥接闭包内自己累积），气泡只做覆盖显示。「快照优先 + 每个 answering 都清空缓冲」在 alpha.34 上让思考缓冲反复归零 → 气泡原地重复单字像乱码 | `AiStreamAccumulator` / `AiIslandBridge` / `PockAiCard` |
| §2⑩ | AIIsland 公开层**不带历史**：直连轨道必须自己把 `_chatHistory` 折进 user 消息（`FoldHistoryForSingleTurn`），否则每轮都是全新一问一答（OpenAI 兼容轨道发整个 messages，不受影响） | `AiService` |
| §2⑪ | 上课自动隐藏 / 收边都要有**本节课豁免**（`_dockSuppressed` / `_hiddenSuppressed`）：用户点击唤醒或托盘显示 = 明确意图，不置位的话 60ms 轮询 / Peek 的 800ms 计时器会立刻把它收回去；上课事件重入时重置 | `DisplayPolicyService` / `PocketWindow.Dock.cs` |

---

## 3. 试错要点（按主题）

### 3.1 窗口位置记忆（0.10.1 → 0.10.8，三度修复才根治）

**根因链**：启动稳定期「到点补报」把瞬态位置无条件写进存档。一体机开机分辨率切换窗口期 / 宿主重排期，屏幕枚举异常时钳制结果可能是原点；存档一旦变成 (0,0)，之后所有位置校正都把「左上角」当成正确值 → 死循环。

**四道防线（缺一不可）**：

1. **落盘防线**：当前位置与所有屏幕工作区都无交集 → 拒绝写档（用户拖动路径有拖动期钳制兜底，不受影响）；
2. **恢复防线**：存档位置不在任何屏幕工作区 → 判为无效档，回退默认位置（右缘居中）；磁吸模式下存档 X 恒为「右缘 − 宽 − 边距」的算式结果，(0,0) 必为污染档，直接判废；
3. **校正窗口**：固定 10 次 × 500ms 跑满前 5 秒（早期版本「稳定期开闸即停」导致实际只跑 0.5~1 秒）；
4. **抢窗修复**：用户拖动收尾 / 设置页改坐标时**立即停止**启动校正，否则前几秒内拖好的位置会被校正弹回存档点。

**其他相关教训**：
- 程序主动摆位一律走 `SetPosition`（`_snapping` 语义，PositionChanged 不触发保存）；直接给 `win.Position` 赋值会把启动摆位当成用户拖动 → 污染存档；
- `fullyVisible` 口径曾经右/下边界写死 `-40` 且缺高度参数，导致「整窗拉回」名不副实，320px 宽的窗口可以只露 40px——「卡在右缘」反复复发的根因；
- 展开态拖动松手后要按形态二次钳制（展开整窗可见 / 收起保留 40px 半露），否则窗口大半出屏、标题栏热区跟着出屏，用户再也拖不回来。

> ⚠️ 已知残留：收起浮窗重启后位置恢复仍不可靠（屏幕枚举失败时 `Restore` 直接短路）。见 bug 小结 #2。
> **已于 0.12.0.2 修复**：`Restore` 枚举失败不再短路（退用任一工作区 / 1920×1040 兜底）、新增 `Screens.Changed` 防抖 400ms 重校、退出前强制 `SaveBounds(force: true)`。

**multi / sidebar 模式的补充（0.12.0.2，BUGS-2026-12-26 Bug1）**：PR #2 的多窗口绕开了普通模式的整套管线——`SaveCardPlacement` 直接写 `CardWindows`（不过 SaveGate、无交集拒写），`SpecialLayout` 下跳过启动校正与二次校验，恢复时也没有污染档判废。于是 WM 抢位的瞬态 (0,0) 会直接进档，下次启动被原样恢复——这就是「位置记忆修过这么多次还是复发」的真相：**每次都在修普通模式管线，而用户实际用的是 multi 模式**。修复后三道闸全部补齐（红线 §2⑧），并新增 5 秒 × 10 次的轻量校正 `BeginPlacementCorrection`（拖动 / 弹层 / 收边时立即停；force 落盘时停校正，否则前 5 秒内摆好的位置会被弹回存档点）。

### 3.2 置底与闪烁

- 判定从「必须紧挨主窗正后方」改为「**下方有外来普通窗口**」（排除桌面 Shell / 本进程 / 置顶带 / NOACTIVATE）——CI 设置窗、语音通知窗插进 Z 序不再误判，也就不必每秒发 `SetWindowPos` 扰动 Z 序（闪烁的温床）；
- 机会性压底节流 1.5s；10 秒内压 4 次判定为「有东西在抢层级」→ 主动让步；
- `SetWindowPos` 补 `SWP_NOSENDCHANGING / SWP_NOOWNERZORDER`；
- **拖动中跳过置底校正**（拖动会激活窗口被 OS 提前，每秒压回 = 桌面图标跟着闪），松手时补一次。

### 3.3 ClassIsland 2.x 宿主行为（与直觉相反的地方）

| 坑 | 真相 |
|---|---|
| 隐藏主界面 | CI 2.x **不调 `Hide()`**，而是用样式选择器把内容根 `GridRoot.IsVisible` 置 false，窗口本身恒 `IsVisible == true`。只读窗口可见性 → 永远判「主界面可见」。判定必须是「窗口 → 内容根 → 目标可见性」三级探测 |
| 硬 Hide 主窗 | CI 2.x 自己从不 Hide 主窗，硬 Hide 会搞乱宿主的可见性绑定与置底逻辑。控制面板的「显示/隐藏主界面」改为**翻转 CI 的设置项**（宿主右键菜单同款路径） |
| 上课判定 | 用 `CurrentState == OnClass`，不要用 TimeType——CI 空项 TimeType 的默认值恰为「上课」 |
| 课表索引 | `ClassInfo.Index` 是 **0-based**，按 1-based 匹配会让第一节科目消失、整表错一位 |
| 放学判定 | CI 只在当前时刻落在「放学」类型时间项区间内才报放学；档案里没有放学项就永远切不到明天课表 → 补「最后一节下课即视为放学」兜底 |
| 触摸键盘 | CI 2.1.0 在 Desktop 启动时注册进程级 `OSKIntegration`，TabTip 弹出时给**所有 TopLevel 窗口**套 `TranslateTransform`（平移内容视觉树而非窗口），还原分支被「焦点必须是 TextBox」的前置检查拦截 → 平移永久残留。`OskShiftGuard` 订阅 `RenderTransform` 变化，任何非空写入立即清零；挂到 PocketWindow / OOBE / 窗口设置三个窗口 |
| 托盘 | 入口注册进 CI 托盘「更多选项」（`ITaskBarIconService.MoreOptionsMenuItems`），不自建独立托盘图标 |

### 3.4 拖动

- 基准用「指针屏幕像素 − 按下偏移」，**不要用窗口内坐标**（会正反馈振荡，表现为拖动时图标来回跳）；
- 位置走渲染帧同步提交（acrylic 背景下否则背景错位抖动）；
- 拖动期抑制置底校正与归位计时器；Stopwatch 节流兜底；
- 展开态标题栏左侧约 1/3~1/2 宽是拖动热区——否则窗口卡在屏幕边缘时拖不出来。

### 3.5 其他

- **Canvas 子元素的 `Bounds.X/Y` 恒为 (0,0)**，不能作插值基准（幕布收起图标乱跑 / 出界的根因），改自维护当前值；
- 通知发送失败若永久锁死本次运行 → 改 30 秒冷却重试 + 设置重载时重置；
- `verification/**` 必须排除出主工程（测试工程 obj 的 AssemblyInfo 会被 glob 进主程序集 → CS0579）；
- 窗口设置「置底」文案是「贴在主窗口后方，不遮挡课件」——该层级始终是窗口层，**从不写入桌面壁纸层**。

---

## 4. AIIsland 集成

### 4.1 两层 API

| 层 | 契约 | 性质 | CSP 已用 |
|---|---|---|---|
| 公开层 | `IAIIslandApi` | 只借模型能力：**不建会话、不写历史、不占岛上状态**，除首次授权框外 AIIsland 界面上无痕迹 | `ChatAsync`、`ChatStreamAsync`、`ChatWithImageAsync`、`SupportsVision` |
| 增强层 | `IAIIslandEnhancedApi`（**internal**） | 真执行：任务进岛上助手**当前会话**跑一轮并落盘 | `RunAgentAsync`、`RecognizeSpeechAsync` |

**版本门槛**：`1.9.0.0+` 基础问答 → `2.0.0.0+` PockAi 门槛（隐藏卡可启用）→ `2.1.0-alpha.10+` 增强接口（Agent / 语音）。缺接口时给出明确提示，**普通问答不受影响**。

### 4.2 反射桥模式（绕 internal）

CSP 不在 AIIsland 的 `InternalsVisibleTo` 列表里，因此零编译依赖、全反射：

```
assembly.GetType("…契约类型")
  → IServiceProvider.GetService(Type)        // 非泛型重载
  → 反射调用方法
```

进度回调 `Action<AIIslandAgentUpdate>` / `Action<AIIslandSpeechProgress>` 的泛型参数同样是内部类型 → 用**泛型工厂** `CreateXxxCallbackCore<T>` 在运行时构造 `Action<T>` 适配委托。`EnhancedApiAvailable` 随版本检测一起探测。

### 4.3 Agent 的真实语义（容易误解，务必读源码确认）

- `RunAgentAsync` → `ConfirmAgentAsync`（授权框）→ `assistant.SubmitExternalAsync(sessions.Current.Id, …)` → `RunTurnAsync`（append Turn + `PersistAsync`）。**不是无头调用，只是不主动弹窗**；
- 会**污染用户的当前会话**：首轮会把会话标题改成任务前 24 字；会话满 100 轮直接拒绝；接口**没有 sessionId 参数**，无法指定「PockAi 专用会话」；
- **独占**：岛上正在跑任务时返回 `Busy`；同一时刻只允许一个外部任务；
- **上下文继承岛上会话历史** → 与 PockAi 普通模式的 `_chatHistory`（最近 12 条）是**两套记忆**，来回切换会互相失忆；
- **审批**：`WaitingForApproval` 走 `approval_pending`，`ApprovalSource = ApiDialog / Assistant`；AIIsland **没有代答口**，同意 / 拒绝只能在它自己的 UI 完成；`approval_pending` 只透传 `Title`，Detail / Path / BeforeText / AfterText 全留在内部 → 卡片只能显示「写入文件」这种标题，详情必须去岛上助手看；
- **无 AskUser**：事件枚举只有 8 种（AnswerSnapshot / ToolStarted / ToolFinished / ReasoningDelta / WaitingForApproval / ApprovalResolved / RuntimeSetup / ContextUpdate），工具表里没有提问工具，公开层 `AIIslandChatOptions` 也没有 tools 参数。**qbw101 已确认（2026-12-13）**：考虑过但因安全风险有意不开放——见 §9 待办 5；
- 授权**按插件记**：公开层点过「永久允许」，Agent 调用不再弹授权框；但工具审批仍按助手设置每次确认。

### 4.4 语音

`RecognizeSpeechAsync` 要求 **16 kHz / 16 位 / 单声道 WAV，0.25~60 秒**；复用 AIIsland 的 SenseVoice / Whisper 本地模型，**不需要 API Key**。CSP 侧 `WavRecorder` 用 Win32 waveIn 采集（44 字节 WAV 头，60 秒上限 1,920,000 字节）；岛上正在录音 / 识别时返回 `Busy`；非 Windows 宿主降级为「不支持录音」，不抛异常。

### 4.5 公开层流式的限制

`ChatStreamAsync` 只收 **system + 单条 user**，**不带历史** → 任何需要续接的流程都必须自己拼**自包含**消息（AskUser 的续接就是这么做的）。

### 4.6 闲置能力（下版可排）

`ParseReminderAsync`、`ChatWithImageStreamAsync`、`AIIslandChatOptions`（temperature / deepThinking / thinkingEffort / maxTokens / webSearch / bypassCache）。

---

## 5. PockAi 卡（0.11.0.0 ~ 0.11.0.3）

### 5.1 PockAiGate 四态

三条件：**版本 ≥ 2.0.0.0** + **设置开关开** + **数据源 = 直连 AIIsland API**。

| 满足情况 | 表现 |
|---|---|
| 版本不足或开关关 | 卡片菜单里**只有**传统「AI 问答」，PockAi 完全隐藏 |
| 版本 + 开关满足，数据源不对 | 菜单可见但**锁定不可选**，提示切数据源（`LockedHint` 仅在锁定态返回） |
| 三条件全满 | **替换**传统 AI 卡 |

### 5.2 窗口放大

- **比例制**（不是固定尺寸）：宽高各乘 `Ai.PockAi.ExpandScale`（默认 1.5，范围 1.2~2.5），并钳制在屏幕工作区内；
- 动画：`SpringMotion.Ease`（ease-out-back，过冲 < 1.12）→ 内容淡出 → 窗口缩放（**右缘保持** `ApplySizeKeepingRightEdge`）→ 内容淡入；
- **切到其他卡片自动还原**；放大态是临时尺寸，**绝不写进配置**（`_cardScaled` / `_springAnimating` 拦截 `SaveBounds`）。

### 5.3 AskUser（澄清型，0.11.0.3 自研）

协议（追加到 system prompt 末尾，不覆盖用户原文）：

```
<ask>{"question":"…","action":"…","options":["…","…"]}</ask>
```

`AiAskParser` 解析规则：
- 显示前**剥离** `<ask>` 块，半截 JSON 不闪进气泡；未闭合时先扣住标签后的内容；
- 块闭合后才解析；坏 JSON → 降级为普通正文、**不弹选项**；只有问题没有选项 → 不弹选择题（留给输入框）；
- **只解析 `Content`，不解析 `Reasoning`**（深度思考里的「A/B/C」会误触发）；
- 结束时仍未闭合 → 按正文处理，不吞模型那半段回答；
- 兼容 ```json 代码块包裹与裸标签；选项 > 4 截断、每项 > 40 字缩略。

点选后把「原始请求 + AI 的提问 + 用户选择」拼成**自包含**消息发回（因为公开层不带历史）。用户气泡只显示选项本身。

**UI 原则**：覆盖层只显示人话——问题 + 选项 + 一句「选完后：…」。**原始 JSON / 代码一律不进 UI**（普通问答没有待执行的工具，JSON 只是传输协议；覆盖层只有 200 多像素宽，长代码会撑爆）。

**Agent 模式不要做假 AskUser**：任务返回 `Completed` 时已经真的结束、会话已落盘，此时弹选项会让用户误以为任务在继续。要追问只能把回答当**新一轮任务**发回。

### 5.4 其他

- 拖拽：文本类（≤256KB）直接读入输入框；图片（≤20MB）作为附件；Agent 模式改为**按绝对路径投递**（最多 5 个）；
- 截屏：`CaptureScreen` 拆到 `[SupportedOSPlatform("windows")]` 独立方法——`OperatingSystem.IsWindows()` 守卫**挡不住 JIT 类型解析**（方法体编译时即抛 `FileNotFoundException`），非 Windows 会崩进程；
- Agent 进度：工具行按 `ToolCallId` 配对（⚙ → ✓ / ✕ / ✗）；`SavedFiles` 渲染成可点按钮；失败状态翻译成可读提示；
- 字号全部走窗口级 `DynamicResource SidebarFont*`（`PocketWindow.axaml:22-29`）——**唯二例外**：`AiMarkdown.cs:120` 代码块硬编码 11、气泡 `MaxWidth = 320` 硬编码。

---

## 6. 验证体系

| 套件 | 位置 | 跑法 | 说明 |
|---|---|---|---|
| 逻辑回归（**必跑**） | `verification/pockettest` | `bash verification/pockettest/run.sh` | 纯函数：SwipeMotion / CollapsedDragGesture / PocketGeometry / 课表与提醒判定等，128 项 |
| 无头渲染（**可选增强验证**） | `verification/headless` | `bash verification/headless/run.sh [输出目录]` | 真实实例化 PockAiCard（Avalonia Headless + Skia），验证 XAML 加载、布局、门槛矩阵、放大 / AskUser / 思考气泡 / 拖拽遮罩 / PIN 锁，并输出截图（默认 `/workspace/PockAi渲染预览`），126 项 |
| 主工程编译 | — | `dotnet build -c Release --nologo` | — |

> **无头渲染是可选的增强验证，不是必过关卡。**
> 它的价值在于：没有实机时也能提前抓到布局 / 状态机问题（历史上抓到过「截屏在非 Windows 崩进程」「PockAi 可用时仍提示切数据源」两个真 bug）。
> 但它有成本——环境要单独搭、覆盖不到窗口几何类问题、小改动收益有限。**跑不跑按改动性质决定**：动了 PockAi 卡 UI / 状态机 / 门槛逻辑值得跑；只改文案、设置项之类的边角可以不跑。**每次必跑的只有逻辑回归（`pockettest`）和主工程编译。**

**无头渲染要点（真要跑时再翻）**：
- 配置：`.UseHeadless()` + `.UseSkia()` + `AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }`（注意类型名是 `AvaloniaHeadlessPlatformOptions`，不是 `HeadlessPlatformOptions`）；
- 截图前调 `AvaloniaHeadlessPlatform.ForceRenderTimerTick()` 强制推帧，否则会截到旧帧；
- 主题资源需手工注入（无头环境没有宿主主题）；
- PNG 输出直接 `frame.Save(fs)`（没有 `PngEncoder` 这个类型）；
- `DragEventArgs` 真实签名是 5 参数 `(routedEvent, IDataObject, Interactive, Point, KeyModifiers)`；
- 反射调私有方法要带 `BindingFlags.Public`，否则漏掉 public 成员。

**测不出来的东西**：窗口位置 / 尺寸 / DPI 换算 / Z 序 / 触摸键盘——这类只能实机验证（`PocketGeometry` 文件头已写明）。

---

## 7. 构建与打包

```bash
# 安装包（.cipx）
bash package.sh                 # 正式包：默认不带 README
WITH_README=1 bash package.sh   # 开发版交付：带修改后的 README

# 源码包排除规则（踩过坑：曾把 core.* 崩溃转储和 verification/headless/bin 打进去 → 700MB）
zip -q -r <name>-source.zip . \
  -x 'bin/*' -x 'obj/*' -x '*/bin/*' -x '*/obj/*' \
  -x 'verification/headless/bin/*' -x '.git/*' -x 'core.*' \
  -x '*.cipx' -x '*.zip' -x 'preview.png'
```

安装包体积参考：0.11.0.3-dev1 = 315 KB（`docs/` 与 `.git/` 早已排除，27M → ~480K 是 0.10.6 的事）。

**交付惯例**：产物复制为 `ClassSidePocket-<版本>.cipx` 放 `/workspace`，附 MD5；核对 `unzip -p … manifest.yml | grep '^version:'`。

---

## 8. 协作约定（用户偏好）

| 项 | 约定 |
|---|---|
| 版本号 | `0.11.0.x-devN`（开发版**必须带 dev 后缀**，如 `0.11.0.2-dev1`）；dev 版**不发布** |
| 每次改动 | 同步三处：`manifest.yml` 版本、`CHANGELOG.md` 条目、`README.md`「版本迭代」表 |
| 需求修正 | 用户会多轮修正细节，**按修正后的口径执行**（例：放大改比例制、隐藏卡三条件、版本号带 dev1） |
| 验证 | 逻辑回归 + 主工程编译**必跑**；**无头渲染为可选增强验证**（按改动性质决定，见 §6）；涉及窗口几何必须给实机验证清单 |
| 语言 | 简体中文 |
| Git | **不主动 commit / push**，等用户明确要求 |

---

## 9. 待办（猫的清单）

1. ~~5 个已定位 bug~~ **已全部收口（2026-12-26，0.12.0.2）**：课表尺寸污染（`BoundsTarget.Timetable`）、收起位置恢复（不短路 + 屏幕变化重校 + 退出补采集）、收起大小自适应（`-1` 哨兵 + 迁移 v11）、AI 字号缩放（`AiConfig.FontScale` + 卡片级 `AiFont()` + 设置页滑条）；输入框换行早被 PR #1 修复 → 详见 [`docs/BUGS-2026-12-12.md`](docs/BUGS-2026-12-12.md)；
2. **PockAi 形象系统一期**（已出蓝图）：`.pocket`（改后缀的 ZIP，只读）加载器 + Skia 序列帧播放器 + 9 态联动（idle / thinking / speaking / ask / listening / working / happy / sad / curious）+ 内置默认形象 + 设置里「形象」选择器。**明确不走 Live2D**（原生库 + 商用许可 + 常驻内存）。二期拆层（耳/眼/屏脸独立层）、三期屏脸随流式节奏闪动；
3. **实机验证 alpha.12**：Agent 任务、语音转写、审批引导、AskUser 协议服从度（不同模型差异大，不遵守时只会退化成普通回答）；
4. ~~代码未提交~~ **已完成（2026-12-13）**：0.11.0.x 全部推送远程，PR #1 已合并；
5. **AskUser 接口已结案（2026-12-13）**：qbw101 答复考虑过但因安全风险不开放——插件若能接收提问即可代答审批，「人在环上」的审批前提会被打破（配套防线：审批事件对插件只读、`ApprovalSource` 枚举无第三方、凭据输入不透传）。**自研 `<ask>` 文本协议（§5.3）即最终方案，不再等接口**；Agent 追问维持「新一轮任务」；
6. 可排下版：闲置 API（`ParseReminderAsync` / `ChatWithImageStreamAsync` / `AIIslandChatOptions`）。
7. **2026-12-26 · 五问题（BUGS-2026-12-26）：①~④ 已修复（0.12.0.2），⑤ 待实施**——①重启跳 (0,0)：multi 模式补齐 SaveGate / 无交集拒写 / 污染档判废 / 启动校正（红线 §2⑧）；②收边点击唤醒：新增 `WakeFromDock` + 本节课豁免，收边与隐藏两路都覆盖（红线 §2⑪）；③思考乱码：新增 `AiStreamAccumulator`，sink 恒为全量（红线 §2⑨）；④直连无上下文：`FoldHistoryForSingleTurn` 折叠历史（红线 §2⑩）。⑤窗口模式六缩小态：目标形态「一主多副 + 加号新建、副窗无收起态、关闭即消失」已确认，单独开版做。**详见 [`docs/BUGS-2026-12-26.md`](docs/BUGS-2026-12-26.md)（含实施记录）**；
8. **0.12.0.2 实机验证清单**（无头测不出窗口几何，装机后逐项过）：位置记忆（普通启动 / 宿主重启 / 改分辨率后重启，multi 与普通模式各测）、收边点击唤醒与下节课复位、上课隐藏时托盘唤醒、收起图标大小在 4K 一体机上的观感、AI 字号滑条与 PockAi 放大态、思考过程打字机效果、直连模式连续追问的记忆。

9. **2026-12-27 · 0.12.0.3 小尾巴修复轮（已完工）**：①AI 字号滑条纳入设置审计（77→78 字段，新旧两种布局 × 三种宽度全过），读数与写回统一 `Round(2)` 消除浮点尾差，审计比对加 double 容差；②PIN「解锁」按钮补 `pill primary`——根因比预想深一层：**pill 样式定义在 `PocketWindow` 的 `Window.Styles`，卡片级渲染（无头验证 / 非窗口宿主）拿不到**，主按钮退化成深底深字，已在 `PockAiCard.axaml` 自带一份一致定义（⚠️ 改窗口 pill 样式须同步）；③位置防线抽纯函数 `Shell/Position/CardPlacementGuard.cs`，`pockettest` 新增 14 项锁住落盘闸门与存档判废（回归 144→158）；④核实「把缩小后的悬浮窗图标改回原来的」这条老待办——新旧工程 `CollapsedGlyph` 的 `Data` 完全一致，**该待办已事实结案，无需处理**。
10. **2026-12-27 · 侧边栏重构蓝图（只画图未动手）**→ [`docs/SIDEBAR-重构蓝图.md`](docs/SIDEBAR-重构蓝图.md)。现状：侧边栏不是独立模式类，是 `NormalStackMode(sidebar:true)` 变体 + `LayoutSidebar`/`SlideSidebar` 一层外壳；已与上课收边隔离（`DockToEdge` 开头 `if (Sidebar) return`）。七个问题：**S1 显示策略不认识侧边栏（上课隐藏会把整窗连把手一起藏掉）**、S2 把手与收边共用 `DockHandleBar`、S3 自动收回条件粗糙（850ms 固定、未覆盖拖动/审批/流式）、S4 单卡限制、S5 宽度两套上限且无拖拽、S6 几何每次重算无存档、S7 零行为测试。分五阶段（S1 止血隔离 → S2 状态机 → S5 测试网 → S3 体验 → S4 多卡），蓝图末尾列了 5 个待用户确认的问题。

> （尾巴卷好）以上。本猫继续待命，新踩到的坑会接着记进来。
