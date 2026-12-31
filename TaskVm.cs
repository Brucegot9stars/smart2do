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

        // 六段式展示：事项 / 时间 / 地点 / 人物 / 任务 / 注意 / 其他（每项一行）
        public string FieldMatter { get; set; } = "";
        public string FieldTime { get; set; } = "";
        public string FieldPlace { get; set; } = "";
        public string FieldPeople { get; set; } = "";
        public string FieldTask { get; set; } = "";
        public string FieldNote { get; set; } = "";
        public string FieldOther { get; set; } = "";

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
        public static TaskVm From(TaskItem t, bool first, bool last, TaskStyle style = null, int timelineLayout = 0, bool centerLeft = false)
        {
            var delta = t.Delta;
            bool completed = t.Status == "已完成";
            var pal = ThemeManager.CurrentPalette;
            var doneBrush = TaskStylePalette.BrushOf(pal.TaskDone);
            var dangerBrush = TaskStylePalette.BrushOf(pal.TaskDanger);
            var warnBrush = TaskStylePalette.BrushOf(pal.TaskWarn);
            var accentBrush = TaskStylePalette.BrushOf(pal.TaskAccent);

            Brush accent;
            string meta;
            if (completed)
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
            bool autoHighlight = !completed && delta >= TimeSpan.Zero && delta <= TimeSpan.FromMinutes(5);
            // 手动设置优先：常亮 / 关闭 / 按时间自动；已完成的项不参与高亮
            bool highlighted;
            if (completed) highlighted = false;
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
                StatusHint = completed ? "" : (t.Status == "待确认" ? "待确认" : ""),
                RawDesc = t.Desc,
                DueText = t.DueText,
                Accent = accent,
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
                CardOpacity = completed ? 0.52 : 1.0,
                TitleDecorations = completed ? TextDecorations.Strikethrough : null,
                FieldMatter = string.IsNullOrWhiteSpace(t.Desc) ? "—" : Clean(t.Desc, 40),
                FieldTime = F(t.Time),
                FieldPlace = F(t.Place),
                FieldPeople = F(t.People),
                FieldTask = F(t.Task),
                FieldNote = F(t.Note),
                FieldOther = F(t.Other),
            };
        }
    }
}
