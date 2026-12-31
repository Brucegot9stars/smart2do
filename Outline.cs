using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace DesktopMemo
{
    /// <summary>侧边栏大纲的一行：分组标题或条目（任务 / 备忘）。</summary>
    public class OutlineItem
    {
        public bool IsGroup { get; set; }
        public string GroupKey { get; set; } = "";
        public string GroupName { get; set; } = "";
        public string GroupCount { get; set; } = "";
        public string GroupGlyph { get; set; } = "";
        public string Id { get; set; } = "";
        /// <summary>大纲里显示的一行标题：T3 · 事项</summary>
        public string Title { get; set; } = "";
        /// <summary>去掉 Markdown 修饰后的简明事项（确认框用）</summary>
        public string Desc { get; set; } = "";
        /// <summary>看板原始事项文本（复制用）</summary>
        public string RawDesc { get; set; } = "";
        public string Meta { get; set; } = "";
        public string DueText { get; set; } = "";
        public string Status { get; set; } = "";
        /// <summary>时间轴分类（task / memo）。</summary>
        public string Kind { get; set; } = TaskKind.Task;
        public string Detail { get; set; } = "";
        public Brush Accent { get; set; }
        public TextDecorationCollection TitleDecorations { get; set; }
    }

    /// <summary>
    /// 把看板任务整理成「按状态分组的大纲 + 关键字过滤」的纯逻辑，界面与自检共用。
    /// 分组顺序：进行中 / 挂起 / 未开始 / 待确认 / 已完成 / 取消，其它状态排在后面。
    /// </summary>
    public static class OutlineBuilder
    {
        public static readonly string[] StatusOrder = TaskStatus.Order;
        private const string GlyphExpanded = "\uE70D";
        private const string GlyphCollapsed = "\uE76C";

        public static string NormalizeStatus(string status)
        {
            return TaskStatus.Normalize(status);
        }

        /// <summary>大纲分组键：任务类按状态分组；备忘类单独归入「备忘」分组（没有任务状态）。</summary>
        public const string MemoGroupKey = "备忘";

        public static string GroupKeyOf(TaskItem t)
        {
            if (t == null) return TaskStatus.NotStarted;
            return TaskKind.Normalize(t.Kind) == TaskKind.Memo ? MemoGroupKey : NormalizeStatus(t.Status);
        }

        private static string Clean(string s, int max = 110)
        {
            s = Regex.Replace(s ?? "", "[*`]", "").Trim();
            return s.Length <= max ? s : s.Substring(0, max - 1) + "…";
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

        /// <summary>关键字过滤：空格分隔的多个词需全部命中（ID / 事项 / 时间 / 地点 / 人物 / 任务 / 注意 / 其他 / 责任人 / 截止 / 状态）。</summary>
        public static bool Matches(TaskItem t, string query)
        {
            if (t == null) return false;
            if (string.IsNullOrWhiteSpace(query)) return true;
            var hay = string.Join(" ", new[]
            {
                t.Id, t.Desc, t.Time, t.Place, t.People, t.Task, t.Note, t.Other,
                t.Owner, t.DueText, t.Proposed, t.Status, TaskKind.Label(t.Kind),
            });
            var tokens = query.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                if (hay.IndexOf(tokens[i], StringComparison.OrdinalIgnoreCase) < 0) return false;
            }
            return true;
        }

        /// <summary>
        /// 生成大纲行：分组标题 + 组内任务（按截止时间升序、无截止排最后）。
        /// collapsedGroups 里的分组会收起（搜索时强制展开，保证命中结果可见）。
        /// </summary>
        public static List<OutlineItem> Build(IEnumerable<TaskItem> tasks, string query, ICollection<string> collapsedGroups, DateTime now,
            IReadOnlyDictionary<string, TaskStyle> styles = null)
        {
            var result = new List<OutlineItem>();
            if (tasks == null) return result;
            var list = tasks.Where(t => t != null && Matches(t, query)).ToList();
            bool searching = !string.IsNullOrWhiteSpace(query);

            var groups = new List<string>(StatusOrder);
            foreach (var t in list)
            {
                var st = GroupKeyOf(t);
                if (!groups.Contains(st)) groups.Add(st);
            }

            foreach (var st in groups)
            {
                var groupTasks = list.Where(t => GroupKeyOf(t) == st)
                                     .OrderBy(t => t.Due ?? DateTime.MaxValue)
                                     .ThenBy(t => t.Id, StringComparer.Ordinal)
                                     .ToList();
                if (groupTasks.Count == 0) continue;
                bool collapsed = !searching && collapsedGroups != null && collapsedGroups.Contains(st);
                result.Add(new OutlineItem
                {
                    IsGroup = true,
                    GroupKey = st,
                    GroupName = st,
                    GroupCount = groupTasks.Count.ToString(),
                    GroupGlyph = collapsed ? GlyphCollapsed : GlyphExpanded,
                });
                if (collapsed) continue;
                foreach (var t in groupTasks) result.Add(ToItem(t, now, styles));
            }
            return result;
        }

        private static OutlineItem ToItem(TaskItem t, DateTime now, IReadOnlyDictionary<string, TaskStyle> styles)
        {
            string kind = TaskKind.Normalize(t.Kind);
            bool isTask = TaskKind.IsTask(kind);
            string status = isTask ? NormalizeStatus(t.Status) : "";
            bool completed = isTask && status == TaskStatus.Completed;
            bool abandoned = isTask && status == TaskStatus.Cancelled;
            bool suspended = isTask && status == TaskStatus.Suspended;
            bool notStarted = isTask && status == TaskStatus.NotStarted;
            bool pending = isTask && status == TaskStatus.PendingConfirm;
            TimeSpan? delta = t.Due.HasValue ? t.Due.Value - now : (TimeSpan?)null;

            string dueLabel = t.Due.HasValue
                ? t.Due.Value.ToString("MM-dd HH:mm")
                : (string.IsNullOrWhiteSpace(t.DueText) ? "无截止" : t.DueText);

            var pal = ThemeManager.CurrentPalette;
            var dangerBrush = TaskStylePalette.BrushOf(pal.TaskDanger);
            var warnBrush = TaskStylePalette.BrushOf(pal.TaskWarn);
            var accentBrush = TaskStylePalette.BrushOf(pal.TaskAccent);
            var doneBrush = TaskStylePalette.BrushOf(pal.TaskDone);
            var mutedBrush = TaskStylePalette.BrushOf(pal.TaskMuted);

            Brush accent;
            string meta;
            if (!isTask)
            {
                // 备忘类：不是待办任务，仅记录；使用类型色，无状态 / 逾期语义
                accent = TaskStylePalette.BrushOf(TaskStylePalette.ParseColor(TaskKind.Get(kind).DotColor) ?? System.Windows.Media.Colors.Gray);
                meta = dueLabel + " · 备忘";
            }
            else if (completed)
            {
                accent = doneBrush;
                meta = dueLabel + " · 已完成";
            }
            else if (abandoned)
            {
                accent = mutedBrush;
                meta = dueLabel + " · 取消";
            }
            else if (suspended)
            {
                accent = warnBrush;
                meta = dueLabel + " · 挂起中";
            }
            else if (notStarted)
            {
                accent = accentBrush;
                meta = dueLabel + " · 未开始";
            }
            else if (pending)
            {
                accent = accentBrush;
                meta = dueLabel + " · 待确认";
            }
            else if (!delta.HasValue)
            {
                accent = accentBrush;
                meta = "无截止";
            }
            else if (delta.Value.TotalSeconds < 0)
            {
                accent = dangerBrush;
                meta = dueLabel + " · 已逾期 " + Human(delta.Value);
            }
            else if (delta.Value <= TimeSpan.FromHours(6))
            {
                accent = dangerBrush;
                meta = dueLabel + " · 剩 " + Human(delta.Value);
            }
            else if (delta.Value <= TimeSpan.FromDays(1))
            {
                accent = warnBrush;
                meta = dueLabel + " · 剩 " + Human(delta.Value);
            }
            else
            {
                accent = accentBrush;
                meta = dueLabel + " · 剩 " + Human(delta.Value);
            }

            // 自定义颜色优先于默认（按剩余时间）配色
            if (styles != null && !string.IsNullOrEmpty(t.Id) && styles.TryGetValue(t.Id, out var style) && style != null)
            {
                var custom = TaskStylePalette.ParseColor(style.Color);
                if (custom.HasValue) accent = TaskStylePalette.BrushOf(custom.Value);
            }

            string desc = Clean(t.Desc);
            var item = new OutlineItem
            {
                IsGroup = false,
                Id = t.Id ?? "",
                Desc = desc,
                RawDesc = t.Desc ?? "",
                DueText = t.DueText ?? "",
                Status = status,
                Kind = kind,
                Title = string.IsNullOrEmpty(t.Id) ? desc : $"{t.Id} · {desc}",
                Meta = meta,
                Accent = accent,
                TitleDecorations = (completed || abandoned) ? TextDecorations.Strikethrough : null,
                Detail = BuildDetail(t, dueLabel, isTask ? status : "备忘（仅记录，非任务）"),
            };
            return item;
        }

        private static string BuildDetail(TaskItem t, string dueLabel, string status)
        {
            var sb = new StringBuilder();
            sb.Append(string.IsNullOrEmpty(t.Id) ? "" : t.Id + " · ").Append(Clean(t.Desc, 120));
            void Row(string label, string val)
            {
                if (!string.IsNullOrWhiteSpace(val)) sb.Append('\n').Append(label).Append("：").Append(Clean(val, 120));
            }
            Row("时间", t.Time);
            Row("地点", t.Place);
            Row("人物", t.People);
            Row("任务", t.Task);
            Row("注意", t.Note);
            Row("其他", t.Other);
            Row("责任人", t.Owner);
            sb.Append("\n截止：").Append(string.IsNullOrWhiteSpace(dueLabel) ? "无" : dueLabel);
            sb.Append("\n状态：").Append(status);
            return sb.ToString();
        }
    }
}
