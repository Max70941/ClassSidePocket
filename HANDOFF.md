# ClassSidePocket 开发交接（HANDOFF）· PockAi 猫的小本本

> 面向「下一次接手本项目的人 / 会话」。代码注释里的「红线（HANDOFF §2①）」等引用**指向本文档**。
> 写于 2026-12-12；最近更新 **2027-01-01**，对应版本 **0.12.0.8**（本地构建，未发布）。
>
> （耳朵竖起来）这本小本本是 PockAi 猫自己记的交接笔记：技术内容照常写，偶尔夹两句猫话，不碍事。
> **维护约定**：每次改动都在 §10「追加式开发日志」**末尾按日期追加一条**（像 `git log`，旧条目不动），同时在 §9 待办和 §0 现状速览里同步当前数字。

## 0. 现状速览

| 项 | 值 |
|---|---|
| 当前版本 | **0.12.0.8**（`manifest.yml`，可拖动 / 可缩放桌面卡片面板 + 独立侧边栏；已发布 GitHub 预发行 `v0.12.0.8`）；适配 ClassIsland 2.1.0+ / PluginSdk 2.1.0 |
| 这一版图什么 | 0.12.0.4 侧边栏独立成板块（自己的窗口 / 层级 / 上课行为）→ 0.12.0.5 侧边栏专属设置页 + 启动台 → 0.12.0.6 OOBE 重写 + 值日生卡（对接 DutyIsland）+ 侧边栏弹簧动画与独立外观 → 0.12.0.7 五问题修复（梯形把手双击呼出 / 默认置底 / 消频闪 / 启动 (0,0) / 编辑模式四圆钮缩放）→ 0.12.0.8 bug 检索修复（负坐标副屏位置记忆、空工作区不钳制、编辑缩放不被保存打断、托盘显示不拉侧边栏、主窗补建） |
| Git | 最新预发行 Release 为 `v0.12.0.8`（tag 指向 commit `0a4bd82`，main 已同步 0.12.0.1~0.12.0.8 全部源码）；上一版 `v0.11.0.3-dev1` |
| 验证状态 | 逻辑回归 **263/263** 通过（**必跑**）；无头卡片套件 **`--cards` 全程通过**（0.12.0.8 修掉过时断言后重新跑完）；设置页审计 **主设置 79 字段（modern + classic）+ 侧边栏设置页 19 字段**；专项分支 `--duty`（值日生三形态）/ `--edit`（编辑模式 on/off）/ `--oobe`（8 页）/ `--sidebar`（梯形把手 18 DIP 等）均通过；**窗口几何 / 层级 / 侧边栏呼出 / 负坐标副屏仍需实机复验** |
| 待办 | 窗口模式重构「一主多副」（Bug5）→ [`docs/BUGS-2026-12-26.md`](docs/BUGS-2026-12-26.md)；PockAi 形象系统一期；侧边栏实施记录 / 待实机清单见 [`docs/SIDEBAR-重构蓝图.md`](docs/SIDEBAR-重构蓝图.md) §八~§十一；0.12.0.7 实机复验（见 §9） |

---

## 1. 架构地图

```
PocketPlugin.cs            插件入口：设置加载/迁移、OOBE、托盘、两个外壳（主窗 / 侧边栏）对账、退出落盘
Views/
  PocketWindow.*.cs        主窗口，按职责拆 partial：.axaml.cs 主干 / .Collapse 收起态 /
                           .Dock 上课收边 / .Ticker 秒针 / .Appearance 外观 / .Layouts 多窗口与布局
  SidebarWindow.*          独立侧边栏窗口（0.12.0.4 起不再走 PocketWindow 变体）：梯形把手 + 卡片槽位 + 控制台/启动台
  OobeWindow.*             首次启动引导（0.12.0.6 重写：840×600 无边框亚克力 + 顶部可点标签 + 底部动作栏）
  MotionStyles.axaml       动效时长 83 / 167 / 250 / 333 ms 与 Entrance / Reposition 曲线
  UiIcons.cs               侧边栏 / OOBE / 设置页统一 Material 风格图标（24×24 实心路径）
  Settings/                插件设置页（主设置 / 卡片 / 侧边栏三个页面）+ 窗口设置独立弹窗（含小幕布预览）
Oobe/                      OobeProfile.cs 三档预设（轻量 / 标准 / 完整）
Shell/
  Position/                位置与尺寸中枢：PositionStore（恢复/保存/磁吸/钳制）、SaveGate（启动稳定期）、
                           BoundsTarget（写哪组尺寸）、CardPlacementGuard（多窗口防线纯函数）、IDockController
  Geometry/PocketGeometry  纯函数几何：DIP↔像素、贴右缘、钳制、收边位、置底 Z 序判定
  Drag/                    DragService（手势）+ DragPositionPacer（渲染帧节拍）
  Layer/                   DesktopLayer（Win32 Z 序）、LayerService、DesktopAcrylic（磨砂分级）、
                           CursorProbe（指针是否碰右缘）、OskShiftGuard（触摸键盘平移免疫）
  DisplayPolicy/           显示策略三态（常显 / 跟随主界面 / 自定义上课行为）
  Sidebar/                 侧边栏：SidebarPolicy（Hidden / Handle / Open 状态机 + 几何常量）、
                           SidebarOptions（共存对账 / 旧模式迁移 / 夹取 / 恢复默认）、
                           SidebarLayer（桌面层 + 临时置顶）、SidebarSpring（欠阻尼弹簧解析解）
  Sheet/                   卡片内设置弹层服务
  Bridge/HostBridge        与 ClassIsland 宿主的桥接
Cards/                     7 张卡：Time / Shortcuts / Panel / AiCard / PockAiCard / Notices / Timetable / Duty（值日生）
Services/Ai/               AI 全家：AiService、AiIslandBridge（反射桥）、PockAiGate、AiAskParser、
                           AiMarkdown、AiSettingsSheet、AiStreamAccumulator、WavRecorder、AiGuard、两个 UnlockSession
Services/Duty/             DutyIslandBridge（纯反射只读 DutyIsland 值日表，零编译依赖）
Services/Appearance/       外观相关服务
Services/Weather / Settings / Shortcuts / Notifications / Tray
PresentationModes/         呈现模式：NormalStack（完整）、SwipeCards（卡包）、MultiWindow（多窗口）+
                           纯函数动画：SwipeMotion / SpringMotion / PocketMotion / FlyoutMotion / CheckGlyphMotion
Models/ · Migrations/      配置模型（含 SidebarSettings / DutySettings / AppearanceSettings / TypographySettings）
                           与版本迁移（v1→v11）
Messaging/                 PocketBus 消息总线
verification/              pockettest（纯函数逻辑回归）+ headless（无头渲染 + 截图：--cards / --audit / --duty /
                           --edit / --oobe / --sidebar）
docs/                      BUGS-2026-12-12 / BUGS-2026-12-26 / SIDEBAR-重构蓝图 / SettingsAudit（内部文档，不进发布包）
```

