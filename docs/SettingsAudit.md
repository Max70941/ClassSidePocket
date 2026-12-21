# ClassSidePocket 设置逐项检查

本次检查覆盖主设置、四个卡片标签、独立窗口设置以及卡片内的 AI 弹层。测试使用 Avalonia Headless、模拟数据和独立配置目录，未连接用户的 ClassIsland，未发出在线 AI 请求。

## 检查方法

下表的 77 个控件在新版和旧版各跑一遍。每个控件均检查 320、570、860 三种宽度的可见性与水平边界。修改后读取 Settings.json，再用读回的配置重新创建设置页，核对控件值。自动保存项逐项验证写入，AI 项按「保存 AI 设置」后一起验证。课表开关在两页各有一个入口，分别计入。

两套布局的 77 项检查均通过。其中 62 项执行了相关渲染或离线逻辑测试，15 项的最终效果仍需真实宿主确认。「实测」表示运行了相关控件、渲染或离线逻辑，具体覆盖见最后一列。「宿主」表示已核对调用路径，需在 ClassIsland 中进一步验证。下表未穷举每个下拉框的全部组合。


## 设置页动效与按钮

在 Avalonia Fluent 和 FluentAvalonia 两套主题中，检查三档动画、分组快速收放、连续切页、窗口缩放后的指示线位置和明暗主题图标颜色。鼠标与键盘事件覆盖按下、拖出取消、松开触发、禁用、空格、回车和引导快捷键。宿主逐项入场只检查华丽档样式是否启用，实际播放由 ClassIsland 提供。系统图片选择器和桌面合成仍需实机检查。

## 主设置

| 设置 | 保存字段 | 效果 | 验证内容 |
|---|---|---|---|
| 卡包翻页渐变 | `SwipeLayeredGradient` | 实测 | 验证开启时淡入，关闭后保持不透明 |
| 侧边栏宽度 | `SidebarWidth` | 实测 | 展开到指定宽度，收起后保留把手，主窗尺寸保持独立 |
| 主题 | `Appearance.Theme` | 实测 | 深色和浅色画刷切换，系统与宿主跟随需在真机确认 |
| 亚克力磨砂 | `Appearance.UseAcrylic` | 实测 | 点击开关、恢复原值及透明回退，原生 Windows 桌面合成需真机确认 |
| 背景图片模糊 | `Appearance.BlurAmount` | 实测 | PocketWindow.ApplyBackgroundImage 按设置计算图片模糊半径 |
| 底色透明度 | `Appearance.Opacity` | 实测 | 透明端点及主题背景，合成器的视觉强度需真机确认 |
| 高分辨率适配 | `Appearance.HighDpiProfile` | 实测 | 大屏输入字号与字重，时间卡片使用自己的字号 |
| 托盘菜单 | `TrayIconEnabled` | 宿主 | ApplyTraySettings 注册或移除托盘项 |
| 基准字号 | `Typography.FontSize` | 实测 | ApplyTypography 刷新窗口及各级字体资源 |
| 字体颜色 | `Typography.FontColor` | 实测 | 打开原生取色器、切换三个标签并点选色谱，验证六位颜色和八位透明色、保存后回读、无效值处理、跟随主题及主次文字画刷 |
| 时间卡片 | `Features.Clock` | 实测 | 关闭当前主卡后切换到其他已启用卡片 |
| 快捷方式卡片 | `Features.Shortcuts` | 实测 | ShortcutsCard.IsEnabled 与窗口枚举 |
| 控制面板卡片 | `Features.Panel` | 实测 | PanelCard.IsEnabled 与窗口枚举 |
| AI 问答卡片 | `Features.Ai` | 实测 | 后端和 PockAi 启用条件组合，传统问答与 PockAi 互斥 |
| 通知事项卡片 | `Features.Notices` | 实测 | NoticesCard.IsEnabled 与窗口枚举 |
| 课表卡片（主页） | `Features.Timetable` | 实测 | 与卡片设置页同步，重新进入保持一致 |

## 通用

| 设置 | 保存字段 | 效果 | 验证内容 |
|---|---|---|---|
| 每节课下课提示 | `Reminder.EnableClassEndNotice` | 宿主 | NoticesCard 收到下课事件后判断是否新增提醒 |
| 下课提示延迟 | `Reminder.DelayMinutes` | 宿主 | 下课后立即触发或启动分钟计时器 |
| 重复次数 | `Reminder.RepeatCount` | 宿主 | 提醒完成后按剩余次数重播，另测非法输入保留原值 |
| 每遍停留 | `Reminder.DisplaySeconds` | 宿主 | 0 沿用通知时长，实际单次显示至少 2 秒 |
| 截止节次 | `Reminder.StopAfterPeriod` | 宿主 | 超过设定节次后停止，0 为全天 |
| 提示文字 | `Reminder.Text` | 宿主 | 发送前将 {period} 换成当前节次 |
| 显示时钟 | `Clock.ShowClock` | 实测 | 关闭和恢复时钟、关联日期 |
| 24 小时制 | `Clock.Use24Hour` | 实测 | 切换格式，具体钟点由运行时间决定 |
| 显示秒 | `Clock.ShowSeconds` | 实测 | 核对显示文本的时间分隔符数量 |
| 显示日期 | `Clock.ShowDate` | 实测 | 关闭日期后仍可单独显示星期 |
| 显示星期 | `Clock.ShowWeekday` | 实测 | 日期和星期均关闭时隐藏文字行 |
| 显示天气 | `Clock.ShowWeather` | 实测 | 以模拟天气核对显隐，未联网获取天气 |
| 时钟字号 | `Clock.FontSize` | 实测 | 核对时钟文字的实际字号 |
| 日期字号 | `Clock.DateFontSize` | 实测 | 核对日期文字的实际字号 |
| 天气字号 | `Clock.WeatherFontSize` | 实测 | 核对天气文字的实际字号 |

