using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Core.Models.Notification;
using ClassIsland.Shared;
using ClassSidePocket.Models;
using ClassSidePocket.Messaging;
using ClassSidePocket.Services.Notifications;

namespace ClassSidePocket.Cards;

/// <summary>
/// 通知事项卡片（事件）。可以输入文字，显示成滚动 / 打字机 + 滚动的条目，
/// 并一键发送到 ClassIsland 的提醒系统；每条事件右侧的「⋯」可以改时间或删除。
/// 底部的滚动通知条（ticker）由窗口托管，卡片通过 PocketBus 广播列表变化。
/// </summary>
public partial class NoticesCard : UserControl, ICard
{
    private readonly CardContext _ctx;
    private readonly List<NoticeVisual> _noticeVisuals = new();

    // 每条事件最近一次发出去的提醒，删除事件时一并收起
    private readonly Dictionary<string, NotificationRequest> _activeNotifications = new();

    // 下课提醒：延迟计时 + 重复显示
    private readonly DispatcherTimer _reminderDelayTimer = new();
    private readonly DispatcherTimer _reminderGapTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };

    private ClassEndReminder? _classEndReminder;

    private int _reminderPeriod;
    private int _reminderRepeatLeft;
    private int _reminderSeconds = 6;
    private string _reminderText = "";
    private NotificationRequest? _reminderRequest;

    /// <summary>
    /// 一条通知在界面上的动画状态。
    /// </summary>
    private sealed class NoticeVisual
    {
        public required NoticeItem Item { get; init; }
        public required TextBlock Text { get; init; }
        public required TranslateTransform Offset { get; init; }
        public required Border Host { get; init; }

        /// <summary>打字机已经显示到第几个字。</summary>
        public double CharProgress;

        /// <summary>横向滚动的偏移量。</summary>
        public double ScrollX;

        public double TextWidth;
        public bool Measured;
    }

    public NoticesCard(CardContext ctx)
    {
        _ctx = ctx;
        InitializeComponent();
        TryStartClassEndReminder();

        _reminderDelayTimer.Tick += OnReminderDelayTick;
        _reminderGapTimer.Tick += OnReminderGapTick;
    }

    public string Id => "notices";
    public int LegacyIndex => 4;
    public string Title => "通知";
    public string Subtitle => "";
    bool ICard.IsEnabled => _ctx.Plugin.Settings.Features.Notices;
    bool ICard.PreferCompact => true;
    Control ICard.Content => this;

    public string? StatusHint => null;

    public void OnActivated() => BuildNotices();

    public void OnDeactivated()
    {
    }

    public void OnTick()
    {
        // 0.10.6-dev：构造期课程服务未就绪时随秒级 Tick 周期补建（对齐 DisplayPolicyService
        // 的惰性重试口径）。服务就绪后 _classEndReminder 非 null，这里是零开销短路；
        // 之前只靠 ReloadSettings 补建，用户不动设置的话晚注册的服务永远接不上，下课提醒哑掉。
        if (_classEndReminder is null)
        {
            TryStartClassEndReminder();
        }
    }

    /// <summary>
    /// 动画帧：驱动列表内每条通知的打字机 / 滚动动画。
    /// </summary>
    public void OnAnimationTick(double speed)
    {
        var settings = _ctx.Plugin.Settings.Notice;
        var clamped = Math.Clamp(settings.Speed, 0.3, 3.0);

        foreach (var visual in _noticeVisuals)
        {
            AnimateNotice(visual, settings.Animation, clamped);
        }
    }

    public void ReloadSettings()
    {
        // 0.10.6-dev：构造期课程服务未就绪时随重载补建（与 DisplayPolicyService 惰性重试口径一致）
        if (_classEndReminder is null)
        {
            TryStartClassEndReminder();
        }

        BuildNotices();
    }

    public void OnShutdown() => DisposeReminders();

    #region 列表

    private void BuildNotices()
    {
        NoticeList.Children.Clear();
        _noticeVisuals.Clear();

        var notices = _ctx.Plugin.Settings.Notices;

        if (notices.Count == 0)
        {
            NoticeList.Children.Add(new TextBlock
            {
                Text = "暂无通知\n在下方输入内容即可发布",
                FontSize = _ctx.GetFontSize("SidebarFontSmall"),
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 24, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = _ctx.GetBrush("SidebarSubtleBrush")
            });
        }
        else
        {
            foreach (var item in notices)
            {
                if (NoticeList.Children.Count > 0)
                    NoticeList.Children.Add(new Border
                    {
                        Height = 1,
                        Margin = new Thickness(4, 0),
                        Background = _ctx.GetBrush("SidebarBorderBrush")
                    });
                NoticeList.Children.Add(CreateNoticeCard(item));
            }
        }

        _ctx.Bus.Publish(new NoticesChangedMessage(notices.Count));
    }

    /// <summary>
    /// 列表项时间旁边的循环提醒徽标：生效中显示短摘要（⟳到第 N 节 等），
    /// 非每日通知过期后显示「提醒已结束」，未启用循环提醒返回空串。
    /// </summary>
    private string BuildLoopBadge(NoticeItem item)
    {
        var defaults = _ctx.Plugin.Settings.Notice;
        var mode = (NoticeEndMode)item.EndMode;
        var value = item.EndValue;
        if (mode == NoticeEndMode.FollowDefault)
        {
            // 跟随默认且默认节数为 0 = 未启用循环提醒，不显示徽标
            if (defaults.DefaultStopAfterPeriod <= 0)
            {
                return "";
            }

            mode = NoticeEndMode.UntilPeriod;
            value = defaults.DefaultStopAfterPeriod.ToString();
        }

        if (string.IsNullOrEmpty(value))
        {
            return "";
        }

        var today = DateTime.Now.ToString("yyyy-MM-dd");
        if (!item.RepeatDaily && item.ReminderDate.Length > 0 && item.ReminderDate != today)
        {
            return " · 提醒已结束";
        }

        return " " + NoticeReminderEvaluator.DescribeShort(mode, value);
    }

    private Control CreateNoticeCard(NoticeItem item)
    {
        var offset = new TranslateTransform();
        var text = new TextBlock
        {
            Text = item.Text,
            FontSize = _ctx.GetFontSize("SidebarFontNormal"),
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.NoWrap,
            Foreground = _ctx.GetBrush("SidebarForegroundBrush")
        };
        text.RenderTransform = offset;

        // 用一个固定高度的裁剪容器包住文字，动画就在它里面横向移动
        var clip = new Border
        {
            Height = Math.Max(20, Math.Ceiling(text.FontSize * 1.5)),
            ClipToBounds = true,
            Child = text
        };

        var time = new TextBlock
        {
            Text = item.DisplayTime + BuildLoopBadge(item),
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = _ctx.GetFontSize("SidebarFontClock"),
            Margin = new Thickness(0, 3, 0, 0),
            Foreground = _ctx.GetBrush("SidebarSubtleBrush")
        };

        var left = new StackPanel { Children = { clip, time }, Margin = new Thickness(12, 0, 0, 0) };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(new Border
        {
            Background = _ctx.GetBrush("AccentBrush"), Width = 3, CornerRadius = new CornerRadius(2),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4)
        });
        grid.Children.Add(left);

        var menu = new Button
        {
            Content = "⋯",
            Classes = { "icon" },
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 0)
        };
        ToolTip.SetTip(menu, "编辑通知：事项 / 时间 / 提醒持续 / 删除");
        menu.Click += (_, e) =>
        {
            e.Handled = true;
            OpenNoticeMenu(item);
        };
        Grid.SetColumn(menu, 1);
        grid.Children.Add(menu);

        var card = new Border
        {
            Padding = new Thickness(5, 12, 3, 12),
            CornerRadius = new CornerRadius(6),
            Child = grid,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        ToolTip.SetTip(card, "点击发送到 ClassIsland 提醒");
        card.Classes.Add("notice");

        card.PointerPressed += (_, e) =>
        {
            // 点「⋯」按钮时不要顺手把事件发出去
            if (e.Source is Visual visual && visual.FindAncestorOfType<Button>(true) is not null)
            {
                return;
            }

            SendNotice(item);
        };

        _noticeVisuals.Add(new NoticeVisual
        {
            Item = item,
            Text = text,
            Offset = offset,
            Host = clip,
            // 纯滚动模式直接从完整文字开始
            CharProgress = _ctx.Plugin.Settings.Notice.Animation == NoticeAnimation.Scroll ? item.Text.Length : 0
        });

        return card;
    }

    #endregion

    #region 事件菜单：事项 / 时间 / 提醒持续 / 明天仍然提醒

    private void OpenNoticeMenu(NoticeItem item)
    {
        OpenNoticeEditor(item);
    }

    /// <summary>
    /// 通知事项的「简洁设置」弹层：事项文字、时间、下课循环提醒的结束条件（三选一）、
    /// 「明天仍然提醒」开关。删除放弹层的附加按钮，手动发送放表单里的按钮。
    /// </summary>
    private void OpenNoticeEditor(NoticeItem item)
    {
        var body = new StackPanel { Spacing = 6 };

        var (textControl, getText) = _ctx.Sheets.TextField("事项", item.Text);
        body.Children.Add(textControl);

        var (timeControl, getTime) = _ctx.Sheets.TextField("时间（HH:mm，留空 = 使用创建时间）", item.Time, "08:30");
        body.Children.Add(timeControl);

        body.Children.Add(_ctx.Sheets.Section("提醒持续时间"));
        body.Children.Add(_ctx.Sheets.Hint("每节课下课都提醒一次这件事，直到所选的结束条件为止。"));

        var defaults = _ctx.Plugin.Settings.Notice;
        var followSummary = defaults.DefaultStopAfterPeriod > 0
            ? NoticeReminderEvaluator.Describe(NoticeEndMode.UntilPeriod, defaults.DefaultStopAfterPeriod.ToString())
            : "不启用循环提醒";

        var modeCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 30,
            FontSize = 12
        };
        modeCombo.Items.Add(new ComboBoxItem { Content = new TextBlock { Text = $"跟随设置页默认（{followSummary}）", FontSize = 12 } });
        modeCombo.Items.Add(new ComboBoxItem { Content = new TextBlock { Text = "直到第 ___ 节课（0 = 全天都提醒）", FontSize = 12 } });
        modeCombo.Items.Add(new ComboBoxItem { Content = new TextBlock { Text = "在 ___ 节课后结束", FontSize = 12 } });
        modeCombo.Items.Add(new ComboBoxItem { Content = new TextBlock { Text = "直到 ___ 前（HH:mm）", FontSize = 12 } });
        // SelectedIndex 必须在 Items 填好之后再设：空集合上设置会被重置回 -1
        modeCombo.SelectedIndex = Math.Clamp(item.EndMode, 0, 3);

        // 结束值输入：节数框 / 时刻框按所选模式切换显示
        var periodBox = new TextBox
        {
            Text = item.EndMode is 1 or 2 ? item.EndValue : "",
            FontSize = 12,
            MinHeight = 30,
            Padding = new Thickness(8, 4),
            Watermark = "5"
        };
        periodBox.KeyDown += (_, e) =>
        {
            if (e.Key is >= Key.D0 and <= Key.D9 || e.Key is >= Key.NumPad0 and <= Key.NumPad9 ||
                e.Key is Key.Back or Key.Delete or Key.Left or Key.Right or Key.Tab or Key.Home or Key.End)
            {
                return;
            }

            e.Handled = true;
        };

        var timeBox = new TextBox
        {
            Text = item.EndMode == 3 ? item.EndValue : "",
            FontSize = 12,
            MinHeight = 30,
            Padding = new Thickness(8, 4),
            Watermark = "12:00"
        };

        var valuePanel = new StackPanel { Spacing = 3 };
        void UpdateValueRow()
        {
            valuePanel.Children.Clear();
            switch (modeCombo.SelectedIndex)
            {
                case 1:
                case 2:
                    valuePanel.Children.Add(_ctx.Sheets.Label("节数（0 - 20）"));
                    valuePanel.Children.Add(periodBox);
                    break;
                case 3:
                    valuePanel.Children.Add(_ctx.Sheets.Label("时刻（HH:mm）"));
                    valuePanel.Children.Add(timeBox);
                    break;
                default:
                    // 跟随默认：不用填值
                    break;
            }
        }

        modeCombo.SelectionChanged += (_, _) => UpdateValueRow();
        body.Children.Add(modeCombo);
        UpdateValueRow();
        body.Children.Add(valuePanel);

        var (dailyCheck, getDaily) = _ctx.Sheets.CheckField("明天仍然提醒（今天的循环结束后，明天继续按同样的条件提醒）",
            item.RepeatDaily);
        body.Children.Add(dailyCheck);

        body.Children.Add(_ctx.Sheets.Buttons(
            ("立即发送一次提醒", () =>
            {
                _ctx.Sheets.Close();
                SendNotice(item);
            })));

        _ctx.Sheets.Open("通知设置", body, () =>
        {
            // ---- 事项 ----
            item.Text = getText();
            if (string.IsNullOrWhiteSpace(item.Text))
            {
                _ctx.SetStatus("事项内容不能为空");
                return;
            }

            // ---- 时间 ----
            var timeValue = getTime();
            if (timeValue.Length > 0 && !TimeSpan.TryParse(timeValue, out _))
            {
                _ctx.SetStatus("时间格式要像 08:30");
                return;
            }

            item.Time = timeValue;

            // ---- 提醒持续 ----
            item.EndMode = modeCombo.SelectedIndex;
            switch (modeCombo.SelectedIndex)
            {
                case 1:
                case 2:
                    if (!int.TryParse(periodBox.Text?.Trim(), out var periods) || periods is < 0 or > 20)
                    {
                        _ctx.SetStatus("节数要填 0 - 20 的数字");
                        return;
                    }

                    item.EndValue = periods.ToString();
                    break;
                case 3:
                    if (!TimeSpan.TryParse(timeBox.Text?.Trim(), out _))
                    {
                        _ctx.SetStatus("结束时刻格式要像 12:00");
                        return;
                    }

                    item.EndValue = timeBox.Text?.Trim() ?? "";
                    break;
                default:
                    item.EndValue = "";
                    break;
            }

            // ---- 明天仍然提醒 ----
            item.RepeatDaily = getDaily();

            _ctx.Plugin.SaveSettings();
            _ctx.Sheets.Close();
            BuildNotices();
            _ctx.SetStatus("通知已更新");
        }, extraText: "删除事件", onExtra: () =>
        {
            _ctx.Sheets.Close();
            DeleteNotice(item);
        });
    }

    /// <summary>
    /// 删除事件，并把已经发到 ClassIsland 的提醒一起收掉。
    /// </summary>
    private void DeleteNotice(NoticeItem item)
    {
        if (_activeNotifications.Remove(item.Id, out var request))
        {
            ClassIslandNotifier.Cancel(request);
        }

        _ctx.Plugin.Settings.Notices.Remove(item);
        _ctx.Plugin.SaveSettings();
        BuildNotices();
        _ctx.SetStatus("已删除事件，相关提醒也已收起");
    }

    #endregion

    #region 发布 / 发送

    private void AddNotice_OnClick(object? sender, RoutedEventArgs e) => PublishNotice();

    private void NoticeInput_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            e.Handled = true;
            PublishNotice();
        }
    }

    private void PublishNotice()
    {
        var text = NoticeInputBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            _ctx.SetStatus("先写点内容");
            return;
        }

        NoticeInputBox.Text = "";
        AddNotice(text, _ctx.Plugin.Settings.Notice.SendToClassIsland);
    }

    /// <summary>
    /// 新增一条通知事项。send 为 true 时同时发到 ClassIsland 提醒系统。
    /// </summary>
    private void AddNotice(string text, bool send)
    {
        var item = new NoticeItem { Text = text };
        _ctx.Plugin.Settings.Notices.Insert(0, item);

        // 事件列表只保留最近 60 条，避免越积越多
        while (_ctx.Plugin.Settings.Notices.Count > 60)
        {
            _ctx.Plugin.Settings.Notices.RemoveAt(_ctx.Plugin.Settings.Notices.Count - 1);
        }

        _ctx.Plugin.SaveSettings();
        BuildNotices();

        // 发布说明里带上默认的下课循环提醒（若启用），让用户知道这条通知会随课表反复提醒
        var loopNote = _ctx.Plugin.Settings.Notice.DefaultStopAfterPeriod > 0
            ? $"，每节课下课提醒直到第 {_ctx.Plugin.Settings.Notice.DefaultStopAfterPeriod} 节课"
            : "";
        _ctx.SetStatus((send ? "已发布，并发送到 ClassIsland 提醒" : "已发布") + loopNote);

        if (send)
        {
            SendNotice(item);
        }
    }

    private void SendNotice(NoticeItem item)
    {
        var settings = _ctx.Plugin.Settings.Notice;
        if (!settings.SendToClassIsland)
        {
            _ctx.SetStatus("已在设置里关闭「发送到 ClassIsland 提醒」");
            return;
        }

        if (!ClassIslandNotifier.TrySend(item.Text, settings.DisplaySeconds, settings.UseMask,
                out var request, out var error))
        {
            _ctx.SetStatus($"发送失败：{error}");
            return;
        }

        TrackNotification(item.Id, request);
        _ctx.SetStatus("已发送到 ClassIsland 提醒");
    }

    private void TrackNotification(string id, NotificationRequest? request)
    {
        if (request is null)
        {
            return;
        }

        if (_activeNotifications.Remove(id, out var previous))
        {
            ClassIslandNotifier.Cancel(previous);
        }

        _activeNotifications[id] = request;
        request.Completed += (_, _) => _activeNotifications.Remove(id);
    }

    #endregion

    #region 动画

    private static void AnimateNotice(NoticeVisual visual, NoticeAnimation animation, double speed)
    {
        var width = visual.Host.Bounds.Width;
        if (width <= 2)
        {
            return;
        }

        // 打字机阶段：逐字显示，显示完再进滚动
        if (animation == NoticeAnimation.TypewriterScroll && visual.CharProgress < visual.Item.Text.Length)
        {
            visual.CharProgress += 0.9 * speed;
            var count = Math.Min(visual.Item.Text.Length, (int)visual.CharProgress);
            visual.Text.Text = visual.Item.Text[..count];
            return;
        }

        if (visual.Text.Text != visual.Item.Text)
        {
            visual.Text.Text = visual.Item.Text;
        }

        if (!visual.Measured)
        {
            visual.Text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            visual.TextWidth = visual.Text.DesiredSize.Width;
            visual.Measured = true;
            visual.ScrollX = width;
        }

        // 文字没超出容器就不用滚
        if (visual.TextWidth <= width)
        {
            visual.Offset.X = 0;
            return;
        }

        visual.ScrollX -= 1.4 * speed;
        if (visual.ScrollX < -visual.TextWidth - 12)
        {
            visual.ScrollX = width;
        }

        visual.Offset.X = visual.ScrollX;
    }

    #endregion

    #region 下课提示

    /// <summary>
    /// 订阅课程服务的课间事件。宿主服务不可用时安静跳过。
    /// </summary>
    private void TryStartClassEndReminder()
    {
        try
        {
            var lessons = IAppHost.GetService<ILessonsService>();
            _classEndReminder = new ClassEndReminder(lessons);
            _classEndReminder.ClassEnded += OnClassEnded;
        }
        catch
        {
            _classEndReminder = null;
        }
    }

    private void OnClassEnded(int period)
    {
        // 通知事项自己的「每节课下课循环提醒」与下课提示互相独立
        DispatchNoticeLoop(period);

        var reminder = _ctx.Plugin.Settings.Reminder;
        if (!reminder.EnableClassEndNotice)
        {
            return;
        }

        // StopAfterPeriod = 0 表示全天提示
        if (reminder.StopAfterPeriod > 0 && period > reminder.StopAfterPeriod)
        {
            return;
        }

        var delay = Math.Clamp(reminder.DelayMinutes, 0, 120);
        if (delay == 0)
        {
            ShowClassEndReminder(period);
            return;
        }

        // 下课后延迟 N 分钟再提示：先记下是哪一节课，到点再发
        _reminderPeriod = period;
        _reminderDelayTimer.Stop();
        _reminderDelayTimer.Interval = TimeSpan.FromMinutes(delay);
        _reminderDelayTimer.Start();
        _ctx.SetStatus($"第 {period} 节课下课，{delay} 分钟后提醒");
    }

    /// <summary>
    /// 通知事项的「每节课下课循环提醒」：遍历列表，每条按自己的结束条件判定，
    /// 该提醒的逐条发出（ClassIsland 提醒系统自己排队），并推进计数 / 日期状态。
    /// 与下面的「下课提示」（ReminderSettings）互相独立。
    /// </summary>
    private void DispatchNoticeLoop(int period)
    {
        var settings = _ctx.Plugin.Settings;
        if (!settings.Notice.SendToClassIsland)
        {
            return;
        }

        var now = DateTime.Now;
        var today = now.ToString("yyyy-MM-dd");
        var changed = false;
        var sent = 0;

        foreach (var item in settings.Notices)
        {
            // 跨天状态重置。非每日通知（RepeatDaily=false）过期后整体跳过：
            // 通知仍留在列表里，点卡片仍可手动发送，只是不再自动提醒。
            if (item.ReminderDate != today)
            {
                if (item.ReminderDate.Length > 0 && !item.RepeatDaily)
                {
                    continue;
                }

                item.ReminderDate = today;
                item.TodayRemindedCount = 0;
                changed = true;
            }

            var verdict = NoticeReminderEvaluator.Evaluate(item, settings.Notice, period, now);
            if (!verdict.ShouldRemind)
            {
                continue;
            }

            if (!ClassIslandNotifier.TrySend(item.Text, Math.Clamp(settings.Notice.DisplaySeconds, 2, 120),
                    settings.Notice.UseMask, out var request, out var error))
            {
                _ctx.SetStatus($"通知循环提醒发送失败：{error}");
                continue;
            }

            TrackNotification(item.Id, request);
            item.TodayRemindedCount++;
            changed = true;
            sent++;
        }

        if (changed)
        {
            _ctx.Plugin.SaveSettings();
            _ctx.SetStatus(sent > 0
                ? $"第 {period} 节课下课 · 已提醒 {sent} 条通知事项"
                : $"第 {period} 节课下课 · 循环提醒状态已更新");
        }
    }

    private void OnReminderDelayTick(object? sender, EventArgs e)
    {
        _reminderDelayTimer.Stop();
        ShowClassEndReminder(_reminderPeriod);
    }

    private void ShowClassEndReminder(int period)
    {
        var settings = _ctx.Plugin.Settings;
        var reminder = settings.Reminder;

        var text = string.IsNullOrWhiteSpace(reminder.Text)
            ? $"第 {period} 节课下课了，休息一下"
            : reminder.Text.Replace("{period}", period.ToString());

        // 先记进事件列表，再从列表里的这一条发出提醒
        AddNotice(text, false);

        if (!settings.Notice.SendToClassIsland)
        {
            return;
        }

        _reminderText = text;
        _reminderSeconds = reminder.DisplaySeconds > 0
            ? Math.Clamp(reminder.DisplaySeconds, 2, 120)
            : Math.Clamp(settings.Notice.DisplaySeconds, 2, 120);
        _reminderRepeatLeft = Math.Clamp(reminder.RepeatCount, 1, 10);

        SendReminderRound();
    }

    /// <summary>
    /// 发送一遍下课提醒；还有剩余遍数时等这一遍结束再发下一遍。
    /// </summary>
    private void SendReminderRound()
    {
        if (_reminderRepeatLeft <= 0)
        {
            FinishReminder();
            return;
        }

        _reminderRepeatLeft--;

        if (!ClassIslandNotifier.TrySend(_reminderText, _reminderSeconds,
                _ctx.Plugin.Settings.Notice.UseMask, out var request, out var error))
        {
            _ctx.SetStatus($"下课提醒发送失败：{error}");
            FinishReminder();
            return;
        }

        _reminderRequest = request;

        if (request is not null)
        {
            // 这一遍显示完（ClassIsland 自动收起提醒、恢复原界面）后再决定是否发下一遍
            request.Completed += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                if (_reminderRepeatLeft > 0)
                {
                    SendReminderRound();
                }
                else
                {
                    FinishReminder();
                }
            });
        }
        else
        {
            // 理论上不会走到这里，留个兜底
            _reminderGapTimer.Start();
        }
    }

    private void OnReminderGapTick(object? sender, EventArgs e)
    {
        _reminderGapTimer.Stop();
        SendReminderRound();
    }

    /// <summary>
    /// 提醒全部结束后，把侧边栏恢复到提醒前的显示状态（窗口的显示策略负责）。
    /// </summary>
    private void FinishReminder()
    {
        _reminderRequest = null;
        _reminderGapTimer.Stop();

        _ctx.DisplayPolicy.RestoreAfterReminder();
        _ctx.SetStatus("下课提醒结束");
    }

    /// <summary>
    /// 关闭窗口 / 卸载时收掉还没结束的提醒和计时器。
    /// </summary>
    private void DisposeReminders()
    {
        _reminderDelayTimer.Stop();
        _reminderGapTimer.Stop();

        ClassIslandNotifier.Cancel(_reminderRequest);
        _reminderRequest = null;

        foreach (var request in _activeNotifications.Values)
        {
            ClassIslandNotifier.Cancel(request);
        }

        _activeNotifications.Clear();

        _classEndReminder?.Dispose();
        _classEndReminder = null;
    }

    #endregion
}