**分层原则**：判定逻辑尽量沉到纯函数（`PocketGeometry` / `SwipeMotion` / `SpringMotion` / `SidebarSpring` / `SidebarPolicy` / `SidebarOptions` / `CardPlacementGuard` / `TimetableDataBuilder` / `NoticeReminderEvaluator` / `AiAskParser`），不读 this、不碰控件、不看时钟——这样才能被逻辑回归稳定覆盖（无头渲染则属于可选增强验证）。视图只做装配。
**外壳口径（0.12.0.5 起）**：侧边栏不是「呈现模式」，是独立外壳；`SidebarOptions.ResolveShells` 决定主窗（普通 / 卡包）与侧边栏可同时开，窗口模式（多窗口）独占、开它会关掉侧边栏；旧「侧边栏模式」由 `SidebarOptions.MigrateMode` 迁成「普通模式 + 侧边栏开关」。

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
| §2⑫ | 侧边栏收回态只认 **18 DIP 梯形把手 + 双击呼出**，**不要恢复「鼠标碰右缘/悬停自动展开」**——那条路径与 Win10 通知中心右缘手势抢触发（0.12.0.7 已删）。单击只拦截不呼出；把手态置顶常显，展开后按层级沉回 | `SidebarPolicy.HandleWidth` / `SidebarWindow.axaml.cs` |
| §2⑬ | 层级**默认置底**（`PocketSettings.Layer = 2`）；「跟随主窗口」拿不到宿主层级时**兜底置底**（不是置顶）。班机大屏上置顶会压住课件 / 主界面 | `PocketSettings` / `LayerService.ResolveLayer` |
| §2⑭ | 时间卡布局有**参数签名缓存**：只在 `showCalendar / canFitMonth / full / space` 变化时重排；秒针跳只改文本。去掉缓存 → 每秒重设显隐与日历行高，叠加透明磨砂重采样 = 侧边栏频闪 | `TimeCard.UpdateLayoutMode` |
| §2⑮ | `ClampToScreen` 遇到工作区宽 / 高 ≤ 0 **不钳制**（原样返回）；`PositionStore.WorkingArea` 同步兜底。否则屏幕枚举异常时窗口被压到 (0,0) 并落盘污染存档 | `PocketGeometry` / `PositionStore` |
| §2⑯ | 主窗口**不做边缘拖拽缩放**（透明边缘手柄已删）；缩放只在**编辑模式**：标题栏 `EditModeButton` 切 `_editMode`，展开态才显示四边圆钮（North / South / West / East），收起时强制退出编辑模式 | `PocketWindow.axaml(.cs)` / `Collapse.cs` |
| §2⑰ | OOBE 所有选择先落**草稿**，点「完成」才 `CompleteOobe()` 统一写盘——中途关闭不污染设置。三档预设（轻量 / 标准 / 完整）仍可逐项细化 | `OobeWindow.axaml.cs` / `OobeProfiles` |
| §2⑱ | 侧边栏是**独立外壳**不是呈现模式：`SidebarOptions.ResolveShells` 负责主窗（普通/卡包）与侧边栏共存对账，**窗口模式（多窗口）独占**并自动关侧边栏；旧 `sidebar` 模式经 `MigrateMode` 迁成「普通模式 + 侧边栏开关」 | `Shell/Sidebar/SidebarOptions.cs` / `PocketPlugin` |
| §2⑲ | 侧边栏 / 卡片弹簧是**解析解**（3.2 Hz、阻尼 0.72、约 3% 过冲），帧率无关；动画期间不显示内容，只动宽度 / 空壳高度，到位后重载。**动画状态必须挂窗口级**（`_slotAnims` + 独立定时器 `_slotMotion`），槽位重建后按经过时间 `ResumeSlotAnims()` 续上——放槽位对象上会被重建清掉，表现为「只动一帧就停」 | `SidebarSpring` / `SidebarWindow` |
| §2⑳ | **卡片级渲染拿不到 `PocketWindow` 窗口级样式**（PIN 解锁 / 无头验证等场景）：`pill primary` 在 `PockAiCard.axaml` 自带一份一致定义。改窗口里的 pill 样式时必须同步卡片内那份 | `PockAiCard.axaml` / `PocketWindow.axaml` |
| §2㉑ | DutyIsland **反射桥只读**：零编译依赖、运行时探测安装 / 启用；明天预览按 DutyIsland 轮换规则**只推演不回写**；卡片每秒重读快照、**内容变了才重建界面**；未安装 / 未启用给空态 + 「打开 DutyIsland 设置」，不报错不刷屏 | `Services/Duty/DutyIslandBridge.cs` / `DutyCard.axaml.cs` |
| §2㉒ | **位置存档不能用坐标值当哨兵**（0.12.0.8）：`Left/Top` 的 `-1` 曾表示「未保存」，把左侧 / 上方副屏的负坐标全判废；现行口径是独立标记 `HasSavedPosition`（v12 迁移：旧档按 `Left>=0 && Top>=0` 置值）。判「有无存档」看标记，判「是否有效」看是否落在任一屏幕工作区；多窗口 `CardPlacementGuard` 同样不按负坐标判废 | `PocketSettings` / `PositionStore` / `CardPlacementGuard` |
| §2㉓ | **工作区拿不到（宽 / 高为 0）时各摆位函数必须原样返回**：`ClampToScreen`、`SnapRight`、`DockPosition` 已保护，`WorkingArea()` 不再兜底 1920×1040（兜底会把 2560 屏上的窗口钳回左边）；需要画布的纯布局（多窗口网格 `RestoreCardPlacement`、收起图标 `CollapsedSize`）在各自调用处单独兜底。编辑模式圆钮缩放（`BeginResizeDrag`，Win32 模态循环）期间 `_resizing` 压住保存 / 钳制，松手统一 `SaveBounds(force:true)` | `PocketGeometry` / `PositionStore` / `PocketWindow.axaml.cs` |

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
- **预览 / 断言用无头渲染**（`--oobe` / `--duty` / `--edit` / `--sidebar`）生成的图不进发布包；渲染前先重建主工程 DLL（headless 引用编译产物，改过 XAML 不重建会渲染旧界面）。

