using System;
using System.Collections.Generic;

namespace DesktopMemo
{
    /// <summary>类型转换时不兼容的条目（目标类型的独立表不保留或无法承接的内容）。</summary>
    public sealed class KindIncompatItem
    {
        /// <summary>对应看板列名（状态 / 责任人 / 截止 / 番茄计时）。</summary>
        public string Field { get; set; } = "";
        public string Label { get; set; } = "";
        public string Value { get; set; } = "";
        public string Hint { get; set; } = "";
        /// <summary>是否需要在转换编辑框里补填 / 修改（如备忘转任务缺少有效截止时间）。</summary>
        public bool NeedsEdit { get; set; }
    }

    /// <summary>
    /// 时间轴分类转换（转表）时的兼容性分析：
    /// 任务 → 备忘：任务状态（非「未开始」）、责任人、进行中的番茄计时不兼容（备忘表无对应列 / 不参与计时）；
    /// 备忘 → 任务：缺少有效截止时间时不兼容（需在弹出编辑框中补填，才能进入任务时间轴）。
    /// </summary>
    public static class TaskKindConversion
    {
        public static List<KindIncompatItem> Analyze(TaskItem item, string targetKind, bool focusing)
        {
            var list = new List<KindIncompatItem>();
            if (item == null) return list;
            string from = TaskKind.Normalize(item.Kind);
            string to = TaskKind.Normalize(targetKind);
            if (from == to) return list;

            if (to == TaskKind.Memo)
            {
                string status = TaskStatus.Normalize(item.Status);
                if (status != TaskStatus.NotStarted)
                {
                    list.Add(new KindIncompatItem
                    {
                        Field = "状态", Label = "任务状态", Value = status,
                        Hint = "备忘类没有任务状态，「备忘记录」表不保留状态列，转换后该状态将被清除。",
                    });
                }
                if (!string.IsNullOrWhiteSpace(item.Owner))
                {
                    list.Add(new KindIncompatItem
                    {
                        Field = "责任人", Label = "责任人", Value = item.Owner.Trim(),
                        Hint = "备忘类仅做记录，「备忘记录」表没有「责任人」列；如需保留可写进「人物」或「其他」。",
                    });
                }
                if (focusing)
                {
                    list.Add(new KindIncompatItem
                    {
                        Field = "番茄计时", Label = "番茄计时", Value = "进行中 / 已挂起",
                        Hint = "备忘类不参与番茄计时：转换时将自动结束该任务的番茄计时（按重置结算并回到未开始）。",
                    });
                }
            }
            else if (to == TaskKind.Task)
            {
                bool hasValidDue = item.Due != null && !string.IsNullOrWhiteSpace(item.DueText);
                if (!hasValidDue)
                {
                    list.Add(new KindIncompatItem
                    {
                        Field = "截止", Label = "截止时间", Value = string.IsNullOrWhiteSpace(item.DueText) ? "（空）" : item.DueText,
                        Hint = "任务类需要有效的截止时间才能进入时间轴（示例：2026-12-31 18:00），请在下方修改为有效时间后转换。",
                        NeedsEdit = true,
                    });
                }
            }
            return list;
        }

        /// <summary>是否需要用户在弹出的编辑框中补填 / 修改后才能转换（如截止时间缺失或无效）。</summary>
        public static bool NeedsEdit(IReadOnlyList<KindIncompatItem> items)
        {
            if (items == null) return false;
            for (int i = 0; i < items.Count; i++) if (items[i].NeedsEdit) return true;
            return false;
        }

        /// <summary>把不兼容条目拼成提示文本（每条一行）。</summary>
        public static string Describe(IReadOnlyList<KindIncompatItem> items)
        {
            if (items == null || items.Count == 0) return "";
            var lines = new List<string>();
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                lines.Add($"· {it.Label}：{it.Value} —— {it.Hint}");
            }
            return string.Join("\n", lines);
        }
    }
}
