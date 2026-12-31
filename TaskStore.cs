using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DesktopMemo
{
    public class TaskItem
    {
        public string Id { get; set; } = "";
        /// <summary>时间轴分类（task 任务类 / memo 备忘类）；看板里由所在表格小节决定，缺省为任务类。</summary>
        public string Kind { get; set; } = TaskKind.Task;
        /// <summary>事项</summary>
        public string Desc { get; set; } = "";
        /// <summary>时间</summary>
        public string Time { get; set; } = "";
        /// <summary>地点</summary>
        public string Place { get; set; } = "";
        /// <summary>人物</summary>
        public string People { get; set; } = "";
        /// <summary>任务</summary>
        public string Task { get; set; } = "";
        /// <summary>注意</summary>
        public string Note { get; set; } = "";
        /// <summary>其他</summary>
        public string Other { get; set; } = "";
        public string Owner { get; set; } = "";
        public string DueText { get; set; } = "";
        /// <summary>提出日期（Markdown 原始文本，如 12-30）</summary>
        public string Proposed { get; set; } = "";
        public DateTime? Due { get; set; }
        public string Status { get; set; } = "";
        public TimeSpan Delta { get; set; }
        /// <summary>来源（看板文件名，如 任务看板.md）</summary>
        public string Source { get; set; } = "";
        /// <summary>在看板表格中的行序（0 起）</summary>
        public int BoardOrder { get; set; }
        /// <summary>同步指纹（仅内存使用）</summary>
        internal string MdHash { get; set; }
        internal string RowHash { get; set; }
        internal string Hash { get; set; }
        internal bool Dirty { get; set; }
    }

    public class WidgetState
    {
        public double? X { get; set; }
        public double? Y { get; set; }
        public double? W { get; set; }
        public double? H { get; set; }
        /// <summary>窗口物理像素位置/尺寸（跨屏、高 DPI 下唯一无歧义的口径；优先于 X/Y/W/H 使用）</summary>
        public int? PX { get; set; }
        public int? PY { get; set; }
        public int? PW { get; set; }
        public int? PH { get; set; }
        public bool? Pinned { get; set; }
        /// <summary>贴边自动隐藏开关（缺省关闭）</summary>
        public bool? EdgeHide { get; set; }
        /// <summary>最小化时显示番茄钟悬浮计时图标（缺省开启）</summary>
        public bool? DockIcon { get; set; }
        /// <summary>是否显示已完成任务（缺省显示，置灰展示）</summary>
        public bool? ShowDone { get; set; }
        /// <summary>时间线树布局：0 左侧（默认）、1 中间（左右交替）、2 右侧</summary>
        public int? TimelineLayout { get; set; }
        /// <summary>当前选中的时间轴分类标签页（task / memo）；缺省 task。</summary>
        public string TimelineKind { get; set; }
        /// <summary>多轴融合查看开关（缺省 false，即默认关闭）；开启后同一时间轴合并展示各分类卡片。</summary>
        public bool? FusionView { get; set; }
        /// <summary>最近一次被标记完成/废弃的任务，用于撤销恢复：T2|进行中|1726215300000</summary>
        public string LastChange { get; set; }
        /// <summary>任务级外观覆盖（自定义颜色 / 手动高亮），按任务 ID 保存；未设置的任务按默认规则展示。</summary>
        public Dictionary<string, TaskStyle> TaskStyles { get; set; }
        /// <summary>当前番茄钟专注会话（全局同一时间仅一个任务计时；空闲时为 null）。</summary>
        public FocusSessionState ActiveFocus { get; set; }
        /// <summary>最后完成的任务（界面显示斜向红章印）：任务 ID。</summary>
        public string LastCompletedTaskId { get; set; }
        /// <summary>最后完成任务的耗费番茄数（有效工时 / 25min，保留两位小数）。</summary>
        public double? LastCompletedPomodoro { get; set; }
        /// <summary>最后完成时间 yyyy-MM-dd HH:mm:ss。</summary>
        public string LastCompletedAt { get; set; }
    }

    /// <summary>
    /// 任务看板（Markdown）的读写：解析「即时任务」表、回写状态、整表重写（供 SQLite 导出使用）。
    /// </summary>
    public class TaskBoard
    {
        private static readonly Regex DateRe = new Regex(
            @"(\d{4})-(\d{1,2})-(\d{1,2})(?:\s+(\d{1,2}):(\d{2}))?",
            RegexOptions.Compiled);

        private static readonly Regex IdRe = TaskKind.IdPattern;

        /// <summary>文件中已存在的条目编码（按出现顺序收集各表格第一列）。</summary>
        private static HashSet<string> CollectIds(IEnumerable<string> lines)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in lines)
            {
                var t = l.Trim();
                if (!t.StartsWith("|")) continue;
                var c = SplitCells(t);
                if (c.Count > 0 && IdRe.IsMatch(c[0])) set.Add(c[0]);
            }
            return set;
        }

        /// <summary>按前缀取最大编号（如已有 T1/T4 → 4；只统计同前缀的编码）。</summary>
        private static int MaxIdNumber(IEnumerable<string> lines, string prefix)
        {
            int max = 0;
            foreach (var l in lines)
            {
                var t = l.Trim();
                if (!t.StartsWith("|")) continue;
                var c = SplitCells(t);
                if (c.Count > 0 && IdRe.IsMatch(c[0])
                    && c[0].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    int n = TaskKind.IdNumber(c[0]);
                    if (n > max) max = n;
                }
            }
            return max;
        }

        public string BoardPath { get; }
        public string StatePath { get; }

        /// <summary>运行时数据默认目录：%USERPROFILE%\.smart2do（状态、配置与日志，不写入软件目录或看板目录）。</summary>
        public static string RuntimeDataDir()
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrEmpty(profile)) profile = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(profile)) profile = AppContext.BaseDirectory;
            return Path.Combine(profile, ".smart2do");
        }

        /// <summary>旧版运行时数据目录：%LOCALAPPDATA%\Smart2To（仅用于首次启动时迁移旧状态与配置）。</summary>
        public static string LegacyRuntimeDataDir()
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return string.IsNullOrEmpty(local) ? null : Path.Combine(local, "Smart2To");
        }

        public static string DefaultStatePath()
        {
            return Path.Combine(RuntimeDataDir(), "widget_state.json");
        }

        public TaskBoard()
        {
            BoardPath = FindBoard();
            StatePath = DefaultStatePath();
        }

        /// <summary>指定看板路径；状态文件缺省放在 %USERPROFILE%\.smart2do\widget_state.json（自检可单独指定）。</summary>
        public TaskBoard(string boardPath, string statePath = null)
        {
            BoardPath = boardPath;
            StatePath = !string.IsNullOrEmpty(statePath) ? statePath : DefaultStatePath();
        }

        /// <summary>
        /// 找「任务看板.md」：先看环境变量 SMART2DO_BOARD（显式指定），
        /// 再看程序目录下 board_path.txt（第一行写看板绝对路径），
        /// 再向上找 ≤5 层目录，最后看默认位置（用户文档目录下的 任务看板.md）。
        /// </summary>
        private static string FindBoard()
        {
            var env = Environment.GetEnvironmentVariable("SMART2DO_BOARD");
            if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;

            try
            {
                var cfg = Path.Combine(AppContext.BaseDirectory, "board_path.txt");
                if (File.Exists(cfg))
                {
                    var p = File.ReadAllLines(cfg, System.Text.Encoding.UTF8).Select(l => l.Trim())
                        .FirstOrDefault(l => l.Length > 0 && !l.StartsWith("#"));
                    if (!string.IsNullOrEmpty(p) && File.Exists(p)) return p;
                }
            }
            catch { }

            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
            {
                var p = Path.Combine(dir.FullName, "任务看板.md");
                if (File.Exists(p)) return p;
            }
            var defaultBoard = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "任务看板.md");
            return File.Exists(defaultBoard) ? defaultBoard : Path.Combine(AppContext.BaseDirectory, "任务看板.md");
        }

        /// <summary>看板文件名，作为任务来源写入 SQLite。</summary>
        public string SourceLabel()
        {
            try
            {
                var name = Path.GetFileName(BoardPath);
                return string.IsNullOrEmpty(name) ? "任务看板.md" : name;
            }
            catch { return "任务看板.md"; }
        }

        private static List<string> SplitCells(string line)
        {
            var s = line.Trim();
            if (s.StartsWith("|")) s = s.Substring(1);
            if (s.EndsWith("|")) s = s.Substring(0, s.Length - 1);
            return s.Split('|').Select(c => c.Trim()).ToList();
        }

        /// <summary>从截止文本中解析日期时间（容忍后缀文字，如 "2026-12-31 22:00 前"；只有日期时按当天 23:59）。</summary>
        public static DateTime? ParseDeadline(string text)
        {
            var m = DateRe.Match(text ?? "");
            if (!m.Success) return null;
            int y = int.Parse(m.Groups[1].Value);
            int mo = int.Parse(m.Groups[2].Value);
            int d = int.Parse(m.Groups[3].Value);
            int hh = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : 23;
            int mm = m.Groups[5].Success ? int.Parse(m.Groups[5].Value) : 59;
            try { return new DateTime(y, mo, d, hh, mm, 0); }
            catch { return null; }
        }

        /// <summary>
        /// 读取看板各分类表格（任务类「## 即时任务」/ 备忘类「## 备忘记录」…）里的全部条目；
        /// 每类独占一张表，条目类型由所在小节决定（旧看板只有「即时任务」表时全部视为任务类）。
        /// </summary>
        public List<TaskItem> ReadBoardTasks()
        {
            var result = new List<TaskItem>();
            if (!File.Exists(BoardPath)) return result;

            string[] lines;
            try { lines = File.ReadAllLines(BoardPath, Encoding.UTF8); }
            catch { return result; }   // 文件正被其它程序占用/改写时不崩溃，等下次刷新
            TaskKindDef kind = null;
            // 表头列索引（按列名定位，兼容旧版 6 列 / 12 列以及各类自己的列集合）
            var col = new Dictionary<string, int>();
            int order = 0;
            foreach (var raw in lines)
            {
                var s = raw.Trim();
                if (s.StartsWith("## "))
                {
                    kind = TaskKind.FindBySection(s.Substring(3).Trim());
                    col.Clear();
                    continue;
                }
                if (kind == null || !s.StartsWith("|")) continue;

                var cells = SplitCells(s);
                // 表头行：以 "ID" 开头
                if (cells.Count > 0 && cells[0] == "ID")
                {
                    col.Clear();
                    for (int i = 0; i < cells.Count; i++) col[cells[i]] = i;
                    continue;
                }
                if (cells.Count < 2 || !IdRe.IsMatch(cells[0])) continue;

                string Get(string name)
                {
                    return col.TryGetValue(name, out var idx) && idx < cells.Count ? cells[idx] : "";
                }

                // 旧版任务布局（6 列，无「时间 / 地点…」列）：ID | 事项 | 责任人 | 截止 | 提出日期 | 状态
                bool legacy6 = !col.ContainsKey("时间");
                string owner = col.ContainsKey("责任人") ? Get("责任人") : (legacy6 && cells.Count > 2 ? cells[2] : "");
                string dueText = col.ContainsKey("截止") ? Get("截止") : (legacy6 && cells.Count > 3 ? cells[3] : "");
                string proposed = col.ContainsKey("提出日期") ? Get("提出日期") : (legacy6 && cells.Count > 4 ? cells[4] : "");
                string statusRaw = col.ContainsKey("状态") ? Get("状态") : (legacy6 && cells.Count > 5 ? cells[5] : "");

                bool isTask = kind.IsTask;
                result.Add(new TaskItem
                {
                    Id = cells[0],
                    Kind = kind.Key,
                    Desc = col.ContainsKey("事项") ? Get("事项") : cells[1],
                    Time = Get("时间"),
                    Place = Get("地点"),
                    People = Get("人物"),
                    Task = Get("任务"),
                    Note = Get("注意"),
                    Other = Get("其他"),
                    Owner = isTask ? owner : "",
                    DueText = dueText,
                    Proposed = proposed,
                    Due = ParseDeadline(dueText),
                    // 备忘类没有任务状态（「备忘记录」表也没有状态列）；任务类按统一 6 态归一
                    Status = isTask ? TaskStatus.Normalize(statusRaw) : "",
                    BoardOrder = order++,
                });
            }
            return result;
        }

        /// <summary>找到指定分类的小节起始行号（"## <Section>"），没有返回 -1。</summary>
        private static int FindSectionStart(List<string> lines, TaskKindDef kind)
        {
            return lines.FindIndex(l =>
            {
                var t = l.Trim();
                if (!t.StartsWith("## ")) return false;
                return t.Substring(3).Trim().StartsWith(kind.Section, StringComparison.Ordinal);
            });
        }

        /// <summary>找到指定分类小节里的表格：表头行、最后一行数据、以及表头列名；没有该小节或表格返回 false。</summary>
        private static bool FindTable(List<string> lines, TaskKindDef kind, out int iHead, out int iLast, out List<string> header)
        {
            iHead = -1; iLast = -1; header = new List<string>();
            int iSec = FindSectionStart(lines, kind);
            if (iSec < 0) return false;
            for (int i = iSec + 1; i < lines.Count; i++)
            {
                var t = lines[i].Trim();
                if (t.StartsWith("## ")) break;
                if (t.StartsWith("|") && SplitCells(t).Count > 0 && SplitCells(t)[0] == "ID") { iHead = i; break; }
            }
            if (iHead < 0) return false;
            header = SplitCells(lines[iHead]);
            iLast = iHead + 1;
            for (int i = iHead + 2; i < lines.Count; i++)
            {
                var t = lines[i].Trim();
                if (t.StartsWith("## ") || !t.StartsWith("|")) break;
                iLast = i;
            }
            return true;
        }

        /// <summary>如果指定分类的小节 / 表格不存在，则在文件中补建一张空表（各分类独立成表）；返回是否新建。</summary>
        private static bool EnsureSection(List<string> lines, TaskKindDef kind)
        {
            if (FindTable(lines, kind, out _, out _, out _)) return false;
            int pos = lines.FindIndex(l => l.Trim().StartsWith("## 已完成"));
            if (pos < 0) pos = lines.Count;
            var block = new List<string>
            {
                "## " + kind.Section,
                "",
                "| " + string.Join(" | ", kind.Columns) + " |",
                "|" + string.Join("|", kind.Columns.Select(_ => "------")) + "|",
                "",
            };
            lines.InsertRange(pos, block);
            return true;
        }

        private static string Snapshot(string v) => (v ?? "").Replace("\r", "").Replace("\n", " ").Trim();

        private static List<string> BuildRow(IList<string> header, Dictionary<string, string> map)
        {
            var row = new List<string>();
            for (int i = 0; i < header.Count; i++)
                row.Add(map.TryGetValue(header[i], out var v) ? v : "");
            return row;
        }

        private static string RowLine(IList<string> cells)
        {
            return "| " + string.Join(" | ", cells) + " |";
        }

        /// <summary>按 Markdown 规则筛选时间窗口内到期/已逾期且可见的项（SQLite 不可用时的回退路径；自检也用它）。</summary>
        public List<TaskItem> VisibleTasks(DateTime now, int windowDays = 3)
        {
            var list = new List<TaskItem>();
            foreach (var t in ReadBoardTasks())
            {
                // 已完成的任务仍保留在时间轴里（置灰显示），只有「取消」（含旧「已废弃」）不展示；备忘类没有取消态、始终可见
                if (TaskKind.Normalize(t.Kind) == TaskKind.Task && !TaskStatus.IsVisible(t.Status)) continue;
                if (t.Due == null) continue;
                var delta = t.Due.Value - now;
                if (delta.TotalSeconds < 0 || delta <= TimeSpan.FromDays(windowDays))
                {
                    t.Delta = delta;
                    list.Add(t);
                }
            }
            return list.OrderBy(t => t.Due).ToList();
        }

        private static string MdEsc(string v) => (v ?? "").Replace("|", "\\|").Replace("\r", "").Replace("\n", " ").Trim();

        /// <summary>
        /// 新增一条记录：按所选时间轴分类写入其独立表格（任务类 →「## 即时任务」表，备忘类 →「## 备忘记录」表，
        /// 小节不存在时自动补建），返回新 ID；失败返回 null。
        /// </summary>
        public string AddTask(string matter, string time, string place, string people, string task, string note, string other,
                              string owner, string dueText, string kind = null)
        {
            if (!File.Exists(BoardPath)) return null;
            try
            {
                var def = TaskKind.Get(kind);
                var lines = File.ReadAllLines(BoardPath, Encoding.UTF8).ToList();
                EnsureSection(lines, def);
                if (!FindTable(lines, def, out var iHead, out var iLast, out var header)) return null;

                // 编码 = 本类型前缀 + 编号（任务 T / 备忘 M）；编号在本前缀内取最大 + 1，避免与已有编码重复
                string prefix = def.IdPrefix;
                string newId = prefix + (MaxIdNumber(lines, prefix) + 1);

                var map = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["ID"] = newId,
                    ["事项"] = MdEsc(matter),
                    ["时间"] = MdEsc(time),
                    ["地点"] = MdEsc(place),
                    ["人物"] = MdEsc(people),
                    ["任务"] = MdEsc(task),
                    ["注意"] = MdEsc(note),
                    ["其他"] = MdEsc(other),
                    ["责任人"] = def.IsTask ? MdEsc(owner) : "",
                    ["截止"] = MdEsc(dueText),
                    ["提出日期"] = DateTime.Now.ToString("MM-dd"),
                    // 备忘类没有任务状态（「备忘记录」表也没有状态列）
                    ["状态"] = def.IsTask ? "`" + TaskStatus.NotStarted + "`" : "",
                };
                lines.Insert(iLast + 1, RowLine(BuildRow(header, map)));
                File.WriteAllText(BoardPath, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
                return newId;
            }
            catch { return null; }
        }

        private static string CellOf(List<string> header, List<string> cells, string name)
        {
            int idx = header.IndexOf(name);
            return idx >= 0 && idx < cells.Count ? cells[idx] : "";
        }

        /// <summary>
        /// 编辑指定条目的字段（事项 / 时间 / 地点 / 人物 / 任务 / 注意 / 其他 / 截止）：
        /// 按表头列名回写对应单元格，保留 ID、责任人、提出日期与状态不变，返回原 ID。
        /// 若传入的 kind 与当前所在表不同，则触发「转表」：把该行从原类型表格删除并写入目标类型的独立表格
        /// （目标为任务类时补「未开始」状态、责任人取 ownerOverride 或当前用户；目标为备忘类时丢弃状态与责任人），
        /// 同时改用目标类型的编码前缀（任务 T / 备忘 M，编号优先沿用，冲突则取下一个可用编号），返回新 ID。
        /// 找不到条目、写文件失败或目标类型无对应表格返回 null。
        /// </summary>
        public string UpdateTask(string taskId, string matter, string time, string place, string people,
                               string task, string note, string other, string dueText, string kind = null, string ownerOverride = null)
        {
            if (string.IsNullOrEmpty(taskId) || !File.Exists(BoardPath)) return null;
            try
            {
                var lines = File.ReadAllLines(BoardPath, Encoding.UTF8).ToList();

                int rowIdx = -1;
                TaskKindDef srcDef = null;
                List<string> srcHeader = null, srcCells = null;
                foreach (var def in TaskKind.All)
                {
                    if (!FindTable(lines, def, out var iHead, out var iLast, out var header)) continue;
                    for (int i = iHead + 2; i <= iLast; i++)
                    {
                        var c = SplitCells(lines[i]);
                        if (c.Count > 0 && c[0] == taskId)
                        {
                            rowIdx = i; srcDef = def; srcHeader = header; srcCells = c; break;
                        }
                    }
                    if (rowIdx >= 0) break;
                }
                if (rowIdx < 0) return null;

                var targetDef = kind == null ? srcDef : TaskKind.Get(kind);
                var patch = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["事项"] = MdEsc(matter),
                    ["时间"] = MdEsc(time),
                    ["地点"] = MdEsc(place),
                    ["人物"] = MdEsc(people),
                    ["任务"] = MdEsc(task),
                    ["注意"] = MdEsc(note),
                    ["其他"] = MdEsc(other),
                    ["截止"] = MdEsc(dueText),
                };

                string resultId = taskId;
                if (targetDef.Key == srcDef.Key)
                {
                    var row = new List<string>();
                    for (int i = 0; i < srcHeader.Count; i++)
                    {
                        var h = srcHeader[i];
                        if (patch.TryGetValue(h, out var v)) row.Add(v);
                        else if (h == "责任人" && ownerOverride != null) row.Add(MdEsc(ownerOverride));
                        else row.Add(i < srcCells.Count ? srcCells[i] : "");
                    }
                    lines[rowIdx] = RowLine(row);
                }
                else
                {
                    // 转表：从原表删除 → 写入目标类型独立表格（必要时补建小节）
                    string oldOwner = srcDef.IsTask ? CellOf(srcHeader, srcCells, "责任人") : "";
                    string oldProposed = CellOf(srcHeader, srcCells, "提出日期");
                    string oldStatus = srcDef.IsTask ? TaskStatus.Normalize(CellOf(srcHeader, srcCells, "状态")) : TaskStatus.NotStarted;
                    // 转表后改用目标类型的编码前缀（如 T4 → M1；同名编号空闲则沿用编号，否则取该前缀下一个可用编号）
                    lines.RemoveAt(rowIdx);
                    string targetPrefix = targetDef.IdPrefix;
                    var usedIds = CollectIds(lines);
                    string preferred = targetPrefix + TaskKind.IdNumber(taskId);
                    resultId = !usedIds.Contains(preferred) && TaskKind.IdNumber(taskId) > 0
                        ? preferred
                        : targetPrefix + (MaxIdNumber(lines, targetPrefix) + 1);

                    EnsureSection(lines, targetDef);
                    if (!FindTable(lines, targetDef, out _, out var iLast, out var theader)) return null;
                    var map = new Dictionary<string, string>(patch, StringComparer.Ordinal)
                    {
                        ["ID"] = resultId,
                        ["提出日期"] = string.IsNullOrWhiteSpace(oldProposed) ? DateTime.Now.ToString("MM-dd") : oldProposed,
                        ["责任人"] = targetDef.IsTask ? MdEsc(string.IsNullOrEmpty(ownerOverride) ? oldOwner : ownerOverride) : "",
                        ["状态"] = targetDef.IsTask ? "`" + oldStatus + "`" : "",
                    };
                    lines.Insert(iLast + 1, RowLine(BuildRow(theader, map)));
                }
                File.WriteAllText(BoardPath, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
                return resultId;
            }
            catch { return null; }
        }

        /// <summary>
        /// 迁移旧数据编码：各分类表格中若存在非本类型前缀的条目（如早期版本备忘行也统一用 T 编码，
        /// 「备忘记录」表里出现 T6），改为本类型编码前缀（M + 编号；优先沿用原数字，冲突则取该前缀下一个可用编号），
        /// 写回看板。返回迁移行数；没有需要迁移的行时不改文件并返回 0。
        /// </summary>
        public int NormalizeLegacyIds()
        {
            if (!File.Exists(BoardPath)) return 0;
            try
            {
                var lines = File.ReadAllLines(BoardPath, Encoding.UTF8).ToList();
                int changed = 0;
                foreach (var def in TaskKind.All)
                {
                    if (!FindTable(lines, def, out var iHead, out var iLast, out _)) continue;
                    for (int i = iHead + 2; i <= iLast; i++)
                    {
                        var raw = lines[i];
                        int p1 = raw.IndexOf('|');
                        if (p1 < 0) continue;
                        int p2 = raw.IndexOf('|', p1 + 1);
                        if (p2 < 0) continue;
                        string id = raw.Substring(p1 + 1, p2 - p1 - 1).Trim();
                        if (!IdRe.IsMatch(id) || id.StartsWith(def.IdPrefix, StringComparison.OrdinalIgnoreCase)) continue;

                        var used = CollectIds(lines);
                        int num = TaskKind.IdNumber(id);
                        string preferred = def.IdPrefix + num;
                        string newId = num > 0 && !used.Contains(preferred)
                            ? preferred
                            : def.IdPrefix + (MaxIdNumber(lines, def.IdPrefix) + 1);
                        lines[i] = raw.Substring(0, p1 + 1) + " " + newId + " " + raw.Substring(p2);
                        changed++;
                    }
                }
                if (changed == 0) return 0;
                File.WriteAllText(BoardPath, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
                return changed;
            }
            catch { return 0; }
        }

        /// <summary>把指定任务行最后的状态单元格改为 newStatus，并写回文件（仅任务类表格；备忘类没有状态）。</summary>
        public bool SetStatus(string taskId, string newStatus)
        {
            if (!File.Exists(BoardPath)) return false;
            newStatus = TaskStatus.Normalize(newStatus);
            List<string> lines;
            try { lines = File.ReadAllLines(BoardPath, Encoding.UTF8).ToList(); }
            catch { return false; }
            if (!FindTable(lines, TaskKind.TaskDef, out var iHead, out var iLast, out _)) return false;
            bool changed = false;
            for (int i = iHead + 2; i <= iLast; i++)
            {
                var s = lines[i].Trim();
                if (!s.StartsWith("|")) continue;
                var cells = SplitCells(s);
                if (cells.Count < 6 || cells[0] != taskId) continue;

                int lastPipe = lines[i].LastIndexOf('|');
                if (lastPipe < 0) continue;
                int prevPipe = lines[i].LastIndexOf('|', lastPipe - 1);
                if (prevPipe < 0) continue;

                lines[i] = lines[i].Substring(0, prevPipe + 1) + " `" + newStatus + "` " + lines[i].Substring(lastPipe);
                changed = true;
                break;
            }
            if (changed)
            {
                try { File.WriteAllText(BoardPath, string.Join("\n", lines) + "\n", new UTF8Encoding(false)); }
                catch { return false; }
            }
            return changed;
        }

        /// <summary>
        /// 整表重写各分类表格的数据行（保留表头、分隔行、其它小节与注释文字）。
        /// 每个分类只写自己的独立表格（按表头列顺序）；存在但无数据的分类表保持空表。
        /// </summary>
        public void WriteAllRows(List<TaskItem> tasks)
        {
            if (!File.Exists(BoardPath)) throw new FileNotFoundException("任务看板不存在", BoardPath);
            if (tasks == null) tasks = new List<TaskItem>();
            var lines = File.ReadAllLines(BoardPath, Encoding.UTF8).ToList();
            foreach (var def in TaskKind.All)
            {
                var list = tasks.Where(t => TaskKind.Normalize(t.Kind) == def.Key).ToList();
                bool exists = FindTable(lines, def, out _, out _, out _);
                if (list.Count == 0 && !exists)
                {
                    if (def.Key == TaskKind.Task) throw new InvalidOperationException("找不到「## 即时任务」小节");
                    continue;   // 该分类尚未使用且没有表：不凭空创建空小节
                }
                EnsureSection(lines, def);
                if (!FindTable(lines, def, out var iHead, out var iLast, out var header)) continue;

                var rows = new List<string>();
                foreach (var t in list)
                {
                    var map = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["ID"] = t.Id,
                        ["事项"] = MdEsc(t.Desc),
                        ["时间"] = MdEsc(t.Time),
                        ["地点"] = MdEsc(t.Place),
                        ["人物"] = MdEsc(t.People),
                        ["任务"] = MdEsc(t.Task),
                        ["注意"] = MdEsc(t.Note),
                        ["其他"] = MdEsc(t.Other),
                        ["责任人"] = def.IsTask ? MdEsc(t.Owner) : "",
                        ["截止"] = MdEsc(t.DueText),
                        ["提出日期"] = MdEsc(t.Proposed),
                        ["状态"] = def.IsTask ? "`" + TaskStatus.Normalize(t.Status) + "`" : "",
                    };
                    rows.Add(RowLine(BuildRow(header, map)));
                }
                int count = iLast - (iHead + 1);
                if (count > 0) lines.RemoveRange(iHead + 2, count);
                lines.InsertRange(iHead + 2, rows);
            }
            File.WriteAllText(BoardPath, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        }

        // ------------------------------------------------------------ 状态文件

        public WidgetState LoadState()
        {
            var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            try
            {
                if (File.Exists(StatePath))
                {
                    var st = JsonSerializer.Deserialize<WidgetState>(File.ReadAllText(StatePath, Encoding.UTF8), opts);
                    if (st != null) return st;
                }
            }
            catch { /* ignore */ }

            // 兼容旧版：状态文件曾在 %LOCALAPPDATA%\Smart2To\widget_state.json，读到后迁移到新位置
            // 仅在默认状态路径下迁移，显式指定状态路径（自检 / 隔离预览）时不读取本机旧数据
            try
            {
                if (string.Equals(Path.GetFullPath(StatePath), Path.GetFullPath(DefaultStatePath()), StringComparison.OrdinalIgnoreCase))
                {
                    var legacyRuntime = LegacyRuntimeDataDir();
                    var legacyState = string.IsNullOrEmpty(legacyRuntime) ? null : Path.Combine(legacyRuntime, "widget_state.json");
                    if (legacyState != null && File.Exists(legacyState))
                    {
                        var st = JsonSerializer.Deserialize<WidgetState>(File.ReadAllText(legacyState, Encoding.UTF8), opts);
                        if (st != null)
                        {
                            SaveState(st);
                            return st;
                        }
                    }
                }
            }
            catch { /* ignore */ }

            // 更早版本：状态文件曾在 <看板目录>\.workbuddy\widget_state.json，读到后迁移到新位置
            try
            {
                var root = Path.GetDirectoryName(BoardPath);
                var legacy = string.IsNullOrEmpty(root) ? null : Path.Combine(root, ".workbuddy", "widget_state.json");
                if (legacy != null && File.Exists(legacy))
                {
                    var st = JsonSerializer.Deserialize<WidgetState>(File.ReadAllText(legacy, Encoding.UTF8), opts);
                    if (st != null)
                    {
                        SaveState(st);
                        return st;
                    }
                }
            }
            catch { /* ignore */ }
            return new WidgetState();
        }

        /// <summary>把状态文件里的某个字段（如 LastChange）原子替换，保留其余字段。</summary>
        public WidgetState UpdateState(Action<WidgetState> mutate)
        {
            var st = LoadState();
            mutate(st);
            SaveState(st);
            return st;
        }

        public void SaveState(WidgetState state)
        {
            try
            {
                var dir = Path.GetDirectoryName(StatePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(StatePath, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = false }), new UTF8Encoding(false));
            }
            catch { /* ignore */ }
        }
    }
}