### 3.6 侧边栏重构（0.12.0.4 ~ 0.12.0.7）

**0.12.0.4 · 独立成板块**：不再是 `NormalStackMode(sidebar:true)` 变体，而是独立窗口 `SidebarWindow`，有自己的状态机 / 层级 / 上课行为。

- **状态机** `SidebarPolicy`：`SidebarState` = Hidden / Handle / Open，所有入口只改状态，几何由 `Layout()` 统一摆。
- **几何（纯函数）**：`HandleWidth = 18`（DIP）、`MinWidth 240 / MaxWidth 720`、`MinHeight 260`、上下留白 8、宽度夹取上限同时受屏幕可用宽度约束；`Width = Round(18 + (full − 18) × amount)`；位置永远贴工作区右缘 `(area.Right − Width×scale, area.Y + 8×scale)`；**位置不存档**，每次按工作区实时算。
- **层级 A（桌面层）**：`SidebarLayer` 贴主窗口正后方 + `DesktopLayer.SetTopmost` 临时浮起；「壁纸层」只留设置位（`SidebarSettings.LayerMode`），运行时按桌面层处理；`CursorProbe` 读指针是否碰右缘（阈值 24 物理像素）。
- **上课行为**：读 `SidebarSettings.ClassBehavior`（0 保持把手 / 1 完全隐藏 / 2 不受影响，默认 0 保持把手），与主窗口的 `DisplayMode` / `ClassBehavior` 互不影响；`DisplayPolicyService` 新增可选 `policy` 覆盖参数。
- **多卡 + 表头**：盒子内纵向堆叠卡片槽位，`ResolveCards` / `ResolveExpanded` 决定顺序与展开；每张卡表头一行（左名字，右：折叠 / 切换卡片 / 拿掉 X）。「拿掉」= 从侧边栏移除并记住（`RemovedCards`），其它模式不受影响；控制台可加回 / 恢复默认布局（`ResetLayout`）。
- **控制台**：启动程序（与「快捷方式」卡共用 `Settings.Shortcuts`）、管理卡片、恢复默认布局、退出侧边栏模式。

**0.12.0.5 · 专属设置页 + 启动台**

- 新增「侧边栏设置」页 `PocketSidebarSettingsPage`，注册在 ClassSidePocket 分组下；**未开启侧边栏时只显示提示 + 「立即开启侧边栏」**。
- 设置项：尺寸（宽度 / 撑满或自定义高度 / 上下留白 / 圆角）、层级（桌面层 / 壁纸层预留 / 普通层 / 始终置顶 + 碰右缘浮起）、上课与收回（上课行为 / 自动收回延迟，默认 850ms）、外观（主题 / 不透明度 / 字号缩放）、底部视图与排列、恢复默认（总开关不动）。
- **启动台（简约模式）** `BottomView`：0 控制台 / 1 启动台；`LaunchLayout`：0 大行列表 / 1 图标网格 / 2 胶囊小按钮；工具条（时钟 / 启动项 / 设置 / 收回），右上「…」改排列；启动台**只启动程序**，管理卡片 / 恢复默认只留在控制台。
- 侧边栏从「呈现模式的选项」变成**独立开关**：普通 / 卡包可与侧边栏同时开，窗口模式独占；旧 `sidebar` 模式自动迁移为「普通模式 + 侧边栏开关」，旧「侧边栏宽度」搬进 `SidebarSettings.Width`。

**0.12.0.6 · 弹簧动画 / 图标统一 / 独立外观**

- **弹簧动画**：`SidebarSpring` 用欠阻尼二阶系统**解析解**（3.2 Hz、阻尼 0.72、约 3% 过冲）；每帧从「起点 + 初速度 + 已过时间」直接算位置与速度（不积分、不累积误差、帧率无关）；停稳看位置误差 < 0.002 且速度 < 0.02；显示进度夹 0~1。
- **动画期间不显示内容**：侧边栏整体展开时隐藏标题 / 卡片区 / 底部面板，只动盒子宽度；单张卡片折叠只动一层空壳高度；到位后重载卡片与底部 / 该卡片，数据不过期。
- **不被打断**：卡片动画独立定时器 `_slotMotion` + 窗口级 `_slotAnims`（按卡片 id），槽位重建后 `ResumeSlotAnims()` 按当前经过时间续上（放槽位对象上会被重建清掉 → 「只动一帧就停」）。
- **图标统一** `Views/UiIcons.cs`：24×24 实心 Material 风格路径，侧边栏表头（折叠 / 切换 / 拿掉 X）、收回、控制台、启动台工具条、「…」排列全部 16px 同源；启动项仍走 `ShortcutIconLoader`（系统 / 自定义图标优先，首字色块兜底）。
- **磨砂 / 切角** 与主窗口同一套 `DesktopAcrylic` 分级：读侧边栏自己的 `UseAcrylic`（关时先撤系统材质）→ 设 `TransparencyLevelHint`（亚克力→模糊→透明）→ 按 `ActualTransparencyLevel` 判断合成器是否生效 → 着色厚度按四档反推 + `CornerRadius` 裁切；Windows 11 由 DWM 圆角，Win10 / 其它退回兼容材质或纯色。
- **独立外观**：`SidebarSettings.UseAcrylic / BlurAmount / BackgroundImagePath` 与 `AppearanceSettings` **各存各的**；`SidebarImageHost` + `SidebarImage` 图层按自己的模糊度 `BlurEffect`；设置页「外观」有磨砂开关、模糊滑条、背景图导入 / 示例 / 清除；恢复默认一并还原。

