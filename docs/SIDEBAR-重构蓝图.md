# 侧边栏模式重构蓝图

> 日期：2026-12-27 · 对应代码版本：**0.12.0.2**（本地构建，含 0.12.0.2 修复轮）
> 性质：**只画蓝图，未动代码**。与 [`BUGS-2026-12-26.md`](BUGS-2026-12-26.md)（窗口模式 Bug5）、显示逻辑真值表梳理并列。
> 行号以 0.12.0.2 为准。标注「已核实」的结论来自代码事实；标注「待实机确认」的需要装进 ClassIsland 复现。

---

## 一、现状：侧边栏到底是怎么实现的

### 1.1 它不是一个独立模式类

`PresentationModes/` 下只有 `NormalStackMode` / `SwipeCardsMode` / `MultiWindowMode` 三个模式类。侧边栏是**普通模式的变体**：

```csharp
// PresentationModes/NormalStackMode.cs:19,36
public sealed class NormalStackMode(IPresentationHost host, CardRegistry registry, bool sidebar = false)
public string Key => sidebar ? "sidebar" : "normal";
```

也就是说：**侧边栏 = 普通模式的下拉切卡逻辑 + 一层「贴右缘、按需展开」的几何与动效外壳**。卡片选择、锁图标、隐藏卡过滤全部复用普通模式。

### 1.2 生命周期与几何（`Views/PocketWindow.Layouts.cs:189-301`）

| 方法 | 职责 |
|---|---|
| `StartSidebar()` | 进场：`_sidebarAmount = 1`、`MinWidth = 8`、`CanResize = false`、挂两个计时器、首次 `LayoutSidebar()` + 启动收回延迟 |
| `StopSidebar()` | 退场：停计时器、还原 `PanelRoot` 宽度/对齐/命中、隐藏把手、还原 Tooltip 与光标 |
| `LayoutSidebar()` | 几何计算（见下） |
| `SlideSidebar(bool open)` | 展开/收回入口；`PocketMotion.Enabled` 关闭时直接到位 |
| `OnSidebarFrame` | 167ms Reposition 曲线插值 `_sidebarAmount`，每帧 `LayoutSidebar()` |
| `OnSidebarDelay` | 850ms 后自动收回（`IsPointerOver`、下拉展开、弹层打开、输入框聚焦时不收） |

几何口径：

```csharp
var full   = Math.Clamp(Settings.SidebarWidth, 240, Math.Max(240, area.Width / scale));
Height     = Math.Max(260, area.Height / scale - 16);
Width      = Math.Round(8 + (full - 8) * _sidebarAmount);   // 收回态留 8 DIP 把手
Position   = (area.Right - Width*scale, area.Y + 8*scale);  // 永远贴右缘，实时算
```

**位置从不存档**：`SaveBounds` 在 `Sidebar` 下直接 return（`PocketWindow.axaml.cs:611`），只有 `force` 时重排一次。宽度存 `Settings.SidebarWidth`（默认 340）。

### 1.3 与上课收边的关系（已核实：已隔离）

- `DockToEdge()` 开头 `if (Sidebar) return;`（`PocketWindow.Dock.cs`）——侧边栏**不会**被上课收边。
- `Root_OnPointerPressed`（0.12.0.2 新增的点击唤醒豁免）同样 `if (Sidebar) return;`。
- 但**把手控件是共用的**：`LayoutSidebar()` 里 `DockHandleBar.IsVisible = _sidebarAmount == 0`——侧边栏收回时露出的就是收边那条 `DockHandleBar`，两套机制靠 Tooltip 区分（`StartSidebar` 设「悬停或轻触展开侧边栏」，收边设「上课已收边 · 悬停拉回」）。

### 1.4 触发与交互