## 通知与提醒

| 设置 | 保存字段 | 效果 | 验证内容 |
|---|---|---|---|
| 通知动画 | `Notice.Animation` | 实测 | NoticesCard 切换动画后分别检查整段文本和逐字显示 |
| 动画速度 | `Notice.Speed` | 实测 | 实测不同速度下逐字显示的字数，核对滚动速度的计算 |
| 通知条 | `Notice.ShowTicker` | 实测 | 有消息且当前不在通知卡时按开关显示 |
| 发送提醒 | `Notice.SendToClassIsland` | 宿主 | 发布通知和下课提示时判断是否调用 ClassIsland |
| 提醒显示时长 | `Notice.DisplaySeconds` | 宿主 | 传给提醒系统，限制为 2–120 秒 |
| 默认循环截止节次 | `Notice.DefaultStopAfterPeriod` | 实测 | NoticeReminderEvaluator 根据节次决定是否继续提醒 |
| 全屏遮罩 | `Notice.UseMask` | 宿主 | 由 ClassIslandNotifier 传入宿主提醒请求 |
| 岛上组件轮换 | `Notice.IslandRotateSeconds` | 宿主 | PocketNoticesComponent 按设置间隔轮换多条通知 |

## AI 问答

| 设置 | 保存字段 | 效果 | 验证内容 |
|---|---|---|---|
| AI 数据来源 | `Ai.Backend` | 实测 | 检查后端选择、直连启用条件及离线接口匹配，未发送在线请求 |
| 启动检测 | `Ai.DetectAiIslandOnStartup` | 宿主 | PocketPlugin 启动时按开关检测 AIIsland |
| PockAi 开关 | `Ai.PockAi.Enabled` | 实测 | 直连、版本与启用状态组合，卡片显示与隐藏 |
| Agent 思考强度 | `Ai.PockAi.ReasoningLevel` | 实测 | 高强度保存及离线接口参数映射，真实推理依赖模型 |
| 联网搜索 | `Ai.AllowWebSearch` | 实测 | 三态值映射，离线核对接口参数，未执行联网检索 |
| 接口地址 | `Ai.Endpoint` | 实测 | 在自定义后端离线解析模拟地址，未发送请求 |
| API Key | `Ai.ApiKey` | 实测 | 离线解析模拟密钥，未进行线上鉴权，配置文件含明文 |
| 模型 | `Ai.Model` | 实测 | 离线解析自定义模型，直连使用 AIIsland 模型 |
| 系统提示词 | `Ai.SystemPrompt` | 实测 | 未保存草稿切换布局后保留，写入请求路径已核对 |
| 单日额度 | `Ai.DailyTokenLimit` | 实测 | 允许等于限额，拒绝超出限额 |
| 每月额度 | `Ai.MonthlyTokenLimit` | 实测 | 关闭日限额后单独验证月限额拦截 |
| 解锁方式 | `Ai.UnlockMode` | 实测 | 无锁、共用管理密码、独立 PIN，缺失或错误密码拦截 |
| 可用时间 | `Ai.UnlockMinutes` | 实测 | 按保存值解锁并核对剩余秒数，未等待完整的 15 分钟 |

## 课表

| 设置 | 保存字段 | 效果 | 验证内容 |
|---|---|---|---|
| 课表卡片（课表页） | `Features.Timetable` | 实测 | 修改后主页开关同步，恢复外观不重置此项 |
| 课表宽度 | `Timetable.TimetableWidth` | 实测 | 普通和卡包模式取专用宽度，独立窗口优先使用已有记录 |
| 课表高度 | `Timetable.TimetableHeight` | 实测 | 普通和卡包模式取专用高度 |
| 课表字号缩放 | `Timetable.FontScale` | 实测 | TimetableCard.BuildDeps 对课表字号应用倍率 |
| 当前行进度条 | `Timetable.ShowProgress` | 实测 | 当前课程和课间分别测试开关，验证进度变化 |
| 课间休息行 | `Timetable.ShowBreakRows` | 实测 | 用模拟档案测试显示、隐藏和缺失课间时自动补行，真实课表需宿主 |
| 课间倒计时 | `Timetable.ShowBreakCountdown` | 实测 | 用模拟行验证倒计时与进度条可独立开关，课程剩余时间不受影响 |
| 隐藏已结束课程 | `Timetable.HideFinishedLessons` | 实测 | 只过滤当天已结束的行 |
| 科目显示 | `Timetable.NameStyle` | 实测 | 用模拟行验证课程简称和课间全称，缺少简称时回退路径已核对 |
| 明天课表 | `Timetable.TomorrowMode` | 实测 | 模拟从不显示、放学后、今日空表三种分支，真实档案需宿主 |