**0.12.0.7 · 五问题修复**

- **梯形把手 + 双击呼出**：`HandleWidth 8 → 18`（`SidebarHandleBar` 贴右缘、`CornerRadius(4,0,0,4)`、强调色）；**双击呼出**、单击只拦截不呼出；**取消「鼠标碰右缘自动展开」路径**（与 Win10 通知中心右缘手势抢触发）；把手态 `Topmost = true` 始终可见，展开后按层级沉回。`pockettest` 的「半展开取中间值」断言随之改 `179`（`Width(340, 0.5)`）。
- **默认置底**：`PocketSettings.Layer` 默认 `3 → 2`（Bottom）；`LayerService.ResolveLayer` 拿不到宿主层级时兜底 Bottom；设置页提示字面同步。
- **消侧边栏频闪**：`TimeCard.UpdateLayoutMode` 加参数签名缓存（`_layoutPrimed`），秒针只改文本。
- **启动 (0,0)**：`ClampToScreen` 遇工作区宽 / 高 ≤ 0 原样返回；`PositionStore.WorkingArea` 加默认兜底。
- **编辑模式四圆钮**：删 8 个透明边缘手柄；标题栏 `EditModeButton`，进入编辑模式后显示 North / South / West / East 四个圆形拖拽钮（复用 `ResizeGrip` 逻辑，只有编辑态 + 展开态才响应）；收起时退出编辑模式（`Collapse.cs`）；展开 / 收起状态改变时 `UpdateEditModeVisual()` 同步。

### 3.7 OOBE 重写（0.12.0.6）

参照 ZongziTEK 黑板贴的**窗口骨架与动画节奏**，视觉、配色、文案全部是 CSP 自己的；不照搬它的 Mica 系统窗与 NavigationView 控件。

- **窗口**：840×600，无边框 + 亚克力 + 8px 圆角；**48px 融合标题栏 + 顶部可点击标签导航 + 72px 底部动作栏**（按钮高 32，左贴 24）；当前页用强调色下划线标记，不硬切可见性。
- **配色**：统一主窗口——深 `#171B21` / 浅 `#FAF9F7`，强调 `#60CDFF` / `#0067C0`。
- **Splash**：单图标三段动画——**浮入（+44px）1s → 停留 2s → 放大 1.16 淡出 0.5s**（Cubic 曲线，点击可跳过），替代旧 Hello 多语言轮播；由 `OobeMotion` 分组驱动。
- **切页**：`PageMotion` 双向滑动（前进旧页左出 / 新页右入，后退相反）；底部「返回 / 继续 / 完成」**250ms 淡入淡出**，「继续」与「完成」错开切换。
- **页面内容**：三档预设（轻量 / 标准 / 完整）+ 逐项细化——呈现形态、卡片勾选（含值日生）、外观、行为、AI 配置（仅勾 AI 卡时出现）、完成页总结；**全部先落草稿，点「完成」才 `CompleteOobe()` 统一写盘**。
- **细节**：欢迎页左下角固定一行 `*你也可以关闭该窗口，在插件设置中找到 OOBE 重新部署。`；第三步在「窗口模式」与「侧边栏」之间加分隔线 + 小标签「可叠加的独立板块」；卡片页改双列、主题卡缩宽，消除滚动条。
- **验证**：`verification/headless/OobePreview.cs` + `Program.cs --oobe`，无头出 8 页截图。
- ⚠️ 遗留：**完整态 OOBE 档位仍把层级设成「置顶」**（玩家常用形态，属既有设计），0.12.0.7 未动；班机若要置底需再改。

### 3.8 值日生卡（0.12.0.6，对接 DutyIsland）

- 新增第 7 张卡 `Cards/DutyCard`，数据来自 `Services/Duty/DutyIslandBridge`（纯反射，零编译依赖，运行时探测安装 / 启用）。
- 读 DutyIsland 当前生效值日表，按值日表模板顺序列 **岗位 → 值日生**；多人同岗用顿号连接；**未排班岗位灰显「未排」**。
- 三种显示模式（`DutySettings`）：**标准**（标题 + 岗位 / 值日生左右两列）、**极简**（每行「岗位 · 值日生」单行）、**完整**（今天 + **明天预览**两块）。
- **明天预览只读推演**：按 DutyIsland 自己的轮换规则（逐日 / 每 N 天、跳周末、未开课日是否轮换）复算明天落到哪一组轮换项，**只读不写回**，不改动 DutyIsland 的轮换状态。
- 卡片自带「设置」按钮与底部状态行（显示当前值日表名）；**每秒重读一次快照，内容变了才重建界面**。
- 未安装 / 未启用时显示空态 + 「打开 DutyIsland 设置」按钮，不报错不刷屏。
- 设置分类「值日生」：功能开关、显示模式、连接状态（已连接 / 未安装 / 未启用）+「重新检测」+「打开 DutyIsland 设置」。
- 已知风险：DutyIsland 若升级改接口，反射会读不到 → 空态兜底；**待实机验证真数据读取**。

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
| 逻辑回归（**必跑**） | `verification/pockettest` | `bash verification/pockettest/run.sh` | 纯函数：SwipeMotion / CollapsedDragGesture / PocketGeometry / SidebarPolicy / SidebarOptions / SidebarSpring / CardPlacementGuard / 课表与提醒判定等，**255 项** |
| 无头卡片套件（**可选增强验证**） | `verification/headless` | `bash verification/headless/run.sh [输出目录]` | 真实实例化卡片（Avalonia Headless + Skia），验证 XAML 加载、布局、门槛矩阵、放大 / AskUser / 思考气泡 / 拖拽遮罩 / PIN 锁，**131 项**（默认输出 `/workspace/PockAi渲染预览`） |
| 无头专项分支（按改动挑） | 同上 | `… --audit`（设置审计）/ `--duty`（值日生三形态）/ `--edit`（编辑模式 on/off）/ `--oobe`（8 页）/ `--sidebar`（侧边栏 + 梯形把手） | 设置审计 **主设置 79 字段（modern + classic）+ 侧边栏 19 项**；截图为无头渲染产物，不进发布包 |
| 主工程编译 | — | `dotnet build -c Release --nologo` | 0 警告 0 错误 |