| 操作 | 行为 |
|---|---|
| 指针进入窗口（`Root_OnPointerEntered`） | `SlideSidebar(true)` 展开 |
| 指针离开（`Root_OnPointerExited`） | 启动 850ms 延迟，收回 |
| 点 `CollapseButton` | 侧边栏下改为 `SlideSidebar(false)`（`PocketWindow.Collapse.cs:59`），不再缩成小图标 |
| 拖动标题栏 | 侧边栏下禁用（`PocketWindow.Collapse.cs:172`），`CanResize = false` |
| 切卡 | 仍是 `ModeCombo` 下拉 / 标题栏右键 |
| PockAi 放大按钮 | 侧边栏下隐藏（`ExpandButton.IsVisible = !Sidebar`） |
| 宽度 | 只有设置页滑条（240~720，步进 10），**没有边缘拖拽** |

### 1.5 测试覆盖

`SettingsAudit` 只把 `SidebarWidthSlider` 当字段核对（78 字段之一），并在模式循环里带过 `"Sidebar"`；**侧边栏的展开 / 收回 / 几何 / 把手行为零覆盖**——`pockettest` 里也没有任何侧边栏用例。

---

## 二、问题清单

| # | 问题 | 依据 | 风险 |
|---|---|---|---|
| **S1** | **显示策略不认识侧边栏**：`DisplayPolicyService` 全文零 `Sidebar` 判断。上课自动隐藏（`ClassBehavior = 1`）会把**整窗 Hide**，把手随窗口一起消失——侧边栏用户最直觉的「右缘把手」在上课时不存在。0.12.0.2 给托盘唤醒加了本节课豁免，但那是通用路径，不是侧边栏的交互习惯 | 已核实（grep 零命中） | 高 |
| **S2** | **把手语义双轨**：`DockHandleBar` 被侧边栏与上课收边共用；`StopSidebar()` 无条件 `DockHandleBar.IsVisible = false` 并改写 Tooltip。若在收边态（`IsDocked`）下切到侧边栏再切回，或模式切换与上课事件交叠，可能出现「收边态没有把手」或 Tooltip 与实际行为不符 | 待实机确认 | 中高 |
| **S3** | **自动收回条件粗糙**：延迟固定 850ms 不可配；`IsPointerOver` 是窗口级；「不收回」特例只覆盖下拉展开 / 弹层打开 / 输入框聚焦，**没覆盖拖动中、Agent 审批中、长回复渲染中、文件选择器打开**——这些场景下 850ms 一到就会收回，正在操作的东西被藏起来 | 已核实（`OnSidebarDelay` 条件列表） | 中高 |
| **S4** | **单卡限制**：侧边栏只显示当前一张卡（与窗口模式「每卡一窗」不同）；把手态（8 DIP）下无法切卡，只能先展开再切 | 已核实（复用 `NormalStackMode`） | 中 |
| **S5** | **宽度两套上限**：设置页滑条上限 720，`LayoutSidebar` 又按 `area.Width / scale` clamp；窄屏下界面能调到 720 但实际被压到更小，用户看到的数值与实际不符。也没有边缘拖拽调宽 | 已核实 | 中 |
| **S6** | **几何每次重算、无存档**：位置由工作区实时推出（好事），但 `_sidebarArea != GetWorkingArea()` 才重排（`PocketWindow.axaml.cs:515`）；任务栏移动 / 宿主停靠 / 分辨率变化时可能跳变或短暂错位 | 待实机确认 | 中 |
| **S7** | **零行为测试**：侧边栏一切行为都靠实机；0.12.0.2 修位置防线时也只覆盖了 multi 路径，侧边栏几何不在回归网内 | 已核实 | 中 |

---

## 三、目标形态（建议，待确认）

把侧边栏定位成**「贴右缘、按需展开的抽屉」**，并与上课策略、收边机制彻底解耦：

