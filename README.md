# ClassSidePocket

> ClassIsland 的桌面「口袋」——一块可以随手拖动、收起、换卡的小面板。

**版本** [0.11.0.3-dev1](https://github.com/Max70941/ClassSidePocket/releases/tag/v0.11.0.3-dev1)（已发布） · **插件 ID** `ClassSidePocket` · **适配** ClassIsland 2.1.0+（PluginSdk 2.1.0） · **许可** [GPL-3.0](LICENSE) · [更新日志](CHANGELOG.md)

由 0.9.x 时代的 ClassIsland.Sidebar 整体重构而来：配置自动迁移、旧目录保留、首启无缝导入。

---

## 实机预览

> 注：README 正文与截图暂未同步最新版本，窗口样式已大幅升级，实际效果以当前程序为准。

**窗口设置 · 小幕布**——拖动幕布里的方块，真实面板实时跟随；所有改动先在幕布上看到，再落到真实窗口：

![窗口设置 · 小幕布位置预览](docs/screenshots/drag-move.gif)

**毛玻璃透明度**——外观设置里拖动滑块，卡片毛玻璃实时变化：

![毛玻璃透明度实时调节](docs/screenshots/glass-opacity.gif)

**窗口层级与显示策略**——跟随主窗口 / 置顶 / 置底一键切换，上课开课件不遮挡；上课还可以自动收到屏幕右缘（留一条把手，悬停拉回）：

![窗口层级与位置模式](docs/screenshots/window-position.gif)

---

## 功能一览

### 卡片（7 张）

| 卡片 | 说明 |
|---|---|
| **时间** | 时：分：秒、日期星期、天气（实时同步 ClassIsland 档案） |
| **快捷方式** | 文件 / 文件夹 / 程序 / 网址磁贴，一键打开 |
| **控制面板** | ClassIsland 功能入口（课表、档案、设置……），可自定义入口列表；检测到 AIIsland 2.0.0.0+ 时自动补「AIIsland 助手」「AIIsland 设置」两个入口 |
| **AI 问答** | 三种数据来源互不干扰：**自定义 API**（OpenAI Chat Completions 兼容）/ **跟随 AIIsland 配置**（实时读 `aisettings.json`，对方换 Key 自动跟上）/ **直连 AIIsland 公开 API**（1.9.0.0+，Key 与模型由 AIIsland 管理；0.11.0.2 起 PockAi 可把任务 / 文件 / 截图投递给岛上助手执行；0.11.0.3 起普通问答支持信息不足时的选项追问）。启动时只读检测 AIIsland 安装状态与版本（可关）；token 限额；PIN 解锁保护；回复支持 Markdown 渲染（加粗 / 斜体 / 行内代码 / 列表 / 代码块，可在设置里开关）。AIIsland 2.0.0.0+ 用户可在设置里启用隐藏形态 **PockAi 问答**（详见版本迭代 0.11.0.0-dev.1） |
| **通知事项** | 事件清单 + 发送到 ClassIsland 提醒；支持**每节课下课循环提醒**——每条通知可三选一：直到第 N 节课（0 = 全天）/ 在 N 节课后结束 / 直到某时刻前，并可勾选「明天仍然提醒」 |
| **课表** | 当天完整课表：当前节强调色高亮 + 行内实时进度条、课间行独立倒计时、可隐藏已结束节次、放学后按设置切到明天课表 |
| **值日生** | 读取 DutyIsland 当前值日表，按模板顺序列出岗位与值日生，未排班岗位灰显；**标准 / 极简 / 完整**三种显示模式（完整档带**明天预览**）。纯反射接入，不依赖 DutyIsland 程序集，没装或没启用时显示空态并提供「打开 DutyIsland 设置」入口 |

课表卡的判定逻辑集中在纯函数层（`TimetableDataBuilder` / `NoticeReminderEvaluator`），视图与数据分离，便于扩展新视图与单元测试。值日生的「明天预览」同样走纯函数：按 DutyIsland 的轮换规则（逐日 / 每 N 天、跳周末、未开课日是否轮换）复算明天落到哪一组，只读推演、不写回对方状态。

### 卡片实拍

**通知事项**（头号亮点）——事件清单 + 发送到 ClassIsland 提醒；每条通知可单独设置「每节课下课循环提醒」的结束条件：

| 通知事项卡 | 通知设置 | 循环提醒选项 |
|:---:|:---:|:---:|
| <img src="docs/screenshots/notice-card.png" width="280"/> | <img src="docs/screenshots/notice-loop-settings.png" width="280"/> | <img src="docs/screenshots/notice-loop-options.png" width="280"/> |

新通知到达时以顶部横条提示（跟随明暗主题，收起态自动暂停动画省电）：

| 明色主题 | 暗色主题 |
|:---:|:---:|
| <img src="docs/screenshots/notice-banner-light.png" width="430"/> | <img src="docs/screenshots/notice-banner-dark.png" width="430"/> |

**课表**——当前节强调色高亮 + 行内实时进度条、课间行独立倒计时、底部通知轮换：

<img src="docs/screenshots/timetable-card.png" width="360"/>

**AI 问答 / 快捷方式 / 控制面板**——三张工具卡：

| AI 问答 | 快捷方式 | 控制面板 |
|:---:|:---:|:---:|
| <img src="docs/screenshots/ai-card.png" width="270"/> | <img src="docs/screenshots/shortcuts-card.png" width="270"/> | <img src="docs/screenshots/panel-card.png" width="270"/> |

| AI 追问 | 添加快捷方式 | 修改快捷方式 | 控制面板 · 下半段 |
|:---:|:---:|:---:|:---:|
| <img src="docs/screenshots/ai-card-2.png" width="195"/> | <img src="docs/screenshots/shortcuts-card-2.png" width="195"/> | <img src="docs/screenshots/shortcuts-card-3.png" width="195"/> | <img src="docs/screenshots/panel-card-2.png" width="195"/> |

**托盘菜单**——注册进 ClassIsland 托盘「更多选项」，不另占一个托盘图标：

<img src="docs/screenshots/tray-menu.png" width="560"/>

### 窗口与交互

桌面卡片使用圆角窗口，优先由 Windows 合成器模糊背景。可在主设置的「外观」中选择白色或黑色主题、启用磨砂玻璃并调整底色透明程度。系统不支持桌面模糊时使用纯色背景。教室大屏可以开启「高分辨率适配」，也可以在「字体和字号」中单独调整基准字号。

从标题栏切换卡片时，新卡片会淡入。卡包模式支持左右滑动。卡片内的设置面板打开时上浮，点击取消、遮罩或按 Esc 可收起面板。

- **自由拖动**：手动 Pointer 拖动（鼠标 / 触摸通用），边缘吸附、屏幕钳制，右缘保持不漂移
- **收起 / 展开**：一键缩成小方块，双击快速展开；收起与展开的位置分别记忆
- **层级**：跟随主窗口（默认，镜像 ClassIsland 的层级设置，上课不再一直顶层）/ 普通 / 置顶 / 置底四档；置底判定为「下方有外来普通窗口才压回」（研究 ATI 思路），配合 1.5s 节流与 10 秒 4 次竞争让步，不闪不抢
- **显示策略**：总是显示 / 跟随主界面（60ms 轮询宿主**内容根**可见性——CI 2.x 隐藏主界面不 Hide 窗口，只看窗口永远判「可见」，这条策略曾因此从未生效）/ 自定义（上课行为三选一：保持显示、自动隐藏、收到屏幕右缘）
- **紧凑模式**：记忆最小尺寸，切换卡片时按卡片偏好自动应用
- **托盘菜单**：注册进 ClassIsland 托盘的「更多选项」——显示 / 隐藏 / 退出 Side Pocket
- **通知条**：新通知到达时顶部滚动提示动画（收起态自动暂停省电）

### 呈现模式

| key | 模式 | 状态 |
|---|---|---|
| `normal` | 普通卡片选择（下拉切换） | ✅ 已实现，与 0.9.x 行为等价 |
| `swipe` | 卡包模式：滚轮 / 触摸横滑翻页，新卡滑入动画 | ✅ 0.10.3-dev 实装，设置页可选 |
| `multi` | 窗口模式 | 每张已启用的卡片独立显示，分别记住位置、大小和收起状态 |
| `sidebar` | 侧边栏模式 | 靠右展开，移开指针自动收回，悬停或轻触边缘再次展开 |

在 ClassSidePocket 设置页切换呈现模式。侧边栏可以单独调整宽度，输入文字或打开设置时会保持展开。窄窗口会将选项移到标签下方。

在「字体和字号 → 字体颜色」点击色块，使用 ClassIsland 的色谱、调色板或数值页选色。右侧滑杆可调透明度。拖动时所有卡片实时预览，停止后自动保存。点击「跟随主题」恢复自动配色。菜单、提示和强调按钮保留主题配色。

在「卡片设置 → AI 问答」中选择直连 AIIsland，可设置联网搜索和 Agent 思考强度。PockAi 支持图片流式回答和任务内追问。可用功能取决于已安装的 AIIsland 版本与授权，缺少图片流式接口时使用一次性图片问答。

### PockAi 与岛上助手

会话管理需要 AIIsland `2.1.0-alpha.34` 或提供相同接口的版本，已用 `2.1.0-alpha.52` 检查接口。卡片顶部显示当前模型。点「推理」一行可以调整新请求的推理强度并查看上下文用量。普通问答只估算最近 12 条消息。Agent 显示助手同步的上下文占比、用量和上限。

点机器人进入 Agent，点对话图标可新建、切换或请求删除岛上助手会话。同步需要单独授权，内容仅在内存里使用。AIIsland 每次都在岛上助手窗口询问是否删除，默认取消。切换或删除当前对话前请先处理草稿和附件。

点回形针添加文件。Agent 支持同时选择或拖入最多 5 个本机文件，发送任务后由岛上助手读取。点文件夹可绑定、更换或解除当前会话的工作区。普通问答和 Agent 的上下文分开管理。

---

## 项目结构

```
ClassSidePocket/
├── manifest.yml                 插件清单（id / version / icon / 入口程序集）
├── PocketPlugin.cs              入口：DI 注册、设置页注册、首启导入旧配置、运行时应用
├── Migrations/
│   └── Migrator.cs              配置迁移 v1→v10（逐级显式迁移，禁止盲目全局替换）
├── Models/                      设置模型（JSON 属性名与 0.9.x 完全兼容）
│   ├── PocketSettings.cs        根设置（ConfigVersion = 10，呈现模式 key）
│   ├── NoticeItem.cs            通知事项 + 循环提醒结束条件字段
│   ├── TimetableSettings.cs     课表卡设置（视图/高亮/明天课表/专用尺寸）
│   ├── DutySettings.cs          值日生卡设置（显示模式）
│   └── …                        外观 / 排版 / 快捷方式 / 面板动作 / AI 等
├── Messaging/
│   └── PocketBus.cs             进程内强类型消息总线 + Messages.cs 消息契约
├── Cards/                       ICard 卡片体系
│   ├── ICard.cs                 卡片抽象（Id / LegacyIndex / 生命周期钩子）+ CardRegistry
│   ├── CardContext.cs           卡片运行环境（总线 / 弹层 / 状态栏 / 画刷字号）
│   ├── TimeCard / ShortcutsCard / PanelCard / AiCard / NoticesCard
│   ├── TimetableCard            课表卡（完整课表视图）
│   ├── DutyCard                 值日生卡（标准 / 极简 / 完整三形态 + 明天预览）
│   └── Timetable/
│       ├── TimetableDataBuilder.cs   课表纯数据层（状态码比对，可单测）
│       └── TimetableViews.cs         ITimetableView 视图接口 + 完整视图
├── PresentationModes/           IPresentationMode
│   ├── NormalStackMode.cs       普通选择模式（已实现）
│   ├── SwipeCardsMode.cs        卡包滑动模式（0.10.3-dev 实装）
│   └── MultiWindowMode.cs       每窗固定展示一张卡片
├── Shell/                       外壳服务层
│   ├── Geometry/                纯函数几何（贴边 / 钳制 / 默认位置）
│   ├── Position/                位置持久化（收起 / 展开分别保存，二次校验）
│   ├── Drag/                    拖动手势状态机（4px 阈值 / 双击 450ms）
│   ├── Layer/                   跟随主窗口 / 置顶 / 置底层级控制（Z 序判定 + 竞争让步）
│   ├── DisplayPolicy/           显示策略三态 + 60ms 轮询 + 提醒后恢复
│   ├── Sheet/                   弹层表单服务（「⋯」编辑弹窗的表单辅助）
│   └── Bridge/                  宿主桥（跳转 ClassIsland 设置页等）
├── Services/
│   ├── Ai/                      OpenAI 兼容调用 + AIIsland 配置跟随（aisettings.json）
│   ├── Duty/                    DutyIsland 反射桥（探测 / 读值日表 / 明天轮换只读推演）
│   ├── Notifications/           ClassIsland 提醒提供方 + 下课循环提醒判定（纯函数）
│   └── Tray/                    ClassIsland 托盘「更多选项」菜单注册
├── Components/                  ClassIsland 主界面组件（Pocket 通知）
├── Oobe/                        首次启动引导档位逻辑（light / standard / full）
├── Views/
│   ├── OobeWindow               OOBE 引导窗口（参照黑板贴的窗口骨架与动画，CSP 自己的亚克力外观）
│   ├── PocketWindow*            主窗口（本体 / 收起展开 / 主题外观 / 通知条动画）
│   └── Settings/
│       ├── PocketMainSettingsPage    主设置（呈现模式 / 外观 / 窗口 / 字体 / 卡片开关）
│       └── PocketCardsSettingsPage   卡片设置（通用 / 通知与提醒 / AI 问答 / 课表 / 值日生 五标签）
├── verification/pockettest/     逻辑回归测试
├── verification/headless/       Avalonia 无头渲染和桌面卡片交互测试
├── package.sh                   一键构建并打包 .cipx（含 XAML 编译产物闸门）
└── icon.png                     插件图标（磨砂玻璃口袋）
```

---

## 设置说明

主设置、卡片设置和窗口设置默认使用分组布局。点击右上角的 **旧版设置** 可切换到原来的平铺布局，点击 **返回新版** 可切回。三个页面共用同一份配置，重新打开会沿用上次的选择。

- **主设置** 可选择呈现模式、主题、磨砂背景、字体、字号与文字颜色，也可管理卡片开关和托盘入口。
- **窗口设置** 在主设置的「窗口大小与位置」中打开。可调整尺寸、停靠、层级、收起图标和上课时的显示策略。独立窗口记忆各卡片的位置和大小，侧边栏宽度在「呈现模式」中设置。
- **卡片设置** 包含通用、通知与提醒、AI 问答、课表、值日生五页。通用页可设下课提示和时钟。通知页设循环提醒的默认值，单条通知可从「⋯」单独调整。值日生页可开关卡片、切换显示模式，并查看 DutyIsland 连接状态（「重新检测」）或直接「打开 DutyIsland 设置」。
- **AI 问答** 可选择数据来源、联网偏好与 Agent 思考强度，设置自定义 API、用量限额和问答 PIN。卡片内的设置还可调整 Markdown、放大倍数、工具按钮、文件拖放和追问。
- 设置页沿用 ClassIsland 背景。原有分组图标在深色模式下显示白色，在浅色模式下显示黑色。当前分类用主题强调色和滑动下划线标出。
- 动画跟随 ClassIsland。禁用时直接切换，标准档保留控件反馈、分组展开和切页动画，华丽档再启用宿主的逐项入场。
- 普通按钮按住时显示按压状态，在按钮内松开才执行。拖出后松开可取消，也可聚焦后用空格或回车操作。

常规设置自动保存。AI 问答页需要点击 **保存 AI 设置**，切换布局会保留尚未提交的输入。清除管理密码也需保存后生效。若问答使用管理密码解锁，请先换用其他解锁方式。

[逐项检查记录与复测方法](docs/SettingsAudit.md)

<img src="docs/screenshots/preferences-home.png" width="640" alt="主设置分组与旧版入口"/>

[字体取色器预览](docs/screenshots/preferences-picker.png) · [卡片设置浅色预览](docs/screenshots/navigation-light.png) · [卡片设置深色预览](docs/screenshots/navigation-dark.png)

| 窗口设置 | AI 接口与提示词 | 旧版设置 |
|:---:|:---:|:---:|
| <img src="docs/screenshots/preferences-window.png" width="250"/> | <img src="docs/screenshots/preferences-api.png" width="250"/> | <img src="docs/screenshots/preferences-ai-old.png" width="250"/> |

---

## 配置与升级

- 配置文件：`%AppData%\ClassIsland\Plugins\ClassSidePocket\Settings.json`
- `ConfigVersion` 当前为 **10**，迁移链 v1→v10 逐级执行，脏数据防御性归位
- ⚠️ **隐私提醒**：AI 问答的 API Key 以明文保存在 `Settings.json` 里（PIN 仅软锁界面，不加密配置）——**不要把配置文件发给任何人**
- 从 0.9.x 升级：首启自动从旧目录 `ClassIsland.Sidebar` 导入设置并完成迁移；**旧目录不会被删除**，可直接回滚；面板入口里存的旧设置页 URI 会自动替换为新 id

## 构建与打包

```bash
dotnet build -c Release
bash package.sh              # 双产物：ClassSidePocket.cipx（仅程序）+ ClassSidePocket-<版本>-source.zip（完整源码）
```

无头回归测试（构建主工程后运行；测试工程随 Release 的源码包一并提供）：

```bash
dotnet build verification/pockettest/pockettest.csproj -c Release
dotnet verification/pockettest/bin/Release/net8.0/pockettest.dll
dotnet build verification/headless/headless.csproj -c Release
dotnet verification/headless/bin/Release/net8.0/pockheadless.dll verification/headless/bin/preview
dotnet verification/headless/bin/Release/net8.0/pockheadless.dll --cards --sample
dotnet verification/headless/bin/Release/net8.0/pockheadless.dll --cards --motion --fluent-avalonia
dotnet verification/headless/bin/Release/net8.0/pockheadless.dll --cards --audit --fluent-avalonia
```

---

## 版本迭代

| 版本 | 要点 |
|---|---|
| **0.12.0.3**（本地构建，未发布） | **修复轮**：PockAi 加锁界面「解锁」按钮深色主题下看不清（补主按钮样式）；「AI 卡字体大小」滑条纳入设置审计并消除落档浮点尾差；多窗口位置防线抽成纯函数并加入逻辑回归（14 项），防止后续改动再次绕开。侧边栏重构蓝图见 [`docs/SIDEBAR-重构蓝图.md`](docs/SIDEBAR-重构蓝图.md) |
| **0.12.0.2**（本地构建，未发布） | **修复轮**：窗口模式位置记忆补齐三道防线（重启不再跳左上角）、上课收边 / 隐藏支持点击唤醒并保持到下课、PockAi 思考过程恢复打字机式累积、直连 AIIsland 带上对话历史、课表尺寸不再污染主尺寸、收起图标大小跟随分辨率、AI 卡字号可调（0.85~1.35，放大再 +10%）。根因与实施记录见 [`docs/BUGS-2026-12-26.md`](docs/BUGS-2026-12-26.md) |
| **0.11.0.3-dev1**（已发布） | **PockAi AskUser（澄清型）**：信息不足时模型输出 `<ask>` 块，PockAi 剥离协议后渲染成选项覆盖层（问题 + 最多 4 项 + 一句「选完后」说明），点选把「原请求 + 提问 + 选择」拼成自包含续接消息继续对话；原始 JSON 不进 UI；流式半截块、坏 JSON、无选项、大小写、思考干扰均已容错；设置可关。Agent 模式仍无 AskUser（增强层无该接口），审批只能去岛上确认 |
| **桌面卡片重构**（[qbw101](https://github.com/qbw101) · [PR #1](https://github.com/Max70941/ClassSidePocket/pull/1)，已合并） | **窗口与材质**：圆角窗口优先使用 Windows 桌面亚克力——Win11 22H2+ 由系统合成器接管（按版本三级降级：DWM 系统材质 → Avalonia 经典 acrylic → 纯色背景），切卡按钮移到标题栏并加入淡入动画；**卡片布局**：时钟 / 快捷方式 / 控制面板 / 问答 / 通知 / 课表全面重排，字重与对比度提升，快捷方式按字号自动减列，时间卡新增月历 / 周历切换；**交互**：卡片内设置面板上浮淡入 / 下移淡出、Esc 收起、焦点还原；**配色**：两张问答卡文字颜色全部主题化（硬编码白字 → `OnAccentBrush`），修复文字与背景融合的问题；**输入框**：自动换行 + 限高（Enter 仍为真换行）；顺手修复打开 AI 设置后直接保存可能重置数据来源和解锁方式的问题 |
| **0.11.0.2-dev1**（开发版，未发布） | **PockAi Agent 任务**：输入框左侧新增机器人按钮（设置可关、默认开），点按切换「任务交给岛上助手执行」——走增强接口 `RunAgentAsync`，工具 / 工作区 / MCP 沿用岛上助手配置；**文件按绝对路径投递**（最多 5 个，文本 / 代码 / PDF / Office / 图片），截屏走 `Screenshots` 通道；进度事件实时渲染（思考增量、回答快照、工具行按 `ToolCallId` 配对）；**审批引导**按 `ApprovalSource` 分流（`ApiDialog` → 「知道了」，`Assistant` → 「去岛上助手确认」）；Agent 保存的文件在气泡内可点击打开；失败状态翻译成可读提示（Busy / NotConfigured / AuthorizationDenied 等）。依赖 AIIsland 2.1.0-alpha.10+ 增强接口，缺接口时明确提示、普通问答不受影响 |
| **0.11.0.1-dev1**（开发版，未发布） | **PockAi 语音输入**：输入框左侧麦克风按钮（Mic 图标，设置可关）点一下开始录音、再点停止，CSP 用 Win32 waveIn 采集 16 kHz / 16 位 / 单声道 PCM（60 秒自动截停），封成 WAV 后交给 AIIsland 增强接口 `RecognizeSpeechAsync` 本地转写（复用其 SenseVoice/Whisper 模型、无需 API Key），文字落进输入框待确认；录音中按钮变红 + 状态行计时，转写进度与「等待 AIIsland 授权」实时显示。增强接口是 internal，走运行时反射接入（类型 + `GetService(Type)` + 泛型委托工厂），缺接口时明确提示需 AIIsland 2.1.0-alpha.10+；切卡 / 关窗自动放弃录音 |
| **0.11.0.0-dev.1**（开发版，未发布） | **PockAi 问答（隐藏卡）**：AIIsland 2.0.0.0+ 的深度联动形态——设置里打开开关且数据源为「直连 AIIsland 公开 API」后**替换**传统 AI 问答卡；仅版本 + 开关满足时菜单可见但锁定（提示切数据源），版本不足或未切换时菜单里只有传统卡；传统卡除去掉「尝鲜demo」角标外完全不变。新卡能力：**流式回答 + 思考过程折叠块 + 思考时间统计**（走 `ChatStreamAsync`，2.0.0.0 正式版无此方法时自动降级一次性问答）、**窗口按比例弹簧放大**（宽高 × 比例，默认 1.5 可调；内容淡出 → 窗口缩放 → 淡入，再点还原，**切卡自动还原**，放大态不写配置）、**AskUser / 审批覆盖层**（纯色面板 + 选项按钮 + 右上角忽略；接口层等 AIIsland 增强 API 公开后接入）、**拖文件上传**（磨砂遮罩「松手即可上传」，文本直读入输入框、图片作附件）、**截屏识别**；**语音输入**（0.11.0.1 起：麦克风图标点按录音 → AIIsland 本地转写 → 文字落进输入框）。AI 设置表单抽到共享层（两卡共用），新增「PockAi 问答」设置小节 |
| **0.10.10.0** | **AIIsland 三轨接入**：AI 数据来源三选一——自定义 API / 跟随 `aisettings.json` / 直连 `IAIIslandApi`，界面上双入口（插件设置页 + AI 卡片）同步。启动时只读检测 AIIsland 安装状态与版本（可关、有「重新读取」），1.9.0.0+ 走基础问答，2.0.0.0+ 标记深层接口已预留（思考过程 / Agent 交互留待 AI 卡重做）；检测到 2.0+ 时，**控制面板最前列自动补「AIIsland 助手」「AIIsland 设置」两个入口**（助手 = 反射 `IslandAssistantWindow.Open()`，失败则模拟它的全局快捷键；仅 2.0.0.0+ 开放，卸载后入口自动移除）。顺手修：PocketBus 订阅未退订、AI 失败诊断粒度、请求超时被误报为「已停止」。时间卡更名「主页」（只改字） |
| **0.10.9.1** | **修触摸键盘弹出后整页内容上移、窗口底部只剩磨砂的残留错位**：根因是 ClassIsland 2.1.0 的全局 `OSKIntegration` 会给所有 TopLevel 窗口套内容级 `TranslateTransform` 做键盘避让，而其收起还原被「焦点必须是 TextBox」的前置检查拦截——焦点一跑平移就残留。新增 `OskShiftGuard` 挂到主窗 / OOBE / 窗口设置三窗：`RenderTransform` 任何非空写入即时清零 + InputPane 关闭兜底清理；CSP 自身动画均在子元素上，不受影响 |
| **0.10.9.0** | **根治「跟随主界面」从未生效**（CI 2.x 隐藏主界面不 Hide 窗口、只藏内容根，旧实现只看窗口恒判可见）+ **层级新增「跟随主窗口」并设为默认**（镜像宿主层级设置，上课不再一直顶层）+ 置底判定重做（下方有外来普通窗口才算被顶起，研究 ATI 思路）与竞争让步 + 显示策略升级「自定义」：上课行为三选一（保持显示 / 自动隐藏 / **收到屏幕右缘**——6px 把手悬停拉回、离开再收）+ 「显示/隐藏主界面」改走宿主正规开关路径。测试 57 → 73 |
| **0.10.8-dev** | **根治「重启后窗口跳屏幕左上角」**（0.10.1 起三度修复未竟）：定位根因链——启动期「到点补报」把瞬态位置写进存档，存档变 (0,0) 后所有校正把左上角当正确值，死循环。四道防线收口：① 落盘防线——当前位置与所有屏幕工作区无交集时拒绝写档；② 恢复防线——存档位置不在任何屏幕上回退默认位置，磁吸模式 (0,0) 必为污染档直接判废；③ 启动校正延长为前 5 秒全程兜底（此前被稳定期开闸提前掐断，实际只跑 0.5~1 秒）；④ 抢窗修复——用户拖动收尾 / 设置页改坐标时立即停校正，不再被弹回存档点。测试 52 → 57 |
| **0.10.7-dev** | 显隐判定收口：上课/下课事件、轮询、策略重评三路径统一走单一「期望可见性」入口；新增「用户手动隐藏」标志，托盘隐藏后不再被自动拉回；上课铃响时正在拖动 / 编辑弹层不再被硬藏；放学判定补「全部时间项已结束」兜底——没有放学项的档案此前永远切不到明天课表 |
| **0.10.6-dev2** | 修输入框换行顶掉卡片标题（限高 + 框内滚动，Shift+Enter 真换行）；托盘显隐状态改事件驱动实时重读；「置底」文案澄清（窗口层，非壁纸层）；新增 AI 回复 Markdown 渲染（可开关）；打包排除 docs/ 与 .git/，包从 27M 回落到 ~480K |
| **0.10.6-dev** | 七项修复与改造：① 修窗口钳制几何（`fullyVisible` 口径右 / 下边界此前写死 −40 且缺高度参数，整窗拉回名不副实——「卡在右缘只剩一条边」反复复发的根因）；② 修明天课表整表被判「已结束」（放学后明天整表变暗，开「隐藏已结束」后只剩表头）；③ 修通知发送失败后本次运行永久锁死（失败改 30 秒冷却重试，设置重载时重置）；④ 修「下一节预告」放学边界空引用（先判空再取值）；⑤ 结构状态码计入每行 Past/Current/Future，杜绝行状态翻转不刷新；⑥ 托盘入口改为注册进 ClassIsland 托盘「更多选项」菜单（`ITaskBarIconService.MoreOptionsMenuItems`），不再自建独立托盘图标；⑦ 通知卡的下课提醒服务随设置重载惰性补建 |
| **0.10.5-dev** | 首次启动引导 OOBE：iOS 式 Hello 开场动画（可点击跳过）→ 选档（轻量 = 通知/时间/控制面板；标准 = 轻量 + 课表；完整 = 全部含 AI）→ 完整态附带 AI 设置三选一（配置 / 导入 JSON / 先逛逛，demo 实现）→ 完成页；老用户升级不弹引导（设置页可「重走 OOBE」）；主窗显示新增 0.4s 渐显动画（可关） |
| **0.10.4-dev** | 八项修复与两件新功能：① 修课表科目错位（CI 的 ClassInfo.Index 是 0-based，之前 1-based 匹配导致第一节科目"消失"、整表错一位）；② 修时间列参差（时间列固定宽 + "剩 xx"独立列），整建后自动滚到当前节；③ 课间休息行默认改为不显示（迁移 v9 统一关闭）；④ 删除「课表（简洁）」双卡设计，只保留完整课表；⑤ 修重启回左上角：启动摆位改走 SetPosition（不再污染存档）+ 前 4 秒每 0.5s 周期校正（ATI 经验教训）；⑥ 修置底层级抖动：SendBehind 改为直接插到主窗正后方，IsBehind 判定与动作终于一致，不再每秒重复 SetWindowPos；⑦ 修上课显隐误判：改用 CurrentState == OnClass 判定（规避 CI 空项 TimeType 默认值恰为上课的坑），LessonsService 获取失败改为轮询惰性重试；⑧ 呈现模式动画幕布 / 窗口设置小幕布配色按明暗主题分支（CurtainPalette）；⑨ 卡包模式加 « » 翻页按钮与层级渐变（缩放+淡入，可关闭）；⑩ 新增 ClassIsland 主界面「Pocket 通知」组件（多条通知 n 秒轮换，空态"没有新的通知哦"）；⑪ 新增托盘入口（0.10.6 改为注册进 ClassIsland 托盘菜单） |
| **0.10.3-dev** | 四项改动：① 展开态标题栏左侧（约 1/3~1/2 宽）新增拖动热区，复用 0.10.1 手势/节拍器——修「展开态卡在屏幕边缘无法拖动」（0.10.2 位置钳制会整窗拉回，拖不出来）；② 上课自动隐藏改「事件即时 + 300ms 轮询重评」双保险（ATI 经验教训：期望≠实际才动作），事件错过 300ms 内自愈；显示后当场校正层级（置底不再闪现在课件前 ~1s）；③ swipe 滑动切换模式实装：滚轮 / 触摸横滑翻页 + 三次缓出滑入动画，纯数学层 SwipeMotion 可无头测试；④ 窗口设置小幕布新增桌面装饰（底部任务栏 + 左侧桌面图标），预览更直观；⑤ 修幕布收起图标乱跑 / 出界：Canvas 子元素 Bounds.X/Y 恒为 (0,0)，不能作插值基准——改自维护 _collapsedCurrent，真实窗口拖动 / 开合收起时幕布实时跟随，弹窗缩放后幕布重排；⑥ 设置页「呈现模式」重做：原下拉框因 0.10-dev 防御代码把 swipe 强制弹回（无法选中），换成「上方动画幕布 + 下方三选一卡片」——卡包模式选中即写配置并即时切换主窗呈现，窗口模式点击只播形态演示（从普通模式变换而来的槽位插值动画，0.55s 三次缓出），侧边栏模式禁用占位；四个选项卡各带竖长方形形态缩略图。顺手：主工程排除 verification/**（测试工程 obj 的 AssemblyInfo 被 glob 进主程序集导致 CS0579） |
| **0.10.2-dev** | 窗口设置独立弹窗：原先散在主设置页的尺寸 / 位置 / 层级 / 显示策略 / 收起图标参数集中到「打开窗口设置…」独立窗口；弹窗顶部新增「小幕布」——按屏幕工作区比例实时预览面板位置与大小（33ms 缓动跟随，收起态显示小图标），改动先在幕布上看到再落到真实窗口。主设置页窗口段落随之瘦身 |
| **0.10.2** | 三项修复与改进：① 正常态窗口位置钳制（整窗可见，位置被摆到屏外自动拉回——修「侧边展开后卡在屏幕右缘、无法缩小移动」；收起态小图标不受限，保留半露拖动手感）；② 修「时间卡 ↔ 课表卡切换后窗口尺寸只变大不恢复」（课表专用尺寸切出后恢复主尺寸）；③ 课表卡新增「字体缩放」设置（70%–180%，设置页课表页签，即时生效） |
| **0.10.1** | 拖动根治（研究 ATI 思路独立实现）：拖动基准改「指针屏幕像素 − 按下偏移」（消除窗口内坐标引起的正反馈振荡，即拖动时图标来回跳）；位置走渲染帧同步提交（acrylic 下背景错位抖动）；拖动期抑制置底校正与归位计时器（拖动时桌面闪烁 / 停一下就跳）；Stopwatch 节流兜底；启动 1s 稳定期 + 到点补报（治重启跳错位）；拖动中钳制不出屏 |
| **0.10-dev**（ClassSidePocket） | 整体重构：SideBar→Pocket、业务单元统一为 Card、消息总线 PocketBus；呈现模式框架（normal 完整实现）；配置 v6（id 变更 + 旧配置导入）；v7 通知「每节课下课循环提醒」；v8 新增课表卡（ATI 课表栏经验教训）+ 通知与 AI 设置合并为「卡片设置」+ 全新磨砂玻璃图标 |
| **0.9.x**（ClassIsland.Sidebar） | 初版侧边栏：时间 / 快捷方式 / 控制面板起步，逐步加入 AI 问答、通知事项、收起态、置顶 / 置底层级、显示策略三态、紧凑模式与提醒提供方；配置结构演进 v1→v5，止于 0.9.6d |

<details>
<summary><b>彩蛋</b>（仅 AIIsland 2.0.0.0+ 用户可见）</summary>

**虚拟形象 PockAi 正在设计中，敬请期待。**

</details>

---

## 参考与致谢

本项目从以下项目中受益良多，在此致谢：

| 参考对象 | 作者 | 开源协议 | 参考内容 |
|---|---|---|---|
| [AdvancedTimeIsland](https://github.com/inf2147483647/AdvancedTimeIsland) | inf2147483647 | GPL-3.0 | 悬浮窗拖动 / 层级控制 / 课表栏的设计思路（仅阅读思路，未复制任何代码） |
| [ClassIsland](https://github.com/ClassIsland/ClassIsland) 官方与[插件 API 文档](https://docs.classisland.tech/) | HelloWRC 与 ClassIsland 团队 | 本体 GPL-3.0 / PluginSdk LGPL-3.0 | 插件 SDK、设置页体系、提醒系统接入方式 |
| [AIIsland](https://github.com/qbw101/aiisland) | 仇博文（qbw101） | GPL-3.0 | AI 配置跟随（兼容读取其 aisettings.json）、公开 API 与增强接口、AI 功能形态参考 |

> **特别鸣谢 [qbw101](https://github.com/qbw101)**
>
> - **API 支持**：流式、视觉、语音识别、Agent 任务等接口的大力支持，思考过程、语音输入与任务投递由此实现；
> - **界面**：[PR #1](https://github.com/Max70941/ClassSidePocket/pull/1) 细修 PockAi 界面（白字跟随主题、输入框自动换行），重构整套桌面卡片 UI；
> - **AiAgent 联动**：经增强接口，工具、工作区、审批真正接到岛上助手执行。

> **许可边界声明**：上述 GPL 项目仅作思路阅读与格式兼容，本插件未复制其任何代码。本项目**主动选择**以 **GPL-3.0** 发布，与 ClassIsland 宿主生态保持一致；完整协议文本见仓库 [LICENSE](LICENSE) 文件。

---

## 致开发者朋友 🐾

（耳朵竖起来）首先，真诚感谢每一位关注、使用、支持 ClassSidePocket 的朋友呜～ **提笔（~~实际上是提 Ai~~）之前仅有个位数下载量**的这个口袋，现在能被你们看到、用上、反馈问题——真的已经很满足了（尾巴开心地摇了摇）awa

**我们非常欢迎：**

- 提出功能建议、使用反馈与 Bug 报告（带上 ClassIsland 日志的话会更谢谢喵）
- 交流开发思路、相互学习、共同探讨 ClassIsland 插件的更多可能 awa
- 在后续 SDK 开放后，一起共建卡片生态！(ฅ'ω'ฅ)

**但同时有一点小小的恳求 (っ˘ω˘c)：** 暂时不要在目前的开源代码基础上制作衍生程序哦——比如：基于本项目代码新增自己的卡片、调用 Pocket 的界面 / 服务去链接自己的组件之类的。

不是不信任诸位啦……只是本项目目前**仅处于初步公测阶段**，架构和接口都还在快速迭代打磨，很多设计还没有定型 TwT。这时候基于现有代码做衍生的话，很容易在后续版本的大幅调整后变成难以维护的“烂尾工程”——那样你呜呜、窝也呜呜，对双方都是负担呜 (´；ω；`)

**请放心，共建的大门一定会打开喵！** 在后续版本趋于稳定之后，本项目将开源正式的插件 SDK 与开发教程，到时候诚挚欢迎诸位开发者基于完善的接口一起共建卡片与扩展生态——让这个口袋装下更多好东西 awa

~~（画饼ing）~~ 而在众多功能完善打磨过后，我们甚至还可以开放 **CIPX 插件编写**——正好是“插件中的插件”（听说 HelloWRC大大 已经把这条路留好了喵）。到时候任何人都能为 Pocket 写上自己的卡片，把这个口袋塞进更多奇思妙想——**发挥你的想象力，解决你的痛点！** awa

**（尾巴期待地晃了晃）另外——如果有同道中人想一起把项目做大，欢迎直接联系窝！** 不必是大佬：会用 AI Agent 就算数，能帮忙测试、提想法、整理文档同样欢迎；当然，欢迎各路大佬带飞喵 (ฅ'ω'ฅ)

再次感谢理解与支持，愿我们共同把这个项目做好呜～

---

## 代码来源说明

本项目代码由 AI Agent 生成。作者负责提供设计思路与功能需求，并进行测试反馈与验收；AI 生成的代码可能存在缺陷或不符合预期的实现，**请自行甄别代码质量**，使用或参考本项目代码时请自行评估相关风险。如发现明显问题，欢迎通过 issue 或讨论区反馈。