> **无头渲染是可选的增强验证，不是必过关卡。**
> 它的价值在于：没有实机时也能提前抓到布局 / 状态机问题（历史上抓到过「截屏在非 Windows 崩进程」「PockAi 可用时仍提示切数据源」两个真 bug）。
> 但它有成本——环境要单独搭、覆盖不到窗口几何类问题、小改动收益有限。**跑不跑按改动性质决定**：动了 PockAi 卡 UI / 状态机 / 门槛逻辑值得跑；只改文案、设置项之类的边角可以不跑。**每次必跑的只有逻辑回归（`pockettest`）和主工程编译。**
> `--cards` **默认全量流程**跑到 PockAi「Session metadata」断言会停（既有失败，非回归）；做专项验证时走 `--duty` / `--edit` / `--oobe` / `--sidebar` 分支绕过。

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
bash package.sh                 # 正式包：默认不带 README；会校验 manifest / icon / LICENSE 齐备、无源码残留

# 防泄漏闸门（package.sh:44）：仓库根不得出现 *蓝图* / *计划* / HANDOFF* 文件名，否则直接拒绝打包。
# 打包 0.12.0.6 / 0.12.0.7 时都是把 HANDOFF.md 临时移到 /tmp，打完包再原样放回。
mv HANDOFF.md /tmp/ && bash package.sh && mv /tmp/HANDOFF.md .

# 源码包排除规则（踩过坑：曾把 core.* 崩溃转储和 verification/headless/bin 打进去 → 700MB）
zip -q -r <name>-source.zip . \
  -x 'bin/*' -x 'obj/*' -x '*/bin/*' -x '*/obj/*' \
  -x 'verification/headless/bin/*' -x '.git/*' -x 'core.*' \
  -x '*.cipx' -x '*.zip' -x 'preview.png'
```

安装包体积参考：0.12.0.7 = 473 KB、0.12.0.8 = 464 KB（`docs/` 与 `.git/` 早已排除，27M → ~480K 是 0.10.6 的事）。

**交付惯例**：产物复制为 `ClassSidePocket-<版本>.cipx` 放 `/workspace`，附 MD5；核对 `unzip -p … manifest.yml | grep '^version:'`。
例：0.12.0.7 MD5 = `454eddf75bfac93e95c6ac2e9c7ed7de`；0.12.0.8 MD5 = `b8d17d55a8e31ae4989b5817ad197d77`。

---

## 8. 协作约定（用户偏好）

| 项 | 约定 |
|---|---|
| 版本号 | 当前线 `0.12.0.x`（四段版本号，适配插件市场）；开发版**必须带 dev 后缀**（如 `0.11.0.3-dev1`）、dev 版不发布；0.12.0.2 起本地构建均为无后缀四段号 |
| 每次改动 | 同步四处：`manifest.yml` 版本、`CHANGELOG.md` 条目、`README.md`「版本迭代」表、**`HANDOFF.md` §10 末尾按日期追加一条**（像 `git log`：新条目写在后面，旧条目不覆盖） |
| 小本本 §0 / §9 | 每次改动顺手更新 §0「现状速览」的版本 / 验证数字，和 §9 待办里对应条目的完成状态 |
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
11. **2026-12-27 · 0.12.0.4 侧边栏独立成板块（已落地）**：独立窗口 `SidebarWindow` + `SidebarPolicy` 状态机（Hidden / Handle / Open）+ 独立层级（桌面层 A，壁纸层预留）+ 独立上课行为（保持把手 / 完全隐藏 / 不受影响）+ 多卡槽位 + 控制台。实施记录与有意取舍（未做单击固定、未做边缘拖宽、位置不存档）见蓝图 §八；**待实机验证清单见蓝图 §8.3**。
12. **2026-12-27 · 0.12.0.5 侧边栏专属设置页 + 启动台（已落地）**：`PocketSidebarSettingsPage`、独立开关（可与普通 / 卡包共存，窗口模式独占，旧 `sidebar` 模式自动迁移）、启动台（控制台 / 启动台切换 + 三种排列，启动项共用 `Shortcuts`）。见蓝图 §九；**待实机验证清单见蓝图 §9.4**。
13. **2026-12-27 · 0.12.0.6 侧边栏动画 / 外观 + OOBE 重写 + 值日生卡（已落地）**：`SidebarSpring` 解析解弹簧（动画期间不显示内容、窗口级动画态可续）、`UiIcons` 图标统一、侧边栏独立磨砂 / 背景图；OOBE 840×600 黑板贴骨架重写（Splash 三段 / 标签条 / 双向滑页 / 草稿式提交）；`DutyCard` + `DutyIslandBridge` 反射只读。见蓝图 §十 / §十一、§3.6~§3.8；`--oobe` 8 页、`--duty` 三形态通过。
14. **2027-01-01 · 0.12.0.7 五问题修复（已落地）**：①侧边栏 18 DIP 梯形把手 + 双击呼出（删「碰右缘浮起」与通知中心抢触发的路径）；②默认层级置底 + 跟随主窗口兜底置底；③时间卡布局缓存消频闪；④空工作区不钳制防 (0,0) 落盘；⑤删边缘手柄、编辑模式四圆钮缩放。见 §3.6 末段。**待实机复验**：双击把手呼出 / 与通知中心是否还抢手势 / 层级是否压住课件 / 侧边栏长时间不闪 / 启动位置 / 编辑模式四钮拖拽与收起退出。
15. **GitHub 发布（2027-01-01 完成）**：main 已推 `0a4bd82`（0.12.0.1~0.12.0.8 全部源码），tag `v0.12.0.8`，Release **0.12.0.8（预发行）**附带 `ClassSidePocket-0.12.0.8.cipx`（474,132 字节）；release notes 已汇总自 `v0.11.0.3-dev1` 以来的全部修正与新增。
16. **文档欠账（2027-01-01 结案）**：`CHANGELOG.md` 已拆出 0.12.0.1~0.12.0.8 独立小节（含日期与发行状态）；`README.md` 版本迭代表已补齐 0.12.0.1~0.12.0.8（0.12.0.8 标预发行）。
17. **遗留 / 可选**：完整态 OOBE 档位层级仍为「置顶」（班机要置底需改）；OOBE 可加「班机模式」档（字放大、卡片只读、值日 + 课表 + 通知常驻、关 AI）；值日生卡可自带本地名单以摆脱 DutyIsland 强依赖；`--cards` 默认流程 PockAi「Session metadata」既有断言失败可修。
18. **2027-01-01 · 0.12.0.8 bug 检索修复（已落地）**：①负坐标副屏存档（`HasSavedPosition` + v12 迁移，`PositionStore` 三处判断与设置页坐标读写、`CardPlacementGuard` 同步）；②空工作区不钳制（`WorkingArea()` 返回 default，`SnapRight` / `DockPosition` / `IsDockedPosition` 加保护，多窗口网格与收起图标尺寸单独兜底 1920×1080）；③编辑模式圆钮缩放 `_resizing` 压住保存与钳制，松手 `SaveBounds(force:true)`；④托盘「显示」不展开把手态侧边栏（`SidebarWindow.State`、`ShowSidebar(wakeExisting:false)`）；⑤`ApplyPresentationMode` 在 `wantMain` 且 `_window` 为空时 `ShowPocket()` 补建；⑥`--cards` 过时断言清理（WorkspaceName 跨平台、副窗数量 6、移除旧侧边栏模式段、偏好页改 `SidebarToggle`），默认套件重新全程通过。**待实机复验**：左侧副屏拖窗重启是否原位、编辑圆钮缩放是否被磁吸拽回、托盘显示不弹侧边栏、设置页坐标清空 / 填负值。

> （尾巴卷好）以上。本猫继续待命，新踩到的坑会接着记进来。

---

## 10. 追加式开发日志（像 `git log`，按日期往后追加）

> **规则**：只追加、不改写旧条目。每次改动在末尾写一条 `### YYYY-MM-DD · <版本> <一句话>`，下面列「改了什么 / 为什么 / 验证 / 遗留」。
> 版本号、验证数字、待办状态同步到 §0 / §9。新条目写在最下面（本行下方）。