1. **独立状态机**：`Hidden`（整窗不可见）/ `Handle`（8 DIP 把手）/ `Open`（展开）/ `Pinned`（本节课固定，不自动收回）。所有入口（指针进出、把手点击、按钮、显示策略）只改状态，不各自操作控件。
2. **独立把手控件**：不再复用 `DockHandleBar`，侧边栏有自己的把手（可带卡片小图标/当前卡名缩写），收边与侧边栏互不干扰。
3. **上课时的行为明确**（**待用户确认**，见 §6）：建议侧边栏忽略「上课隐藏」，上课只保持 `Handle` 态——因为侧边栏本身就是按需展开的，隐藏它没有省桌面的收益，反而丢了入口。
4. **单击固定**：与 0.12.0.2 给收边加的唤醒豁免同款语义——点一下把手展开并固定，本节课不再自动收回，下课复位。
5. **收回条件统一走「忙碌」判定**：复用现成的 `LayoutBusy`（拖动 / 弹层）+ 新增「卡片正在交互」判定（输入框聚焦、Agent 审批中、流式回复中、文件选择器打开），延迟做成设置项（默认 850ms）。
6. **宽度可拖拽**：左缘拖拽调宽（写回 `SidebarWidth`），双击复位默认 340；设置页滑条上限与运行时 clamp 统一为同一口径。
7. **把手态可切卡**（可选）：把手右键 / 滚轮切下一张卡，不必先展开。

---

## 四、分步实施

| 阶段 | 内容 | 依赖 | 可独立发版 |
|---|---|---|---|
| **S1 · 止血与隔离** | 独立把手控件；`DisplayPolicyService` 增加侧边栏分支（按 §6 结论处理上课隐藏）；`StopSidebar` 不再强行隐藏收边把手 | 无 | ✅ |
| **S2 · 状态机化** | 引入 `SidebarState` 枚举与统一入口，`SlideSidebar` / `OnSidebarDelay` / 指针事件全部改走状态机；收回条件改用 `LayoutBusy` + 卡片忙碌判定 | S1 | ✅ |
| **S3 · 体验补齐** | 单击固定（本节课豁免）+ 收回延迟设置项 + 边缘拖拽调宽 + 宽度上限口径统一 | S2 | ✅ |
| **S4 · 多卡（若确认要做）** | 侧边栏内纵向堆叠多卡、分组折叠、把手态切卡 | S2，且需先定 §6 的多卡问题 | ⚠️ 体量大，单独开版 |
| **S5 · 测试网** | 状态机与几何计算抽纯函数（照 `CardPlacementGuard` 的做法）进 `pockettest`；无头渲染补侧边栏四态截图 | S2 | ✅ |

**建议顺序**：S1 → S2 → S5（先把测试网铺上）→ S3 → S4。

---

## 五、风险与验证清单

**实施风险**

- **与窗口模式重构（Bug5）撞车**：两者共用 `_companions`、`LayoutBusy`、`SyncCompanionVisibility`。建议先做完 Bug5 再动 S4，或至少先确定 `_companions` 的新语义。
- **DPI 口径**：`LayoutSidebar` 里位置是物理像素、宽高是 DIP，混算处（`area.Right - Width*scale`）必须保持 `PocketGeometry` 的既有口径，不能顺手「统一」成一种。
- **多显示器**：侧边栏永远贴 `GetWorkingArea()` 的右缘——副屏在右侧时，「右缘」是副屏右缘；需要确认这是期望行为。

**实机验证清单（无头测不出的部分）**

- [ ] 上课自动隐藏（`ClassBehavior = 1`）+ 侧边栏：把手是否还在、能否展开
- [ ] 上课收边（`ClassBehavior = 2`）与侧边栏来回切模式：把手是否丢失、Tooltip 是否正确
- [ ] 任务栏移动 / 改分辨率 / 插拔副屏后：侧边栏是否贴对新右缘、有无跳变
- [ ] 4K 100% / 150% 缩放：8 DIP 把手是否可见、宽度数值与实际是否一致
- [ ] PockAi 输入聚焦、Agent 审批中、流式回复中：850ms 到点是否会被收回
- [ ] 展开状态下拖动 / 弹层打开：收回是否被正确推迟

---

## 六、待确认的问题

