using System;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace DesktopMemo
{
    public class TaskVm
    {
        private static readonly Brush DangerBrush = MakeBrush("#FF6161");
        private static readonly Brush WarnBrush = MakeBrush("#FFAB4A");
        private static readonly Brush AccentBrush = MakeBrush("#FFD666");
        private static readonly Brush DoneBrush = MakeBrush("#8A93A3");   // 已完成：灰色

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
        /// <summary>是否进入“即将到期”窗口（截止前 5 分钟内）——用于高亮 + 呼吸闪烁。</summary>
        public bool IsDueSoon { get; set; }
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

        private static Brush MakeBrush(string hex)
        {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            return b;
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

        public static TaskVm From(TaskItem t, bool first, bool last)
        {
            var delta = t.Delta;
            bool completed = t.Status == "已完成";
            Brush accent;
            string meta;
            if (completed)
            {
                accent = DoneBrush;
                meta = "已完成";
            }
            else if (delta.TotalSeconds < 0)
            {
                accent = DangerBrush;
                meta = "已逾期 " + Human(delta);
            }
            else if (delta <= TimeSpan.FromHours(6))
            {
                accent = DangerBrush;
                meta = "剩 " + Human(delta);
            }
            else if (delta <= TimeSpan.FromDays(1))
            {
                accent = WarnBrush;
                meta = "剩 " + Human(delta);
            }
            else
            {
                accent = AccentBrush;
                meta = "剩 " + Human(delta);
            }

            var due = t.Due ?? DateTime.Now;
            // 即将到期：距截止 ≤ 5 分钟（含正好到期），负值（已逾期）不算；已完成的项不闪烁
            bool dueSoon = !completed && delta >= TimeSpan.Zero && delta <= TimeSpan.FromMinutes(5);
            static string F(string v) => string.IsNullOrWhiteSpace(v) ? "—" : Clean(v, 60);
            return new TaskVm
            {
                Id = t.Id,
                Title = $"{t.Id} · {Clean(t.Desc)}",
                Meta = meta,
                DateText = due.ToString("MM-dd"),
                TimeText = due.ToString("HH:mm"),
                StatusHint = completed ? "" : (t.Status == "待确认" ? "待确认" : ""),
                RawDesc = t.Desc,
                DueText = t.DueText,
                Accent = accent,
                TopLineVis = first ? Visibility.Collapsed : Visibility.Visible,
                BottomLineVis = last ? Visibility.Collapsed : Visibility.Visible,
                IsDueSoon = dueSoon,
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