### 2026-12-26 · 0.12.0.2 修复轮（BUGS-2026-12-26 ①~④ + BUGS-2026-12-12 五项收口）

- **多窗口位置防线**（BUGS-2026-12-26 ①，红线 §2⑧）：`SaveCardPlacement` 接 `CardPlacementGuard`（落盘闸门 / 无交集拒写 / 污染档判废），`SpecialLayout` 不再跳过 `EnsureRestoredPosition` 与启动校正；新增 `BeginPlacementCorrection`（5 秒 × 10 次轻量校正，拖动 / 弹层 / 收边立即停；force 落盘时停校正）。
- **收边 / 隐藏点击唤醒**（②，红线 §2⑪）：新增 `WakeFromDock` + 本节课豁免（`_dockSuppressed` / `_hiddenSuppressed`），点击唤醒与托盘显示后不被 60ms 轮询 / 800ms 计时器立刻收回，上课事件重入时重置。
- **PockAi 思考过程逐字累积**（③，红线 §2⑨）：新增 `AiStreamAccumulator`，sink 恒输出全量文本、气泡只做覆盖显示；每个 answering 清空缓冲导致思考缓冲归零的问题修复。
- **直连 AIIsland 带对话历史**（④，红线 §2⑩）：`FoldHistoryForSingleTurn` 把 `_chatHistory` 折进单条 user（公开层流式不带历史）。
- **课表尺寸污染主尺寸**：`BoundsTarget.Timetable` 单独记账。
- **收起位置恢复**：`Restore` 枚举失败不再短路（退用任一工作区 / 1920×1040 兜底）；新增 `Screens.Changed` 防抖 400ms 重校；退出前强制 `SaveBounds(force: true)`。
- **收起大小自适应**：`CollapsedSize = -1` 表示跟随屏幕分辨率（迁移 v11 把旧默认 62 迁成 -1）。
- **AI 卡字号**：`AiConfig.FontScale`（0.85~1.35）+ 卡片级 `AiFont()` + 设置页滑条；PockAi 放大态再 +10%。
- 验证：编译 0 警告；pockettest 144 项（0.12.0.3 再 +14 → 158）；详见 `docs/BUGS-2026-12-26.md`。
- 遗留：⑤ 窗口模式「一主多副」待开版；实机验证清单见 `docs/BUGS-2026-12-26.md`。

### 2026-12-27 · 0.12.0.3 小尾巴修复轮

- **AI 字号滑条纳入设置审计**：主设置审计 77→78 字段（新旧两种布局 × 三种宽度全过），读数与写回统一 `Round(2)` 消浮点尾差，审计比对加 double 容差。
- **PIN「解锁」按钮 `pill primary`**：根因是 pill 样式定义在 `PocketWindow` 的 `Window.Styles`，卡片级渲染（无头验证 / 非窗口宿主）拿不到 → 主按钮深底深字；`PockAiCard.axaml` 自带一份一致定义（红线 §2⑳）。
- **位置防线抽纯函数**：`Shell/Position/CardPlacementGuard.cs`，`pockettest` +14 项锁住落盘闸门与存档判废（144→158）。
- **`CollapsedGlyph` 待办结案**：新旧工程图标 `Data` 完全一致，无需处理。
- 文档：产出 `docs/SIDEBAR-重构蓝图.md`（只画图未动手，列出 S1~S7 与五阶段）。验证：pockettest 158/158；编译 0 警告。

### 2026-12-27 · 0.12.0.4 侧边栏独立成板块