1. **上课时侧边栏应该怎样？** ① 保持把手（推荐）② 完全隐藏 ③ 正常展开不受上课影响
2. **侧边栏要不要支持多卡纵向堆叠？**（现在是单卡 + 下拉切换）若要，是否需要分组折叠？
3. **单击固定（豁免自动收回）要不要？** 与收边的唤醒豁免同款语义，本节课内有效
4. **收回延迟是否做成设置项？** 默认 850ms 是否合适
5. **把手态切卡要不要？**（右键 / 滚轮）

---

## 七、与其他文档的关系

- [`BUGS-2026-12-26.md`](BUGS-2026-12-26.md) Bug5：窗口模式「一主多副」重构——与本蓝图的 S4 共用基础设施，注意先后。
- 显示逻辑真值表梳理（**尚未成文**）：`DisplayMode` × `ClassBehavior` × `WindowLayer` × 收边 × 侧边栏——本蓝图的 S1/S2 是那张表在侧边栏这一格的落地。
- `HANDOFF.md` §2 红线：收边位置绝不进档；置底先查 Z 序；DPI 口径——侧边栏改动同样受约束。

---

## 八、实施记录（0.12.0.4，已落地）

> 本节记录蓝图 §三 / §四 的实际落地情况与取舍，行号以 0.12.0.4 为准。
> 用户确认的口径（AskUser）：上课默认**保持把手**、侧边栏与窗口模式**二选一**、卡片**上面固定几张其余折叠**、
> 表头带**折叠 / 切换卡片 / 删除**、最下端独立**控制台**（启动项与快捷方式卡共用）、层级**先 A 以后再加 B**、
> 被遮挡时**鼠标碰到右缘浮上来**、删除 = **拿掉并记住**（控制台可加回、可恢复默认布局）。

### 8.1 落地了什么

| 蓝图项 | 0.12.0.4 实际做法 |
|---|---|
| 独立状态机 | `Shell/Sidebar/SidebarPolicy.cs`：`SidebarState`（Hidden / Handle / Open）+ 纯函数判定；窗口里所有入口只改状态，几何由 `Layout()` 统一摆 |
| 独立把手 | `SidebarWindow.axaml` 自带 `SidebarHandleBar`，与上课收边的 `DockHandleBar` 彻底分开（主窗口已不再有侧边栏变体） |
| 上课行为 | 侧边栏读 `PocketSettings.Sidebar.ClassBehavior`（0 保持把手 / 1 完全隐藏 / 2 不受影响），与主窗口 `DisplayMode` / `ClassBehavior` 互不影响；`DisplayPolicyService` 新增可选 `policy` 覆盖参数 |
| 独立层级 | `Shell/Sidebar/SidebarLayer.cs`：A 桌面层（贴主窗口正后方）+ `DesktopLayer.SetTopmost` 临时浮起；`Shell/Layer/CursorProbe.cs` 读指针位置判定「碰到右缘」 |
| 多卡 | 盒子内纵向堆叠卡片槽位；`ResolveCards` / `ResolveExpanded` 决定顺序与展开；表头可折叠 / 切换 / 拿掉 |
| 控制台 | 启动程序（`Settings.Shortcuts` 共用）、管理卡片（弹层勾选）、恢复默认布局、退出侧边栏模式 |
| 测试 | `pockettest` 新增 49 项（几何 17 + 策略 32），全绿；设置审计 78 → 81 字段 × 两种布局 |

### 8.2 与蓝图的差异（有意为之）

- **没做「单击固定（Pinned）」**：用户未确认该语义，保留为后续项；目前点把手 = 展开，自动收回仍按延迟执行。
- **没做边缘拖拽调宽**：宽度仍只走设置页滑条，但运行时夹取与滑条上限已统一为 240~720（蓝图 S5 的口径统一已落地）。
- **B 真壁纸层**：只留设置位（`LayerMode`），运行时按 A 处理，不做系统级嵌入。
- **位置仍不存档**：侧边栏几何每次按工作区实时算（蓝图 S6 的结论保持不变）。

### 8.3 仍待实机验证

