using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DesktopMemo
{
    /// <summary>时间轴分类定义：每类拥有独立的看板小节 / 表格、独立的 SQLite 表与独立的界面时间轴标签页。</summary>
    public sealed class TaskKindDef
    {
        /// <summary>稳定标识（写入 widget_state.json / 代码使用）：task / memo。</summary>
        public string Key { get; set; } = "";
        /// <summary>界面展示名称：任务 / 备忘。</summary>
        public string Label { get; set; } = "";
        /// <summary>看板 Markdown 中的小节标题（不含 "## "）：即时任务 / 备忘记录。</summary>
        public string Section { get; set; } = "";
        /// <summary>SQLite 中该类专用的表名：tasks / memos。</summary>
        public string Table { get; set; } = "";
        /// <summary>条目编码前缀：任务 T、备忘 M（编码 = 前缀 + 数字，如 T12 / M3；转表时换成目标类型前缀）。</summary>
        public string IdPrefix { get; set; } = "";
        /// <summary>融合查看时时间轴圆圈点颜色（十六进制）。</summary>
        public string DotColor { get; set; } = "";
        /// <summary>该类型看板表格 / 数据表的列（各类型独立成表，列可以不同；备忘类没有「责任人」「状态」）。</summary>
        public string[] Columns { get; set; } = new string[0];
        /// <summary>是否任务类：有任务状态、可触发番茄计时、可标记完成；备忘类仅做记录。</summary>
        public bool IsTask { get; set; }
        /// <summary>类型说明（添加 / 编辑任务时的下拉提示）。</summary>
        public string Description { get; set; } = "";
    }

    /// <summary>
    /// 时间轴分类注册表（目前两类：任务类 / 备忘类；后续新增只需在 All 中追加一项并补齐表名 / 小节名）。
    /// 每类在任务看板 Markdown 里占独立表格小节，在 SQLite 里占独立数据表。
    /// </summary>
    public static class TaskKind
    {
        public const string Task = "task";
        public const string Memo = "memo";

        public static readonly TaskKindDef TaskDef = new TaskKindDef
        {
            Key = Task,
            Label = "任务",
            Section = "即时任务",
            Table = "tasks",
            IdPrefix = "T",
            DotColor = "#E6A23C",
            IsTask = true,
            Columns = new[] { "ID", "事项", "时间", "地点", "人物", "任务", "注意", "其他", "责任人", "截止", "提出日期", "状态" },
            Description = "任务类：需要我去执行，有任务状态，可触发番茄计时与完成确认。",
        };

        public static readonly TaskKindDef MemoDef = new TaskKindDef
        {
            Key = Memo,
            Label = "备忘",
            Section = "备忘记录",
            Table = "memos",
            IdPrefix = "M",
            DotColor = "#3FA7FF",
            IsTask = false,
            Columns = new[] { "ID", "事项", "时间", "地点", "人物", "任务", "注意", "其他", "截止", "提出日期" },
            Description = "备忘类：非任务，不需要执行，仅做记录；没有任务状态，不参与番茄计时。",
        };

        /// <summary>全部时间轴分类（顺序即标签页 / 看板小节的默认顺序）。</summary>
        public static readonly IReadOnlyList<TaskKindDef> All = new[] { TaskDef, MemoDef };

        /// <summary>分类标识规范化：接受 task / memo 及其常见中英文写法，缺省或未知回退任务类。</summary>
        public static string Normalize(string kind)
        {
            var k = (kind ?? "").Trim().Trim('`').ToLowerInvariant();
            if (k == Memo || k == "备忘" || k == "备忘类" || k == "memo类" || k == "记录" || k == "note") return Memo;
            return Task;
        }

        /// <summary>取分类定义（未知回退任务类定义）。</summary>
        public static TaskKindDef Get(string kind)
        {
            var k = Normalize(kind);
            return All.FirstOrDefault(d => d.Key == k) ?? TaskDef;
        }

        /// <summary>按看板小节标题（如 "即时任务" / "备忘记录"）查找分类；未匹配返回 null。</summary>
        public static TaskKindDef FindBySection(string sectionTitle)
        {
            var s = (sectionTitle ?? "").Trim();
            if (s.Length == 0) return null;
            return All.FirstOrDefault(d => s.StartsWith(d.Section, StringComparison.Ordinal));
        }

        public static string Label(string kind) => Get(kind).Label;
        public static bool IsTask(string kind) => Get(kind).IsTask;
        public static bool IsMemo(string kind) => Normalize(kind) == Memo;

        /// <summary>按分类取 SQLite 表名（仅注册表内的常量，避免拼接注入）。</summary>
        public static string TableOf(string kind) => Get(kind).Table;

        /// <summary>按分类取条目编码前缀（任务 T / 备忘 M）。</summary>
        public static string PrefixOf(string kind) => Get(kind).IdPrefix;

        /// <summary>条目编码格式：字母前缀 + 数字（如 T12、M3；兼容旧数据里任意字母前缀）。</summary>
        public static readonly Regex IdPattern = new Regex(@"^[A-Za-z]+\d+$", RegexOptions.Compiled);

        public static bool IsId(string id) => !string.IsNullOrEmpty(id) && IdPattern.IsMatch(id);

        /// <summary>取编码里的数字部分（如 T12 → 12）；非编码格式返回 0。</summary>
        public static int IdNumber(string id)
        {
            if (string.IsNullOrEmpty(id)) return 0;
            int i = 0;
            while (i < id.Length && char.IsLetter(id[i])) i++;
            return int.TryParse(id.Substring(i), out var n) ? n : 0;
        }

        /// <summary>全部 SQLite 表名（同步 / 初始化用）。</summary>
        public static IEnumerable<string> AllTables => All.Select(d => d.Table);
    }
}