- **独立窗口 / 状态机**：`SidebarWindow` + `SidebarPolicy`（Hidden / Handle / Open）；几何纯函数在 `SidebarGeometry`（宽度 240~720 夹取同时受屏幕可用宽度约束、最小高 260、上下留白 8、贴工作区右缘、位置不存档）。
- **独立层级与上课行为**：`SidebarLayer` 桌面层 A（贴主窗后方 + `SetTopmost` 临时浮起，`CursorProbe` 判碰右缘，阈值 24 物理像素）；`SidebarSettings.ClassBehavior` 三态（保持把手默认 / 完全隐藏 / 不受影响）；壁纸层只留设置位。
- **多卡槽位 + 表头 + 控制台**：表头（名字 / 折叠 / 切换卡片 / 拿掉 X），`RemovedCards` 记住移除、控制台可加回 / 恢复默认布局；控制台四项（启动程序共用 `Shortcuts` / 管理卡片 / 恢复默认布局 / 退出侧边栏模式）。
- 取舍：未做单击固定、未做边缘拖宽（宽度只走设置页）、位置仍不存档（蓝图 §8.2）。
- 验证：编译 0 警告；pockettest +49 → 207；设置审计 78→81 字段 × 两种布局。待实机清单见蓝图 §8.3。

### 2026-12-27 · 0.12.0.5 侧边栏专属设置页 + 启动台

- **专属设置页** `PocketSidebarSettingsPage`（注册在 ClassSidePocket 分组；未开启时只显示提示 + 「立即开启侧边栏」）；尺寸 / 层级 / 上课与收回 / 外观 / 底部视图与排列 / 恢复默认。
- **独立开关与共存**：`SidebarOptions.ResolveShells` 对账主窗与侧边栏（普通 / 卡包可同时开，窗口模式独占并自动关侧边栏）；旧 `sidebar` 模式经 `MigrateMode` 迁移为「普通模式 + 侧边栏开关」，旧宽度搬进 `SidebarSettings.Width`。
- **启动台**：`BottomView` 0 控制台 / 1 启动台；`LaunchLayout` 0 大行列表 / 1 图标网格 / 2 胶囊按钮；工具条（时钟 / 启动项 / 设置 / 收回），「…」改排列；启动台只启动程序。
- 验证：pockettest +24 → 231/231；设置审计主设置 77 字段 + 侧边栏页 16 字段 × 两种布局；侧边栏无头渲染 8 张（控制台 / 折叠 / 启动台三种排列 / 深色 / 把手 / 完全隐藏）。待实机清单见蓝图 §9.4。

### 2026-12-27 · 0.12.0.6 侧边栏动画与外观 + OOBE 重写 + 值日生卡

- **弹簧动画**（蓝图 §十一）：`SidebarSpring` 解析解（3.2 Hz、阻尼 0.72、欠阻尼滑入）；动画期间不显示内容，只动盒子宽度 / 单卡空壳高度，到位后重载；卡片动画独立定时器 `_slotMotion` + 窗口级 `_slotAnims`，槽位重建 `ResumeSlotAnims()` 续上（红线 §2⑲）。
- **图标统一**：新增 `Views/UiIcons.cs`（24×24 实心 Material 路径，统一 16px）；侧边栏表头 / 收回 / 控制台 / 启动台工具条 / 排列全部同源。
- **独立外观**：`SidebarWindow.ApplyBackdrop()` 与主窗同一套 `DesktopAcrylic` 分级；`SidebarSettings` 自带 `UseAcrylic` / `BlurAmount` / `BackgroundImagePath`（不与卡片共享），`SidebarImageHost` + `SidebarImage` 图层。
- **OOBE 重写**（§3.7）：840×600 无边框亚克力 + 8px 圆角；48px 融合标题栏 + 顶部可点标签 + 72px 动作栏；Splash 单图标 1s 浮入 → 2s 停留 → 0.5s 放大淡出（可跳过）；`PageMotion` 双向滑页；按钮 250ms 淡入淡出；三档预设 + 逐项细化（含值日生卡片勾选），全部先落草稿、完成才写盘；欢迎页左下角重新部署提示；第三步加分隔线 +「可叠加的独立板块」小标签；卡片页双列消滚动；8 页无头渲染 `--oobe`。
- **值日生卡**（§3.8）：`DutyCard` + `Services/Duty/DutyIslandBridge`（纯反射只读）；三种模式（标准 / 极简 / 完整含明天预览）；明天预览只推演不回写；未安装 / 未启用空态；每秒重读快照、变了才重建；设置分类「值日生」+ `Models/DutySettings.cs`；`manifest.yml` 描述改「七张卡片（含值日生）」。
- **打包 / 账目**：`manifest.yml` 补 `repoOwner` / `repoName` / `assetsRoot`；本版 cipx 0.12.0.6 已打出（MD5 `b9fb29744c328bded6912d33ea18bf0d`），GitHub 连接器只读 403 未推（commit `5805768` 在 `/tmp/csp-gh-sync`，发布脚本 `/workspace/publish-0.12.0.6-prerelease.sh`）。
- 验证：编译 0 警告；pockettest +14 弹簧纯函数 → 245/245；侧边栏审计 19 字段 × 两种布局；`--oobe` 8 页、`--duty` 三形态、弹簧动画中途截图通过。

### 2027-01-01 · 0.12.0.7 五问题修复（侧边栏 / 层级 / 频闪 / 启动位置 / 编辑模式缩放）