- [ ] 上课时保持把手：上课铃响后是否只留 8 DIP 把手、悬停能否展开
- [ ] 鼠标碰右缘浮起 / 移开沉回：与课件、浏览器等窗口叠放时是否如预期
- [ ] 侧边栏 ↔ 窗口模式来回切换：卡片实例是否干净收尾（两套外壳各持一份）
- [ ] 多显示器：副屏在右侧时「右缘」是否贴对屏幕
- [ ] 控制台「管理卡片 / 恢复默认布局 / 退出侧边栏模式」的交互与落档


---

## 九、0.12.0.5：专属设置页 + 启动台

### 9.1 落地了什么

| 能力 | 实现 |
|---|---|
| 专属设置页 | `Views/Settings/PocketSidebarSettingsPage.axaml(.cs)`，注册在 ClassSidePocket 分组下；未开启侧边栏时只显示提示 + 「立即开启侧边栏」按钮 |
| 与其它模式共存 | `SidebarOptions.ResolveShells`：普通 / 卡包 + 侧边栏可同时开；窗口模式独占。插件 `ShowPocket` / `HidePocket` / `ApplyPresentationMode` 改为对账两个外壳 |
| 旧存档迁移 | `SidebarOptions.MigrateMode`：`sidebar` 模式 → 普通模式 + 开关打开；旧「侧边栏宽度」搬进 `Sidebar.Width` |
| 启动台（简约模式） | `SidebarSettings.BottomView`：0 控制台 / 1 启动台；底部一键切换，状态落档 |
| 三种排列 | `SidebarSettings.LaunchLayout`：0 大行列表 / 1 图标网格 / 2 胶囊小按钮 |
| 尺寸 / 层级 / 外观 | 宽度、高度（撑满或自定义）、上下留白、圆角、层级四档、不透明度、主题、字号缩放 |
| 恢复默认 | `SidebarOptions.ResetAll`（总开关不动） |
| 侧边栏内快捷设置 | 启动台「…」= 排列 / 工具条；工具条齿轮 = 上课行为 / 层级 / 宽度 / 碰右缘浮起 |

### 9.2 口径与取舍

- 侧边栏不再是呈现模式：主设置页第四张模式卡片改成**独立开关**（勾选框），窗口模式时置灰。
- 启动项数据仍与「快捷方式」卡共用（`PocketSettings.Shortcuts`），侧边栏不另存一份。
- 启动台**只启动程序**：管理卡片 / 恢复布局只留在控制台视图。
- 图标：有系统 / 自定义图标直接显示，没有才用首字色块（与「快捷方式」卡同一套配色与圆角）；CSP 自带功能一律用 PathIcon 真实图标。
- 层级「壁纸层」仍是预留位，运行时按桌面层处理。

### 9.3 验证

- `pockettest` **231/231**（本轮 +24 项：`SidebarOptions` 夹取 / 共存 / 迁移 / 几何 / 恢复默认）。
- 设置页审计：主设置页 77 字段 × 两种布局；**侧边栏设置页 16 字段 × 两种布局**，含「未开启时不显示内容」与「恢复默认」。
- 侧边栏无头渲染 8 张：控制台、折叠、启动台三种排列、深色、把手、完全隐藏。

### 9.4 仍待实机验证

- [ ] 侧边栏与普通 / 卡包窗口同时开着时的层级与遮挡
- [ ] 启动台大行列表 / 图标网格在真实图标下的观感
- [ ] 切到窗口模式时侧边栏是否自动关闭、切回后是否恢复
- [ ] 专属设置页各项改动是否即时生效


---

## 十、图标统一 + 独立外观（磨砂 / 切角 / 背景图）

### 10.1 图标

- 新增 `Views/UiIcons.cs`：24×24 实心矢量路径（Material 风格），与卡片内部图标同一画法。
- 侧边栏表头（折叠 / 展开 / 切换卡片 / 拿掉 X）、顶部收回、控制台三项、启动台工具条四项、「…」里的三种排列，全部从这里取，统一 16px。
- 启动项仍走 `ShortcutIconLoader`（系统 / 自定义图标优先，首字色块兜底），与「快捷方式」卡共用。