## 窗口设置

| 设置 | 保存字段 | 效果 | 验证内容 |
|---|---|---|---|
| 最简大小模式 | `CompactMode` | 实测 | 时间卡片切入紧凑尺寸，离开后恢复 |
| 正常宽度 | `Width` | 实测 | 标准窗口及调整后尺寸，窗口模式单独记忆 |
| 正常高度 | `Height` | 实测 | 标准窗口及调整后尺寸，侧边栏按工作区计算 |
| 最简宽度 | `CompactWidth` | 实测 | 160 宽时精简标题区域 |
| 最简高度 | `CompactHeight` | 实测 | 120 高时隐藏放不下的日历 |
| 窗口 X | `Left` | 实测 | 自由定位、清空后自动靠右 |
| 窗口 Y | `Top` | 实测 | 自由定位、清空后垂直居中 |
| 窗口层级 | `Layer` | 宿主 | 应用到主窗和独立卡片，置底与宿主联动需真机 |
| 显示策略 | `DisplayMode` | 宿主 | DisplayPolicyService 读取常显、跟随或自定义策略 |
| 上课时行为 | `ClassBehavior` | 宿主 | 仅自定义模式开放编辑，上课时按策略显示、隐藏或收边 |
| 位置模式 | `PositionMode` | 实测 | 自由定位和磁吸切换，磁吸时禁用手动坐标 |
| 右侧留白 | `SnapOffsetX` | 实测 | 偏移增加 10 像素，窗口向左移动 10 像素 |
| 磁吸顶边 | `SnapTop` | 实测 | 验证固定顶边，留空按现有高度处理 |
| 锁定位置 | `LockPosition` | 实测 | 验证锁定状态阻止拖动，双击展开路径已核对 |
| 收起图标大小 | `CollapsedSize` | 实测 | 收起并检查窗口尺寸，独立卡片同步路径已核对 |

## 其他设置、操作和边界

| 入口 | 验证范围 |
|---|---|
| 旧版设置与返回新版 | 实测共享布局、打开的窗口同步切换、选中标签与 AI 草稿保留，锁定状态保持 |
| 呈现模式 | 实测普通、卡包、窗口、侧边栏的保存与切换。独立窗口保留各自尺寸，侧边栏可收回及展开 |
| 字体选择 | 实测选择系统字体后写入配置。核对跟随宿主和缺少字体时保留原配置的逻辑 |
| 导入背景、示例背景、清除 | 实测生成示例图片、保存路径与清除。系统选择器仅核对文件筛选和本地路径处理 |
| 恢复默认外观 | 实测重置外观和字体，保留卡片开关 |
| 重走引导 | 核对 ShowOobe 调用，未重置用户的首次引导 |
| 打开窗口设置、应用大小与位置、应用课表尺寸 | 实测打开、调用按钮和保存。特殊模式的尺寸优先级见对应字段 |
| 实验性 AI 工具调用 | 开发占位，控件禁用，不写入配置 |
| 读 AIIsland 状态、打开设置、打开助手 | 核对条件和失败反馈的代码。使用本地 AIIsland 2.1.0-alpha.52 做离线接口测试，未启动助手 |
| 解锁设置、管理密码和单独 PIN | 实测正确和错误输入、缺少 PIN、额度错误、清除与撤销。校验失败时 AI 草稿不写入共享配置 |
| 卡片内 Markdown、放大倍数 | 实测保存，核对回复渲染和窗口倍率读取。侧边栏不放大 |
| 卡片内截屏、语音、Agent | 实测关闭和恢复按钮，Agent 同步控制会话入口。未录音或截屏 |
| 拖入文件与追问 | 实测保存，另有本地附件、追问解析和呈现测试。未上传到在线服务 |
| 滚动与动效 | 实测窄窗堆叠、宽窗同行、折叠展开，以及卡片设置打开、关闭和中途重开 |

## 复测

在源码根目录运行下列命令。测试数据写入测试工程输出目录，API 合约检查另需本地 AIIsland 程序集。

```powershell
dotnet build ClassSidePocket.csproj -c Release
dotnet run --project verification/headless -c Release -- --cards --motion
dotnet run --project verification/headless -c Release -- --cards --motion --fluent-avalonia
dotnet run --project verification/headless -c Release -- --cards --audit --fluent-avalonia
dotnet run --project verification/headless -c Release -- --cards --audit
dotnet run --project verification/headless -c Release -- --cards --sample
dotnet run --project verification/headless -c Release -- verification/headless/bin/preview
dotnet run --project verification/pockettest -c Release
```
