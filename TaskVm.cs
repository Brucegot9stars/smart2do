using System;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace DesktopMemo
{
    public class TaskVm
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Meta { get; set; } = "";
        public string DateText { get; set; } = "";
        public string TimeText { get; set; } = "";
        public string StatusHint { get; set; } = "";
        public string RawDesc { get; set; } = "";
        public string DueText { get; set; } = "";
        /// <summary>时间轴分类（task 任务类 / memo 备忘类）。</summary>
        public string Kind { get; set; } = TaskKind.Task;
        /// <summary>是否任务类（可番茄计时、有任务状态、可标记完成）；备忘类为 false。</summary>
        public bool IsTask { get; set; } = true;
        /// <summary>时间轴圆圈点外环 / 内点颜色：单轴视图按强调色（备忘类用类型色），融合查看按分类区分颜色。</summary>
        public Brush DotStroke { get; set; }
        public Brush DotFill { get; set; }
        /// <summary>归一后的任务状态（未开始/进行中/挂起/待确认/已完成/取消）。</summary>
        public string Status { get; set; } = "";
        /// <summary>是否正在番茄钟专注中。</summary>
        public bool IsFocusing { get; set; }
        /// <summary>番茄小图标是否显示（已取消不显示）。</summary>
        public Visibility TomatoVis { get; set; } = Visibility.Visible;
        /// <summary>番茄小图标悬停提示。</summary>
        public string TomatoTip { get; set; } = "开始番茄专注（Start With Tomato）";
        public Brush Accent { get; set; }
        public Visibility TopLineVis { get; set; }
        public Visibility BottomLineVis { get; set; }
        /// <summary>日期 / 时间在模板中的水平对齐（左侧布局右对齐，右侧布局左对齐）。</summary>
        public HorizontalAlignment DateAlign { get; set; } = HorizontalAlignment.Right;
        /// <summary>卡片气泡箭头显示在左侧 / 右侧。</summary>
        public Visibility ArrowLeftVis { get; set; } = Visibility.Visible;
        public Visibility ArrowRightVis { get; set; } = Visibility.Collapsed;
        /// <summary>中间时间线布局下：本项放在时间线左侧 / 右侧（左右交替）。</summary>
        public Visibility CenterLeftVis { get; set; } = Visibility.Collapsed;
        public Visibility CenterRightVis { get; set; } = Visibility.Collapsed;
        /// <summary>是否进入“即将到期”窗口（截止前 5 分钟内，自动规则）——保留用于判断与自检。</summary>
        public bool IsDueSoon { get; set; }
        /// <summary>实际是否高亮呼吸：手动常亮，或按时间自动命中（手动关闭时不亮）；已完成不高亮。</summary>
        public bool IsHighlighted { get; set; }
        /// <summary>是否设置了自定义颜色（未设置时按默认的剩余时间配色展示）。</summary>
        public bool HasCustomColor { get; set; }
        /// <summary>高亮态配色（默认暖橙；设置了自定义颜色时按其色系生成）。</summary>
        public Brush HighlightBorder { get; set; }
        public Brush HighlightBackground { get; set; }
        public Brush HighlightTitle { get; set; }
        /// <summary>已完成：整张卡片置灰，不参与到期高亮/呼吸灯。</summary>
        public bool IsCompleted { get; set; }
        /// <summary>卡片整体不透明度（已完成的卡片变淡）。</summary>
        public double CardOpacity { get; set; } = 1.0;
        /// <summary>标题删除线（仅已完成）。</summary>
        public TextDecorationCollection TitleDecorations { get; set; }
        /// <summary>红章印是否显示（仅“最后完成的任务”卡片显示，斜向红章展示耗费番茄数）。</summary>
        public Visibility StampVis { get; set; } = Visibility.Collapsed;
        /// <summary>红章印上的耗费番茄数文本（两位小数，如 1.25）。</summary>
        public string StampText { get; set; } = "";

        // 六段式展示：事项 / 时间 / 地点 / 人物 / 任务 / 注意 / 其他（每项一行）
        public string FieldMatter { get; set; } = "";
        public string FieldTime { get; set; } = "";
        public string FieldPlace { get; set; } = "";
        public string FieldPeople { get; set; } = "";
        public string FieldTask { get; set; } = "";
        public string FieldNote { get; set; } = "";
        public string FieldOther { get; set; } = "";
        /// <summary>时间轴卡片上可选项行（时间 / 地点 / 人物 / 任务 / 注意 / 其他）的可见性（「空项不展示」开启且内容为空时折叠）。</summary>
        public Visibility TimeVis { get; set; } = Visibility.Visible;
        public Visibility PlaceVis { get; set; } = Visibility.Visible;
        public Visibility PeopleVis { get; set; } = Visibility.Visible;
        public Visibility TaskVis { get; set; } = Visibility.Visible;
        public Visibility NoteVis { get; set; } = Visibility.Visible;
        public Visibility OtherVis { get; set; } = Visibility.Visible;

        /// <summary>时间轴卡片某字段行的可见性：未开启「空项不展示」时始终展示（空值显示 —）；开启后空项折叠。</summary>
        public static Visibility FieldRowVis(bool hideEmpty, string rawValue)
        {
            return hideEmpty && string.IsNullOrWhiteSpace(rawValue) ? Visibility.Collapsed : Visibility.Visible;
        }

        private static string Human(TimeSpan d)
        {
            int s = (int)Math.Abs(d.TotalSeconds);
            int days = s / 86400;
            int rem = s % 86400;
            int hours = rem / 3600;
            int mins = (rem % 3600) / 60;
            if (days >= 1) return $"{days}天{hours}小时";
            if (hours >= 1) return $"{hours}小时{mins}分";
            return $"{Math.Max(mins, 1)}分钟";
        }

        private static string Clean(string s, int max = 110)
        {
            s = Regex.Replace(s ?? "", "[*`]", "").Trim();
            return s.Length <= max ? s : s.Substring(0, max - 1) + "…";
        }

        /// <summary>
        /// 生成时间轴卡片视图。<paramref name="timelineLayout"/>：0 左侧时间线、1 中间时间线（左右交替）、2 右侧时间线；
        /// <paramref name="centerLeft"/> 仅在中间布局使用，true 表示本项放左侧列。
        /// </summary>
        public static TaskVm From(TaskItem t, bool first, bool last, TaskStyle style = null, int timelineLayout = 0, bool centerLeft = false,
            string focusTaskId = null, bool focusPaused = false,
            string lastCompletedTaskId = null, double lastCompletedPomodoro = 0, bool hideEmptyFields = false,
            bool fusionView = false)
        {
            var delta = t.Delta;
            string kind = TaskKind.Normalize(t.Kind);
            bool isTask = TaskKind.IsTask(kind);
            var kindDef = TaskKind.Get(kind);
            var kindBrush = TaskStylePalette.BrushOf(TaskStylePalette.ParseColor(kindDef.DotColor) ?? System.Windows.Media.Colors.Gray);
            // 备忘类没有任务状态：不把空状态归一成「未开始」
            var status = isTask ? TaskStatus.Normalize(t.Status) : "";
            bool completed = isTask && status == TaskStatus.Completed;
            bool cancelled = isTask && status == TaskStatus.Cancelled;
            // 最后完成的任务：仍处于已完成状态时在卡片上叠加斜向红章印（显示耗费番茄数）
            bool lastCompleted = completed && !string.IsNullOrEmpty(lastCompletedTaskId) && lastCompletedTaskId == t.Id;
            bool focusing = !string.IsNullOrEmpty(focusTaskId) && focusTaskId == t.Id;
            var pal = ThemeManager.CurrentPalette;
            var doneBrush = TaskStylePalette.BrushOf(pal.TaskDone);
            var dangerBrush = TaskStylePalette.BrushOf(pal.TaskDanger);
            var warnBrush = TaskStylePalette.BrushOf(pal.TaskWarn);
            var accentBrush = TaskStylePalette.BrushOf(pal.TaskAccent);

            Brush accent;
            string meta;
            if (!isTask)
            {
                // 备忘类：非任务、仅记录，不显示逾期 / 剩余 / 状态，使用类型专属颜色
                accent = kindBrush;
                meta = "备忘";
            }
            else if (completed)
            {
                accent = doneBrush;
                meta = "已完成";
            }
            else if (delta.TotalSeconds < 0)
            {
                accent = dangerBrush;
                meta = "已逾期 " + Human(delta);
            }
            else if (delta <= TimeSpan.FromHours(6))
            {
                accent = dangerBrush;
                meta = "剩 " + Human(delta);
            }
            else if (delta <= TimeSpan.FromDays(1))
            {
                accent = warnBrush;
                meta = "剩 " + Human(delta);
            }
            else
            {
                accent = accentBrush;
                meta = "剩 " + Human(delta);
            }

            // 自定义颜色：设置了就覆盖强调色（原样显示）；未设置保持上面的默认配色（随明暗主题变化）
            bool hasCustomColor = false;
            var customColor = style != null ? TaskStylePalette.ParseColor(style.Color) : null;
            if (customColor.HasValue)
            {
                accent = TaskStylePalette.BrushOf(customColor.Value);
                hasCustomColor = true;
            }

            var due = t.Due ?? DateTime.Now;
            // 自动高亮：距截止 ≤ 5 分钟（含正好到期），负值（已逾期）不算
            bool autoHighlight = isTask && !completed && delta >= TimeSpan.Zero && delta <= TimeSpan.FromMinutes(5);
            // 手动设置优先：常亮 / 关闭 / 按时间自动；已完成的项与备忘类不参与自动高亮（备忘类可手动常亮）
            bool highlighted;
            if (completed) highlighted = false;
            else if (!isTask) highlighted = style?.Highlight == true;
            else if (style?.Highlight == true) highlighted = true;
            else if (style?.Highlight == false) highlighted = false;
            else highlighted = autoHighlight;

            // 高亮配色：默认暖橙（浅色主题为浅暖底+深橙字）；自定义颜色时按自定义色系生成高亮背景/标题/边框
            Brush hBorder = TaskStylePalette.BrushOf(pal.HighlightBorder);
            Brush hBackground = TaskStylePalette.BrushOf(pal.HighlightBackground);
            Brush hTitle = TaskStylePalette.BrushOf(pal.HighlightTitle);
            if (customColor.HasValue)
            {
                var c = customColor.Value;
                hBorder = TaskStylePalette.BrushOf(c);
                hBackground = TaskStylePalette.BrushOf(TaskStylePalette.Blend(c, pal.CardBackground, pal.CustomBackgroundAmount));
                hTitle = TaskStylePalette.BrushOf(TaskStylePalette.Blend(c, pal.CustomTitleBase, pal.CustomTitleAmount));
            }

            // 布局相关：左侧时间线箭头朝左；右侧时间线箭头朝右；中间布局左侧项朝右、右侧项朝左
            bool arrowLeft = timelineLayout == 0 || (timelineLayout == 1 && !centerLeft);
            bool dateRight = timelineLayout == 0 || (timelineLayout == 1 && centerLeft);
            bool center = timelineLayout == 1;
            bool onLeft = center && centerLeft;
            bool onRight = center && !centerLeft;

            static string F(string v) => string.IsNullOrWhiteSpace(v) ? "—" : Clean(v, 60);
            return new TaskVm
            {
                Id = t.Id,
                Title = $"{t.Id} · {Clean(t.Desc)}",
                Meta = meta,
                DateText = due.ToString("yyyy/MM/dd"),
                TimeText = due.ToString("HH:mm:ss"),
                StatusHint = !isTask ? "" : (completed ? "" : (status == TaskStatus.PendingConfirm ? TaskStatus.PendingConfirm
                    : (status == TaskStatus.Suspended ? "已挂起" : (status == TaskStatus.NotStarted ? TaskStatus.NotStarted : "")))),
                RawDesc = t.Desc,
                DueText = t.DueText,
                Status = status,
                Kind = kind,
                IsTask = isTask,
                IsFocusing = focusing,
                // 备忘类不是任务：不显示番茄按钮，也不触发番茄计时
                TomatoVis = (cancelled || !isTask) ? Visibility.Collapsed : Visibility.Visible,
                TomatoTip = focusing
                    ? (focusPaused ? "已挂起，点击继续番茄专注" : "番茄专注中")
                    : (status == TaskStatus.Suspended ? "继续番茄专注（Start With Tomato）" : "开始番茄专注（Start With Tomato）"),
                Accent = accent,
                // 圆圈点：融合查看时按分类区分颜色（任务 / 备忘各一色）；单轴视图任务类沿用按时间 / 自定义的强调色，备忘类用类型色
                DotStroke = (fusionView || !isTask) ? kindBrush : accent,
                DotFill = (fusionView || !isTask) ? kindBrush : accent,
                DateAlign = dateRight ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                ArrowLeftVis = arrowLeft ? Visibility.Visible : Visibility.Collapsed,
                ArrowRightVis = arrowLeft ? Visibility.Collapsed : Visibility.Visible,
                CenterLeftVis = onLeft ? Visibility.Visible : Visibility.Collapsed,
                CenterRightVis = onRight ? Visibility.Visible : Visibility.Collapsed,
                TopLineVis = first ? Visibility.Collapsed : Visibility.Visible,
                BottomLineVis = last ? Visibility.Collapsed : Visibility.Visible,
                IsDueSoon = autoHighlight,
                IsHighlighted = highlighted,
                HasCustomColor = hasCustomColor,
                HighlightBorder = hBorder,
                HighlightBackground = hBackground,
                HighlightTitle = hTitle,
                IsCompleted = completed,
                // 已完成整体置灰；最后完成的任务保留较高不透明度，让红章印清晰可见
                CardOpacity = completed ? (lastCompleted ? 0.94 : 0.52) : (cancelled ? 0.55 : 1.0),
                TitleDecorations = (completed || cancelled) ? TextDecorations.Strikethrough : null,
                StampVis = lastCompleted ? Visibility.Visible : Visibility.Collapsed,
                StampText = lastCompleted ? PomodoroMath.Format(lastCompletedPomodoro) : "",
                FieldMatter = string.IsNullOrWhiteSpace(t.Desc) ? "—" : Clean(t.Desc, 40),
                FieldTime = F(t.Time),
                FieldPlace = F(t.Place),
                FieldPeople = F(t.People),
                FieldTask = F(t.Task),
                FieldNote = F(t.Note),
                FieldOther = F(t.Other),
                // 「空项不展示」开启时，时间轴卡片上折叠内容为空的项（事项始终展示）
                TimeVis = FieldRowVis(hideEmptyFields, t.Time),
                PlaceVis = FieldRowVis(hideEmptyFields, t.Place),
                PeopleVis = FieldRowVis(hideEmptyFields, t.People),
                TaskVis = FieldRowVis(hideEmptyFields, t.Task),
                NoteVis = FieldRowVis(hideEmptyFields, t.Note),
                OtherVis = FieldRowVis(hideEmptyFields, t.Other),
            };
        }
    }
}