### 10.2 磨砂与切角（与主窗口同一套分级）

`SidebarWindow.ApplyBackdrop()` 与 `PocketWindow.ApplyBackdrop()` 逻辑一致：

1. 读侧边栏自己的 `UseAcrylic`；关闭时先让 `DesktopAcrylic` 撤掉系统材质。
2. 设 `TransparencyLevelHint`（亚克力 → 模糊 → 透明），再按 `ActualTransparencyLevel` 判断合成器是否真的生效。
3. Windows 11（22000+）由 `DesktopAcrylic` 设 DWM 圆角偏好；22H2+ 启用 transient backdrop；Win10 / 其它系统自动降级为兼容材质或纯色。
4. 着色厚度按「关磨砂 / 原生材质 / 合成材质 / 都不支持」四档反推，盒子圆角由 `CornerRadius` 裁切。

### 10.3 独立背景图

- `SidebarSettings` 新增 `UseAcrylic` / `BlurAmount` / `BackgroundImagePath`，**不与 `AppearanceSettings` 共用**。
- 盒子内新增 `SidebarImageHost` + `SidebarImage` 图层，按自己的模糊程度做 `BlurEffect`；读不到图片就当没设置过。
- 设置页「外观」新增磨砂开关、模糊滑条、背景图（导入 / 示例 / 清除）；「恢复侧边栏默认设置」一并还原。

### 10.4 验证

- 编译 0 警告；`pockettest` **231/231**；设置页审计侧边栏页 **19 字段 × 两种布局**（原 16）。
- 无头渲染新增「自定义背景」一张：背景图只铺在侧边栏盒子上，卡片保持自己的卡片底色。


---

## 十一、弹簧动画（展开 / 收起）

### 11.1 曲线

`Shell/Sidebar/SidebarSpring.cs`：欠阻尼二阶系统的**解析解**（3.2 Hz、阻尼 0.72，约 3% 过冲）。

- 每帧从「起点 + 初速度 + 已过时间」直接算位置与速度，不逐帧积分 → 不累积误差、不会因为某一帧慢而把动画拖长。
- 帧率无关：掉帧只少画几帧，轨迹不变。
- 停稳判定同时看位置误差（< 0.002）与速度（< 0.02），避免在过冲顶点误判结束。
- 显示进度夹在 0~1，过冲不会把窗口拉得比目标更宽。

### 11.2 动画期间不显示内容

| 对象 | 动画期间 | 到位后 |
|---|---|---|
| 侧边栏整体 | 标题、卡片区、底部面板全部隐藏，只动盒子宽度（背景图与把手照常） | 显示内容 + 重载卡片与底部 |
| 单张卡片 | 卡片内容隐藏，只动一层裁切空壳的高度 | 展开：显示内容并重载该卡片；收起：保持隐藏 |

重内容不进帧，是「不卡」的关键。

### 11.3 不被打断

- 卡片动画用独立定时器（`_slotMotion`），侧边栏整体状态变化（收边探测、`animate:false` 的状态切换）不会顺手停掉它。
- 动画状态放在窗口级 `_slotAnims`（按卡片 id），槽位重建（AI 状态变化、设置改动、管理卡片）后由 `ResumeSlotAnims()` 按当前经过时间续上，不会跳变或丢失。
- 早期版本把动画状态放在槽位对象上，重建一次就被清掉，表现为「只动一帧就停」——已修正。

### 11.4 验证

- `pockettest` **245/245**（本轮 +14 项弹簧纯函数：起点 / 起步 / 收敛 / 帧率无关 / 过冲幅度 / 反向 / 停稳判定 / 进度夹取）。
- 无头渲染新增「10-展开动画中途」：内容确实不显示，只有盒子在变宽；停稳后的截图内容完整。
- 编译 0 警告；设置页审计 19 字段 × 两种布局通过。