- **① 侧边栏呼出**：把手由 8 DIP 窄条改 18 DIP **梯形把手**（贴右缘、`CornerRadius(4,0,0,4)`、强调色），**双击呼出**、单击只拦截；取消「鼠标碰右缘自动浮起」与 Win10 通知中心抢触发的路径；把手态 `Topmost = true` 常显，展开后按层级沉回（红线 §2⑫）。
- **② 层级 / 隐藏逻辑**：`PocketSettings.Layer` 默认 `3 → 2`（置底）；`LayerService.ResolveLayer` 拿不到宿主层级兜底置底；设置页层级提示字面同步（红线 §2⑬）。
- **③ 侧边栏每秒频闪**：`TimeCard.UpdateLayoutMode` 加布局缓存（`_layoutPrimed` + 参数签名），参数没变不再重算日历行高 / 显隐，秒针只改文本（红线 §2⑭）。
- **④ 启动后位置 (0,0)**：`PocketGeometry.ClampToScreen` 工作区宽 / 高 ≤ 0 时原样返回不钳制；`PositionStore.WorkingArea()` 加默认兜底（红线 §2⑮）。**针对启动期异常钳制污染；历史存档已污染需手动拖一次。**
- **⑤ 拖边缘缩放**：删除 8 个透明边缘 `ResizeGrip` 手柄；标题栏加「编辑模式」按钮，进入后显示上下左右四圆钮拖拽缩放（仅编辑态 + 展开态响应），收起时退出（红线 §2⑯）。
- **验证**：编译 0 警告 0 错误；pockettest 245 → **255/255**（「半展开取中间值」`Width(340, 0.5)` 期望随 8→18 改为 179）；设置审计 79 字段映射（modern + classic）+ 侧边栏 19 项；OOBE 8 页、值日生三形态、编辑模式 on/off、梯形把手 18 DIP 渲染全部通过；产物 `/workspace/ClassSidePocket-0.12.0.7.cipx`（473 KB，MD5 `454eddf75bfac93e95c6ac2e9c7ed7de`，打包时临时移开 HANDOFF.md 后放回）。
- **遗留**：完整态 OOBE 档位层级仍为「置顶」（班机要置底需另改）；`--cards` 默认流程 PockAi「Session metadata」断言既有失败；0.12.0.2~0.12.0.7 未推 GitHub；README / CHANGELOG 需补 0.12.0.4~0.12.0.7 分节。

### 2027-01-01 · 0.12.0.8 bug 检索修复（负坐标副屏 / 空工作区 / 编辑缩放 / 托盘显示 / 主窗补建）

- **① 负坐标副屏位置记忆**（§3.1 未覆盖）：`PocketSettings` 新增 `HasSavedPosition`（`ConfigVersion` 11→12，迁移按旧口径 `Left>=0 && Top>=0`）；`PositionStore.Restore` / `EnsureRestoredPosition` / `ApplyFromSettings` / `Save` 改看标记；`WindowSettingsWindow` 坐标框空 = 清存档、有值 = 标记有效（单填一框另一框取窗口当前位置）；`CardPlacementGuard.IsArchiveValid` 去掉负坐标判废（仍拦无交集与磁吸 `(0,0)`）（红线 §2㉒）。
- **② 空工作区不钳制**：`PositionStore.WorkingArea()` 拿不到屏幕返回 `default`（不再兜底 1920×1040）；`SnapRight` / `DockPosition` / `IsDockedPosition` 宽高为 0 时原样返回 / 不判命中；`PocketWindow.Layouts.RestoreCardPlacement` 与 `Collapse.CollapsedSize` 单独兜底画布（红线 §2㉓）。
- **③ 编辑模式缩放与保存打架**：`PocketWindow` 新增 `_resizing`——按圆钮后 `BeginResizeDrag`（Win32 模态）期间 `OnResized` / `ScheduleSave` / `OnPositionChanged` 的钳制全部让路，`_settleTimer.Stop()` 后松手 `SaveBounds(force:true)` 统一归位落盘。
- **④ 托盘「显示」不再拉开把手态侧边栏**：`SidebarWindow.State` 暴露状态；`ShowSidebar(wakeExisting:false)`（仅 `ShowPocket` 用）在 `Handle` 态直接 return，`Hidden` 才唤醒；模式切换仍 `Wake()`。
- **⑤ 主窗口补建**：`ApplyPresentationMode` 的 `wantMain` 分支在 `_window is null`（主窗已关、侧边栏还开着）时调用 `ShowPocket()`。
- **⑥ 验证脚本与纯函数测试**：`DesktopCards.cs` 四处过时断言修正（`WorkspaceName` Linux 反斜杠、副窗数 5→6 / 2→3 / 4→5、删旧「侧边栏模式」缩 8px 段、偏好页 `SidebarToggle` + 先切 `ModeNormalRadio`）；`SettingsAudit` 跟进 `HasSavedPosition`；`pockettest` +8：空工作区（钳制 / 磁吸 / 收边 / 判收边）、负坐标副屏有效、v12 迁移 → **263/263**。
- **验证**：主工程编译 0 警告 0 错误；pockettest 263/263；`--cards` 全程通过（Desktop checks passed / Preferences checks passed）；`--audit` 79 字段 × 2 布局 + 侧边栏 19 项通过；`--duty` / `--edit` / `--sidebar` / `--oobe` 各自通过；产物 `/workspace/ClassSidePocket-0.12.0.8.cipx`（464 KB，MD5 `b8d17d55a8e31ae4989b5817ad197d77`，打包时临时移开 HANDOFF.md 后放回）。**窗口几何仍需实机复验**。

### 2027-01-01 · 发布 GitHub 预发行 v0.12.0.8（汇总自 v0.11.0.3-dev1 以来的全部变更）

- **推送**：`/tmp/csp-gh-sync` 同步 0.12.0.8 工作副本 → commit `0a4bd82`（24 文件，+681/-144）→ `git push origin main`（90239f2 → 0a4bd82）。
- **标签 / 发行**：tag `v0.12.0.8`（GitHub API 补建，因网络 reset 导致 git push tag 失败）；Release「0.12.0.8（预发行）」（prerelease=true）附带 `ClassSidePocket-0.12.0.8.cipx`（474,132 字节）；release notes 按「新增 / 修复 / 验证 / 安装 / 已知事项」汇总 0.12.0.1~0.12.0.8 全部内容。
- **文档**：`CHANGELOG.md` 把原「未发布改动」大块拆成 0.12.0.1~0.12.0.6 六节（0.12.0.7/0.12.0.8 补日期与状态）；`README.md` 版本表补齐 0.12.0.1~0.12.0.8 并标 0.12.0.8 预发行。
- **验证**：远端 main HEAD `0a4bd82`、CHANGELOG 头部含各版本节、manifest 0.12.0.8、tag 与 Release 资产均确认到位。

<!-- 新条目追加在此行下方 -->
