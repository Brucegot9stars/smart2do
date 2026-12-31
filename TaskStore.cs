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
        /// <summary>是否显示已完成任务（缺省显示，置灰展示）</summary>
        public bool? ShowDone { get; set; }
        /// <summary>时间线树布局：0 左侧（默认）、1 中间（左右交替）、2 右侧</summary>
        public int? TimelineLayout { get; set; }
        /// <summary>最近一次被标记完成/废弃的任务，用于撤销恢复：T2|进行中|1726215300000</summary>
        public string LastChange { get; set; }
        /// <summary>任务级外观覆盖（自定义颜色 / 手动高亮），按任务 ID 保存；未设置的任务按默认规则展示。</summary>
        public Dictionary<string, TaskStyle> TaskStyles { get; set; }
    }

    /// <summary>
    /// 任务看板（Markdown）的读写：解析「即时任务」表、回写状态、整表重写（供 SQLite 导出使用）。
    /// </summary>
    public class TaskBoard
    {
        private static readonly Regex DateRe = new Regex(
            @"(\d{4})-(\d{1,2})-(\d{1,2})(?:\s+(\d{1,2}):(\d{2}))?",
            RegexOptions.Compiled);

        private static readonly Regex IdRe = new Regex(@"^T\d+$", RegexOptions.Compiled);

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

        private static DateTime? ParseDeadline(string text)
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

        /// <summary>读取「即时任务」表的全部任务（带状态/备注等全部列）。</summary>
        public List<TaskItem> ReadBoardTasks()
        {
            var result = new List<TaskItem>();
            if (!File.Exists(BoardPath)) return result;

            string[] lines;
            try { lines = File.ReadAllLines(BoardPath, Encoding.UTF8); }
            catch { return result; }   // 文件正被其它程序占用/改写时不崩溃，等下次刷新
            bool inSection = false;
            // 表头列索引（按列名定位，兼容旧版 6 列与新 12 列）
            var col = new Dictionary<string, int>();
            int order = 0;
            foreach (var raw in lines)
            {
                var s = raw.Trim();
                if (s.StartsWith("## "))
                {
                    inSection = s.StartsWith("## 即时任务");
                    col.Clear();
                    continue;
                }
                if (!inSection || !s.StartsWith("|")) continue;

                var cells = SplitCells(s);
                // 表头行：以 "ID" 开头（本方法支持任意数据小节，所以只要在表格区里就识别表头）
                if (cells.Count > 0 && cells[0] == "ID")
                {
                    col.Clear();
                    for (int i = 0; i < cells.Count; i++) col[cells[i]] = i;
                    continue;
                }
                if (cells.Count < 6 || !IdRe.IsMatch(cells[0])) continue;

                string Get(string name)
                {
                    return col.TryGetValue(name, out var idx) && idx < cells.Count ? cells[idx] : "";
                }

                // 旧版布局：ID | 事项 | 责任人 | 截止 | 提出日期 | 状态
                string owner = col.ContainsKey("责任人") ? Get("责任人") : (cells.Count > 2 ? cells[2] : "");
                string dueText = col.ContainsKey("截止") ? Get("截止") : (cells.Count > 3 ? cells[3] : "");
                string proposed = col.ContainsKey("提出日期") ? Get("提出日期") : (cells.Count > 4 ? cells[4] : "");
                string status = (col.ContainsKey("状态") ? Get("状态") : (cells.Count > 5 ? cells[5] : "")).Trim('`', ' ');

                result.Add(new TaskItem
                {
                    Id = cells[0],
                    Desc = col.ContainsKey("事项") ? Get("事项") : cells[1],
                    Time = Get("时间"),
                    Place = Get("地点"),
                    People = Get("人物"),
                    Task = Get("任务"),
                    Note = Get("注意"),
                    Other = Get("其他"),
                    Owner = owner,
                    DueText = dueText,
                    Proposed = proposed,
                    Due = ParseDeadline(dueText),
                    Status = status,
                    BoardOrder = order++,
                });
            }
            return result;
        }

        /// <summary>按 Markdown 规则筛选 3 天内到期/已逾期且可见的项（SQLite 不可用时的回退路径；自检也用它）。</summary>
        public List<TaskItem> VisibleTasks(DateTime now, int windowDays = 3)
        {
            var list = new List<TaskItem>();
            foreach (var t in ReadBoardTasks())
            {
                // 已完成的任务仍保留在时间轴里（置灰显示），只有「已废弃」不展示
                if (t.Status != "进行中" && t.Status != "待确认" && t.Status != "已完成") continue;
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

        /// <summary>新增一条即时任务：按表头列名写入「即时任务」表末尾，返回新任务 ID；失败返回 null。</summary>
        public string AddTask(string matter, string time, string place, string people, string task, string note, string other,
                              string owner, string dueText)
        {
            if (!File.Exists(BoardPath)) return null;
            try
            {
                var lines = File.ReadAllLines(BoardPath, Encoding.UTF8).ToList();
                int iSec = lines.FindIndex(l => l.Trim().StartsWith("## 即时任务"));
                if (iSec < 0) return null;

                // 表头
                int iHead = -1;
                for (int i = iSec + 1; i < lines.Count; i++)
                {
                    var t = lines[i].Trim();
                    if (t.StartsWith("## ")) break;
                    if (t.StartsWith("|") && SplitCells(t).Count > 0 && SplitCells(t)[0] == "ID") { iHead = i; break; }
                }
                if (iHead < 0) return null;
                var header = SplitCells(lines[iHead]);

                // 现有任务编号 → 取最大 + 1
                int maxId = 0;
                int lastRow = iHead + 1;
                for (int i = iHead + 2; i < lines.Count; i++)
                {
                    var t = lines[i].Trim();
                    if (t.StartsWith("## ") || !t.StartsWith("|")) break;
                    var c = SplitCells(t);
                    if (c.Count > 0 && IdRe.IsMatch(c[0]) && int.TryParse(c[0].Substring(1), out int n) && n > maxId) maxId = n;
                    lastRow = i;
                }
                string newId = "T" + (maxId + 1);

                string Esc(string v) => (v ?? "").Replace("|", "\\|").Replace("\r", "").Replace("\n", " ").Trim();
                var map = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["ID"] = newId,
                    ["事项"] = Esc(matter),
                    ["时间"] = Esc(time),
                    ["地点"] = Esc(place),
                    ["人物"] = Esc(people),
                    ["任务"] = Esc(task),
                    ["注意"] = Esc(note),
                    ["其他"] = Esc(other),
                    ["责任人"] = Esc(owner),
                    ["截止"] = Esc(dueText),
                    ["提出日期"] = DateTime.Now.ToString("MM-dd"),
                    ["状态"] = "`进行中`",
                };
                var row = new List<string>();
                foreach (var h in header)
                {
                    row.Add(map.TryGetValue(h, out var v) ? v : "");
                }
                lines.Insert(lastRow + 1, "| " + string.Join(" | ", row) + " |");
                File.WriteAllText(BoardPath, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
                return newId;
            }
            catch { return null; }
        }

        /// <summary>把指定任务行最后的状态单元格改为 newStatus，并写回文件。</summary>
        public bool SetStatus(string taskId, string newStatus)
        {
            if (!File.Exists(BoardPath)) return false;
            string[] lines;
            try { lines = File.ReadAllLines(BoardPath, Encoding.UTF8); }
            catch { return false; }
            bool changed = false;
            for (int i = 0; i < lines.Length; i++)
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
        /// 整表重写「即时任务」的数据行（保留表头、分隔行、其它小节与注释文字）。
        /// 按表头列顺序输出。
        /// </summary>
        public void WriteAllRows(List<TaskItem> tasks)
        {
            if (!File.Exists(BoardPath)) throw new FileNotFoundException("任务看板不存在", BoardPath);
            var lines = File.ReadAllLines(BoardPath, Encoding.UTF8).ToList();
            int iSec = lines.FindIndex(l => l.Trim().StartsWith("## 即时任务"));
            if (iSec < 0) throw new InvalidOperationException("找不到「## 即时任务」小节");
            int iHead = -1;
            for (int i = iSec + 1; i < lines.Count; i++)
            {
                var t = lines[i].Trim();
                if (t.StartsWith("## ")) break;
                if (t.StartsWith("|") && SplitCells(t).Count > 0 && SplitCells(t)[0] == "ID") { iHead = i; break; }
            }
            if (iHead < 0) throw new InvalidOperationException("找不到即时任务表头");
            int iLast = iHead + 1;
            for (int i = iHead + 2; i < lines.Count; i++)
            {
                var t = lines[i].Trim();
                if (!t.StartsWith("|") || t.StartsWith("## ")) break;
                iLast = i;
            }
            var header = SplitCells(lines[iHead]);

            string Esc(string v) => (v ?? "").Replace("|", "\\|").Replace("\r", "").Replace("\n", " ").Trim();
            var rows = new List<string>();
            foreach (var t in tasks)
            {
                var map = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["ID"] = t.Id,
                    ["事项"] = Esc(t.Desc),
                    ["时间"] = Esc(t.Time),
                    ["地点"] = Esc(t.Place),
                    ["人物"] = Esc(t.People),
                    ["任务"] = Esc(t.Task),
                    ["注意"] = Esc(t.Note),
                    ["其他"] = Esc(t.Other),
                    ["责任人"] = Esc(t.Owner),
                    ["截止"] = Esc(t.DueText),
                    ["提出日期"] = Esc(t.Proposed),
                    ["状态"] = "`" + (t.Status ?? "") + "`",
                };
                var cells = new List<string>();
                foreach (var h in header) cells.Add(map.TryGetValue(h, out var v) ? v : "");
                rows.Add("| " + string.Join(" | ", cells) + " |");
            }

            lines.RemoveRange(iHead + 2, iLast - (iHead + 1));
            lines.InsertRange(iHead + 2, rows);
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
