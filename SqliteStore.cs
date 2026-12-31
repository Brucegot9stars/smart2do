using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace DesktopMemo
{
    /// <summary>
    /// 备忘录的 SQLite 存储：数据库文件放在默认工作目录（家目录下的 .smart2do），默认文件名 smart2do.db。
    /// 与 任务看板.md 是双写关系——Markdown 仍是人可读的主稿，SQLite 是结构化查询/同步层。
    /// 同步规则（见 SyncFromMarkdown）：
    ///   - 以任务 ID 为主键：Markdown 里有的任务在库里没有就插入，两边都在则按内容合并；
    ///   - Markdown 里删掉的任务，库里对应行也删除；
    ///   - 内容冲突时用 row_hash 判定谁变了：Markdown 变了以 Markdown 为准，只有库里变了则保留库里的值并准备回写 Markdown。
    /// </summary>
    public class SqliteStore
    {
        public const string DefaultDirName = ".smart2do";
        public const string DefaultDbFileName = "smart2do.db";

        public string DbPath { get; }
        /// <summary>最近一次同步产生的错误（null 表示正常）。</summary>
        public string LastError { get; private set; }

        public SqliteStore() : this(DefaultDbPath()) { }

        public SqliteStore(string dbPath)
        {
            DbPath = dbPath;
        }

        /// <summary>默认工作目录：%USERPROFILE%\.smart2do</summary>
        public static string DefaultWorkingDir()
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrEmpty(home)) home = AppContext.BaseDirectory;
            return Path.Combine(home, DefaultDirName);
        }

        public static string DefaultDbPath()
        {
            return Path.Combine(DefaultWorkingDir(), DefaultDbFileName);
        }

        private SqliteConnection Open()
        {
            var dir = Path.GetDirectoryName(DbPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var cs = new SqliteConnectionStringBuilder
            {
                DataSource = DbPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Private,
                Pooling = false,          // 便签每 7s 查一次，短连接避免文件句柄长期占用（导出/备份不被锁）
                DefaultTimeout = 1,       // 秒；被别的进程短暂锁住时不要卡住 UI 线程
            }.ToString();
            var conn = new SqliteConnection(cs);
            conn.Open();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA busy_timeout=1000;";
                cmd.ExecuteNonQuery();
            }
            EnsureSchema(conn);
            return conn;
        }

        private static void EnsureSchema(SqliteConnection conn)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS meta (
    key   TEXT PRIMARY KEY,
    value TEXT NOT NULL DEFAULT ''
);
-- 独立任务耗时记录表（番茄钟专注段）：每次开始/暂停/继续/重置/停止/切换都会写入或更新对应记录
CREATE TABLE IF NOT EXISTS focus_sessions (
    id                 INTEGER PRIMARY KEY AUTOINCREMENT,
    task_id            TEXT NOT NULL,
    task_title         TEXT NOT NULL DEFAULT '',
    segment_no         INTEGER NOT NULL DEFAULT 1,
    start_reason       TEXT NOT NULL DEFAULT 'start',   -- start / resume / reset_keep
    started_at         TEXT NOT NULL,                   -- 本计时段开始时间 yyyy-MM-dd HH:mm:ss
    ended_at           TEXT,                            -- 本计时段结束时间（进行中为 NULL）
    duration_seconds   REAL NOT NULL DEFAULT 0,         -- 本段专注时长（秒）
    pomodoro_count     REAL NOT NULL DEFAULT 0,         -- 本段折算番茄数（有效时长 / 25min，保留两位小数）
    suspend_started_at TEXT,                            -- 挂起（中断）开始时间
    resumed_at         TEXT,                            -- 挂起后恢复时间
    suspend_seconds    REAL NOT NULL DEFAULT 0,         -- 挂起中断累计时长（秒）
    end_reason         TEXT NOT NULL DEFAULT 'running', -- running / paused / switched / stopped / reset
    day                TEXT NOT NULL DEFAULT '',        -- 归属日期 yyyy-MM-dd（年度/日统计）
    created_at         TEXT NOT NULL DEFAULT (datetime('now','localtime')),
    updated_at         TEXT NOT NULL DEFAULT (datetime('now','localtime'))
);
CREATE INDEX IF NOT EXISTS idx_focus_task ON focus_sessions(task_id);
CREATE INDEX IF NOT EXISTS idx_focus_day ON focus_sessions(day);
CREATE INDEX IF NOT EXISTS idx_focus_started ON focus_sessions(started_at);";
                cmd.ExecuteNonQuery();
            }

            // 每个时间轴分类独占一张数据表（任务类 → tasks，备忘类 → memos，…），表结构一致、数据互不混放
            foreach (var def in TaskKind.All)
            {
                var t = def.Table;
                using var tc = conn.CreateCommand();
                tc.CommandText = $@"
CREATE TABLE IF NOT EXISTS {t} (
    id            TEXT PRIMARY KEY,
    matter        TEXT NOT NULL DEFAULT '',
    time_text     TEXT NOT NULL DEFAULT '',
    place         TEXT NOT NULL DEFAULT '',
    people        TEXT NOT NULL DEFAULT '',
    task_text     TEXT NOT NULL DEFAULT '',
    note          TEXT NOT NULL DEFAULT '',
    other_text    TEXT NOT NULL DEFAULT '',
    owner         TEXT NOT NULL DEFAULT '',
    due_text      TEXT NOT NULL DEFAULT '',
    due_at        TEXT,
    proposed      TEXT NOT NULL DEFAULT '',
    status        TEXT NOT NULL DEFAULT '',
    source        TEXT NOT NULL DEFAULT '任务看板.md',
    board_order   INTEGER NOT NULL DEFAULT 0,
    md_hash       TEXT,
    dirty         INTEGER NOT NULL DEFAULT 0,
    row_hash      TEXT NOT NULL DEFAULT '',
    created_at    TEXT NOT NULL DEFAULT (datetime('now','localtime')),
    updated_at    TEXT NOT NULL DEFAULT (datetime('now','localtime'))
);
CREATE INDEX IF NOT EXISTS idx_{t}_status ON {t}(status);
CREATE INDEX IF NOT EXISTS idx_{t}_due ON {t}(due_at);";
                tc.ExecuteNonQuery();
            }

            // 旧库迁移：focus_sessions 增加「耗费番茄数」列（每 25min 有效工时折算 1 个番茄，两位小数），
            // 并按已有 duration_seconds 回填历史记录
            if (!HasColumn(conn, "focus_sessions", "pomodoro_count"))
            {
                using var alter = conn.CreateCommand();
                alter.CommandText = @"ALTER TABLE focus_sessions ADD COLUMN pomodoro_count REAL NOT NULL DEFAULT 0;
UPDATE focus_sessions SET pomodoro_count = ROUND(duration_seconds / 1500.0, 2) WHERE duration_seconds > 0 AND pomodoro_count = 0;";
                alter.ExecuteNonQuery();
            }
        }

        private static bool HasColumn(SqliteConnection conn, string table, string column)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA table_info(" + table + ")";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (string.Equals(r.GetString(1), column, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // ------------------------------------------------------------ 指纹（冲突判定用）

        private static string RowHash(string id, string matter, string time, string place, string people,
            string task, string note, string other, string owner, string due, string proposed, string status)
        {
            var s = string.Join("\u001f", new[] { id, matter, time, place, people, task, note, other, owner, due, proposed, status });
            return Sha256(s);
        }

        private static string Sha256(string s)
        {
            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(s));
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        private static TaskItem RowFromMarkdown(TaskItem t, string source, int order)
        {
            return new TaskItem
            {
                Id = t.Id,
                Kind = TaskKind.Normalize(t.Kind),
                Desc = t.Desc ?? "",
                Time = t.Time ?? "",
                Place = t.Place ?? "",
                People = t.People ?? "",
                Task = t.Task ?? "",
                Note = t.Note ?? "",
                Other = t.Other ?? "",
                Owner = t.Owner ?? "",
                DueText = t.DueText ?? "",
                Proposed = t.Proposed ?? "",
                Due = t.Due,
                Status = TaskKind.IsTask(t.Kind) ? TaskStatus.Normalize(t.Status) : "",
                Source = source,
                BoardOrder = order,
            };
        }

        // ------------------------------------------------------------ 同步 Markdown → SQLite

        /// <summary>
        /// 把任务看板（Markdown）同步进 SQLite。返回本次是否有任何变化（插入/更新/删除）。
        /// 冲突按 row_hash 判定：MD 内容变了以 MD 为准；只有库里变了则保留库里的值并置 NeedsExport=true。
        /// </summary>
        public bool SyncFromMarkdown(string boardPath, string sourceLabel, out List<TaskItem> merged, out bool needsExport)
        {
            if (string.IsNullOrEmpty(sourceLabel)) sourceLabel = "任务看板.md";
            merged = new List<TaskItem>();
            needsExport = false;
            LastError = null;
            try
            {
                var current = new TaskBoard(boardPath).ReadBoardTasks();
                var md = new List<TaskItem>();
                for (int i = 0; i < current.Count; i++) md.Add(RowFromMarkdown(current[i], sourceLabel, i));

                string mdFileHash = "";
                try { mdFileHash = File.Exists(boardPath) ? Sha256(File.ReadAllText(boardPath, Encoding.UTF8)) : ""; } catch { }

                bool changed = false;
                bool hadConflict = false;
                using var conn = Open();
                using var tx = conn.BeginTransaction();

                // 2) 按分类逐表对比：每个分类只读写自己的数据表；跨类型修改（转表）表现为原表删除 + 目标表插入
                foreach (var def in TaskKind.All)
                {
                    var mdKind = md.Where(x => TaskKind.Normalize(x.Kind) == def.Key).ToList();
                    var existing = ReadRows(conn, tx, def.Table);
                    var mdIds = new HashSet<string>(mdKind.Select(x => x.Id));

                    // 删除：该分类的 Markdown 表格里已不存在的条目
                    foreach (var id in existing.Keys.Where(k => !mdIds.Contains(k)).ToList())
                    {
                        using var del = conn.CreateCommand();
                        del.Transaction = tx;
                        del.CommandText = $"DELETE FROM {def.Table} WHERE id = $id";
                        del.Parameters.AddWithValue("$id", id);
                        del.ExecuteNonQuery();
                        changed = true;
                        existing.Remove(id);
                    }

                    // 插入 / 更新
                    foreach (var m in mdKind)
                    {
                        string mdRowHash = RowHash(m.Id, m.Desc, m.Time, m.Place, m.People, m.Task, m.Note, m.Other, m.Owner, m.DueText, m.Proposed, m.Status);
                        if (!existing.TryGetValue(m.Id, out var ex))
                        {
                            Upsert(conn, tx, m, mdRowHash, def.Table); SetMdHash(conn, tx, def.Table, m.Id, mdRowHash);
                            m.Hash = mdRowHash;
                            merged.Add(m);
                            changed = true;
                            continue;
                        }

                        string dbRowHash = RowHash(ex.Id, ex.Desc, ex.Time, ex.Place, ex.People, ex.Task, ex.Note, ex.Other, ex.Owner, ex.DueText, ex.Proposed, ex.Status);
                        bool mdChanged = mdRowHash != (ex.MdHash ?? "");
                        bool dbChanged = dbRowHash != (ex.RowHash ?? "");

                        if (mdChanged)
                        {
                            // Markdown 内容变了：以 Markdown 为准（清掉库侧脏标记）
                            if (dbChanged || ex.Dirty) hadConflict = true;
                            Upsert(conn, tx, m, mdRowHash, def.Table); SetMdHash(conn, tx, def.Table, m.Id, mdRowHash); MarkDirty(conn, tx, def.Table, m.Id, false);
                            m.Hash = mdRowHash;
                            merged.Add(m);
                            changed = true;
                        }
                        else if (ex.Dirty || dbChanged)
                        {
                            // Markdown 没变、库侧改过（dirty 或哈希不符）：保留库里的内容，准备回写 Markdown
                            var keep = ex;
                            keep.Hash = dbRowHash;
                            keep.RowHash = dbRowHash;
                            keep.MdHash = ex.MdHash ?? "";
                            merged.Add(keep);
                            needsExport = true;
                        }
                        else
                        {
                            // 内容一致；顺序/来源等元数据有变就顺带刷新
                            m.Hash = mdRowHash;
                            merged.Add(m);
                            if (ex.Source != m.Source || ex.BoardOrder != m.BoardOrder)
                            {
                                Upsert(conn, tx, m, mdRowHash, def.Table); SetMdHash(conn, tx, def.Table, m.Id, mdRowHash);
                                changed = true;
                            }
                        }
                    }
                }

                // 3) 记录源文件指纹；有未回写改动的清掉导出标记，否则清元标记（下次定时检查避免空跑）
                if (needsExport) SetMeta(conn, tx, "pending_export", "1");
                else ClearMeta(conn, tx, "pending_export");
                SetMeta(conn, tx, "source_file", boardPath);
                SetMeta(conn, tx, "source_hash", mdFileHash);
                SetMeta(conn, tx, "synced_at", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

                tx.Commit();
                HadConflict = hadConflict;
                return changed;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        /// <summary>最近一次 SyncFromMarkdown 中，两边同一任务内容不同、最终以 Markdown 为准的情况。</summary>
        public bool HadConflict { get; private set; }

        private static void SetMeta(SqliteConnection conn, SqliteTransaction tx, string key, string value)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO meta(key, value) VALUES($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$v", value ?? "");
            cmd.ExecuteNonQuery();
        }

        public string GetMeta(string key)
        {
            try
            {
                using var conn = Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT value FROM meta WHERE key = $k";
                cmd.Parameters.AddWithValue("$k", key);
                return cmd.ExecuteScalar() as string;
            }
            catch { return null; }
        }



        private static void MarkDirty(SqliteConnection conn, SqliteTransaction tx, string table, string id, bool dirty)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"UPDATE {table} SET dirty = $d WHERE id = $id";
            cmd.Parameters.AddWithValue("$d", dirty ? 1 : 0);
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
            // 记录库里还有未回写的改动（供便签每 7 秒检查时触发回写，而不必等 Markdown 文件变化）
            if (dirty) SetMeta(conn, tx, "pending_export", "1");
        }

        private static void ClearMeta(SqliteConnection conn, SqliteTransaction tx, string key)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM meta WHERE key = $k";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.ExecuteNonQuery();
        }

        /// <summary>库里是否有待回写 Markdown 的改动（dirty 行）。</summary>
        public int CountDirty()
        {
            try
            {
                using var conn = Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM tasks WHERE dirty = 1";
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
            catch { return 0; }
        }

        private static void SetMdHash(SqliteConnection conn, SqliteTransaction tx, string table, string id, string mdHash)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"UPDATE {table} SET md_hash = $h WHERE id = $id";
            cmd.Parameters.AddWithValue("$h", mdHash ?? "");
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }

        /// <summary>写入/更新一行内容字段（不触碰 md_hash，由调用方决定何时对齐 md_hash）。</summary>
        private static void Upsert(SqliteConnection conn, SqliteTransaction tx, TaskItem t, string rowHash, string table)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            // 说明：md_hash 只有在 Markdown 内容变化时才更新，其余情况保留旧值，
            // 这样库侧改动（row_hash 变而 md_hash 未变）在下次同步时能被识别为「只有库变了」。
            // 说明：md_hash 记录「上次与 Markdown 内容一致的指纹」，只在内容一致（或 md 改后重新对齐）时由调用方单独更新；
            // 库里因为库侧修改而变化时不动 md_hash，这样下次同步能识别「只有库变了」并回写 Markdown。
            cmd.CommandText = $@"
INSERT INTO {table}(id, matter, time_text, place, people, task_text, note, other_text, owner, due_text, due_at, proposed, status, source, board_order, md_hash, row_hash, updated_at)
VALUES($id, $matter, $time, $place, $people, $task, $note, $other, $owner, $due, $dueAt, $proposed, $status, $source, $order, '', $rowHash, datetime('now','localtime'))
ON CONFLICT(id) DO UPDATE SET
    matter = excluded.matter, time_text = excluded.time_text, place = excluded.place, people = excluded.people,
    task_text = excluded.task_text, note = excluded.note, other_text = excluded.other_text,
    owner = excluded.owner, due_text = excluded.due_text, due_at = excluded.due_at,
    proposed = excluded.proposed, status = excluded.status, source = excluded.source,
    board_order = excluded.board_order,
    row_hash = excluded.row_hash,
    updated_at = datetime('now','localtime')";
            cmd.Parameters.AddWithValue("$id", t.Id);
            cmd.Parameters.AddWithValue("$matter", t.Desc ?? "");
            cmd.Parameters.AddWithValue("$time", t.Time ?? "");
            cmd.Parameters.AddWithValue("$place", t.Place ?? "");
            cmd.Parameters.AddWithValue("$people", t.People ?? "");
            cmd.Parameters.AddWithValue("$task", t.Task ?? "");
            cmd.Parameters.AddWithValue("$note", t.Note ?? "");
            cmd.Parameters.AddWithValue("$other", t.Other ?? "");
            cmd.Parameters.AddWithValue("$owner", t.Owner ?? "");
            cmd.Parameters.AddWithValue("$due", t.DueText ?? "");
            cmd.Parameters.AddWithValue("$dueAt", t.Due.HasValue ? t.Due.Value.ToString("yyyy-MM-dd HH:mm") : (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$proposed", t.Proposed ?? "");
            cmd.Parameters.AddWithValue("$status", t.Status ?? "");
            cmd.Parameters.AddWithValue("$source", t.Source ?? "");
            cmd.Parameters.AddWithValue("$order", t.BoardOrder);
            cmd.Parameters.AddWithValue("$rowHash", rowHash);
            cmd.ExecuteNonQuery();
        }

        private static Dictionary<string, TaskItem> ReadRows(SqliteConnection conn, SqliteTransaction tx, string table)
        {
            var map = new Dictionary<string, TaskItem>(StringComparer.Ordinal);
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $@"SELECT id, matter, time_text, place, people, task_text, note, other_text, owner, due_text,
                                       COALESCE(due_at, ''), proposed, status, source, board_order, md_hash, row_hash, dirty
                                FROM {table} ORDER BY board_order, id";
            // 说明：列序与下方索引一一对应（0..16），proposed 在 11
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var t = new TaskItem
                {
                    Id = r.GetString(0),
                    Kind = TaskKind.All.FirstOrDefault(d => d.Table == table)?.Key ?? TaskKind.Task,
                    Desc = r.GetString(1),
                    Time = r.GetString(2),
                    Place = r.GetString(3),
                    People = r.GetString(4),
                    Task = r.GetString(5),
                    Note = r.GetString(6),
                    Other = r.GetString(7),
                    Owner = r.GetString(8),
                    DueText = r.GetString(9),
                    Due = ParseStoredDue(r.GetString(10)),
                    Proposed = r.GetString(11),
                    Status = table == TaskKind.TaskDef.Table ? TaskStatus.Normalize(r.GetString(12)) : "",
                    Source = r.GetString(13),
                    BoardOrder = r.GetInt32(14),
                    MdHash = r.GetString(15),
                    RowHash = r.GetString(16),
                    Dirty = r.GetInt32(17) != 0,
                };
                map[t.Id] = t;
            }
            return map;
        }

        private static DateTime? ParseStoredDue(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            return DateTime.TryParseExact(s, "yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var d) ? d : (DateTime?)null;
        }

        /// <summary>是否存在某个 ID（同步前判断 AddTask 产生的 ID 是否冲突用；在全部类型表中查找）。</summary>
        public bool HasTask(string id)
        {
            try
            {
                using var conn = Open();
                foreach (var def in TaskKind.All)
                {
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = $"SELECT 1 FROM {def.Table} WHERE id = $id LIMIT 1";
                    cmd.Parameters.AddWithValue("$id", id ?? "");
                    if (cmd.ExecuteScalar() != null) return true;
                }
                return false;
            }
            catch { return false; }
        }

        // ------------------------------------------------------------ 读取

        /// <summary>读出全部类型的条目（每个分类从自己的数据表读取，Kind 标记所属分类），Delta 已按 now 计算。</summary>
        public List<TaskItem> ReadBoardTasks(DateTime now)
        {
            LastError = null;
            var list = new List<TaskItem>();
            try
            {
                using var conn = Open();
                foreach (var def in TaskKind.All)
                {
                    bool isTask = def.IsTask;
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = $@"SELECT id, matter, time_text, place, people, task_text, note, other_text, owner, due_text,
                                               COALESCE(due_at, ''), proposed, status, source, board_order
                                        FROM {def.Table} ORDER BY board_order, id";
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        var due = ParseStoredDue(r.GetString(10));
                        var t = new TaskItem
                        {
                            Id = r.GetString(0),
                            Kind = def.Key,
                            Desc = r.GetString(1),
                            Time = r.GetString(2),
                            Place = r.GetString(3),
                            People = r.GetString(4),
                            Task = r.GetString(5),
                            Note = r.GetString(6),
                            Other = r.GetString(7),
                            Owner = isTask ? r.GetString(8) : "",
                            DueText = r.GetString(9),
                            Due = due,
                            Proposed = r.GetString(11),
                            Status = isTask ? TaskStatus.Normalize(r.GetString(12)) : "",
                            Source = r.GetString(13),
                            BoardOrder = r.GetInt32(14),
                        };
                        if (due.HasValue) t.Delta = due.Value - now;
                        list.Add(t);
                    }
                }
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
            return list;
        }

        /// <summary>时间窗口内到期或已逾期、且状态可见的条目（任务类除取消外均可见；备忘类始终可见），按截止时间排序。</summary>
        public List<TaskItem> VisibleTasks(DateTime now, int windowDays = 3)
        {
            return ReadBoardTasks(now)
                .Where(t => TaskKind.Normalize(t.Kind) != TaskKind.Task || TaskStatus.IsVisible(t.Status))
                .Where(t => t.Due != null && (t.Delta.TotalSeconds < 0 || t.Delta <= TimeSpan.FromDays(windowDays)))
                .OrderBy(t => t.Due)
                .ToList();
        }

        // ------------------------------------------------------------ 写回任务看板（MD）

        /// <summary>
        /// 把 SQLite 里的全部任务按看板原有列序重新生成「即时任务」表格（保留表头、其它小节与注释）。
        /// 返回是否成功写入。
        /// </summary>
        public bool ExportToBoard(string boardPath)
        {
            LastError = null;
            try
            {
                var board = new TaskBoard(boardPath);
                var tasks = ReadBoardTasks(DateTime.Now);
                board.WriteAllRows(tasks);
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// 更新单个任务的状态（仅任务类表 tasks；备忘类没有状态）。
        /// 语义：标记为库侧修改——md_hash 保持旧值、row_hash 设为新内容哈希，下次 SyncFromMarkdown 能识别「只有库变了」并回写 Markdown。
        /// </summary>
        public bool UpdateStatus(string taskId, string newStatus)
        {
            LastError = null;
            try
            {
                var table = TaskKind.TaskDef.Table;
                using var conn = Open();
                using var tx = conn.BeginTransaction();
                var existing = ReadRows(conn, tx, table);
                if (!existing.TryGetValue(taskId, out var t)) return false;
                t.Status = TaskStatus.Normalize(newStatus);
                string h = RowHash(t.Id, t.Desc ?? "", t.Time ?? "", t.Place ?? "", t.People ?? "", t.Task ?? "", t.Note ?? "", t.Other ?? "",
                    t.Owner ?? "", t.DueText ?? "", t.Proposed ?? "", t.Status ?? "");
                Upsert(conn, tx, t, h, table);
                // 标记为「库侧单独改过」：下次同步时若 Markdown 未变，就以库为准回写 Markdown
                MarkDirty(conn, tx, table, t.Id, true);
                tx.Commit();
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        // ------------------------------------------------------------ 番茄钟任务耗时记录（focus_sessions）

        private const string FocusTimeFmt = "yyyy-MM-dd HH:mm:ss";

        private static string FmtFocusTime(DateTime dt) => dt.ToString(FocusTimeFmt, CultureInfo.InvariantCulture);

        private static string FmtFocusTime(DateTime? dt) => dt.HasValue ? FmtFocusTime(dt.Value) : null;

        private static DateTime? ParseFocusTime(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            return DateTime.TryParseExact(s, FocusTimeFmt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? d : (DateTime?)null;
        }

        /// <summary>新增一段计时记录（开始 / 继续 / 重置后保持状态），返回记录 ID；失败返回 0。</summary>
        public long InsertFocusSegment(string taskId, string taskTitle, int segmentNo, string startReason, DateTime startedAt)
        {
            LastError = null;
            try
            {
                using var conn = Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"INSERT INTO focus_sessions(task_id, task_title, segment_no, start_reason, started_at, ended_at,
    duration_seconds, suspend_started_at, resumed_at, suspend_seconds, end_reason, day, created_at, updated_at)
VALUES($task, $title, $seg, $reason, $start, NULL, 0, NULL, NULL, 0, 'running', $day,
       datetime('now','localtime'), datetime('now','localtime'));
SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$task", taskId ?? "");
                cmd.Parameters.AddWithValue("$title", taskTitle ?? "");
                cmd.Parameters.AddWithValue("$seg", segmentNo);
                cmd.Parameters.AddWithValue("$reason", startReason ?? "start");
                cmd.Parameters.AddWithValue("$start", FmtFocusTime(startedAt));
                cmd.Parameters.AddWithValue("$day", startedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                return Convert.ToInt64(cmd.ExecuteScalar());
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return 0;
            }
        }

        /// <summary>
        /// 结束一段计时（暂停 / 切换挂起 / 停止 / 重置）：写入结束时间、本段时长、挂起中断时间与结束原因。
        /// strictPomodoro（严厉模式）开启时：仅任务已完成（endReason=stopped）或本段已满 25min 才记录番茄数，
        /// 未满 25min 被中断记 0（番茄数口径见 PomodoroMath.CountForSegment）。
        /// </summary>
        public bool CompleteFocusSegment(long id, DateTime endedAt, double durationSeconds, string endReason, DateTime? suspendedAt = null, bool strictPomodoro = false)
        {
            LastError = null;
            try
            {
                using var conn = Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"UPDATE focus_sessions SET
    ended_at = $end,
    duration_seconds = $dur,
    pomodoro_count = $pomo,
    end_reason = $reason,
    suspend_started_at = COALESCE($susp, suspend_started_at),
    updated_at = datetime('now','localtime')
WHERE id = $id";
                cmd.Parameters.AddWithValue("$end", FmtFocusTime(endedAt));
                cmd.Parameters.AddWithValue("$dur", Math.Max(0, durationSeconds));
                cmd.Parameters.AddWithValue("$pomo", PomodoroMath.CountForSegment(durationSeconds, endReason, strictPomodoro));
                cmd.Parameters.AddWithValue("$reason", endReason ?? "stopped");
                cmd.Parameters.AddWithValue("$susp", (object)FmtFocusTime(suspendedAt) ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$id", id);
                return cmd.ExecuteNonQuery() > 0;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        /// <summary>恢复挂起中的段：补写挂起中断时长与恢复时间。</summary>
        public bool ResumeFocusSegment(long id, DateTime suspendedAt, DateTime resumedAt, double suspendSeconds)
        {
            LastError = null;
            try
            {
                using var conn = Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"UPDATE focus_sessions SET
    suspend_started_at = COALESCE(suspend_started_at, $susp),
    resumed_at = $resumed,
    suspend_seconds = $ss,
    updated_at = datetime('now','localtime')
WHERE id = $id";
                cmd.Parameters.AddWithValue("$susp", FmtFocusTime(suspendedAt));
                cmd.Parameters.AddWithValue("$resumed", FmtFocusTime(resumedAt));
                cmd.Parameters.AddWithValue("$ss", Math.Max(0, suspendSeconds));
                cmd.Parameters.AddWithValue("$id", id);
                return cmd.ExecuteNonQuery() > 0;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// 挂起状态下结束段（停止 / 重置 / 切换）：补写挂起中断时长并更新结束原因；
        /// 由于结束原因会从 paused 变为 stopped（完成）等，按新的结束原因与本段已记录时长重新结算番茄数
        /// （严厉模式下「挂起后未满 25min 直接完成任务」仍应记录番茄数）。
        /// </summary>
        public bool CloseSuspendedSegment(long id, DateTime suspendedAt, double suspendSeconds, string endReason, bool strictPomodoro = false)
        {
            LastError = null;
            try
            {
                using var conn = Open();
                double duration = 0;
                using (var q = conn.CreateCommand())
                {
                    q.CommandText = "SELECT duration_seconds FROM focus_sessions WHERE id = $id";
                    q.Parameters.AddWithValue("$id", id);
                    var v = q.ExecuteScalar();
                    if (v != null && v != DBNull.Value) duration = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                }
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"UPDATE focus_sessions SET
    suspend_started_at = COALESCE(suspend_started_at, $susp),
    suspend_seconds = $ss,
    end_reason = $reason,
    pomodoro_count = $pomo,
    updated_at = datetime('now','localtime')
WHERE id = $id";
                cmd.Parameters.AddWithValue("$susp", FmtFocusTime(suspendedAt));
                cmd.Parameters.AddWithValue("$ss", Math.Max(0, suspendSeconds));
                cmd.Parameters.AddWithValue("$reason", endReason ?? "stopped");
                cmd.Parameters.AddWithValue("$pomo", PomodoroMath.CountForSegment(duration, endReason ?? "stopped", strictPomodoro));
                cmd.Parameters.AddWithValue("$id", id);
                return cmd.ExecuteNonQuery() > 0;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        /// <summary>读取耗时记录（可按任务 ID / 年份过滤），按开始时间升序。</summary>
        public List<FocusRecord> ReadFocusRecords(string taskId = null, int? year = null)
        {
            LastError = null;
            var list = new List<FocusRecord>();
            try
            {
                using var conn = Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"SELECT id, task_id, task_title, segment_no, start_reason, started_at, ended_at,
    duration_seconds, suspend_started_at, resumed_at, suspend_seconds, end_reason, day, pomodoro_count
FROM focus_sessions
WHERE ($task IS NULL OR task_id = $task)
  AND ($year IS NULL OR substr(day, 1, 4) = $year)
ORDER BY started_at, id";
                cmd.Parameters.AddWithValue("$task", (object)taskId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$year", year.HasValue ? (object)year.Value.ToString(CultureInfo.InvariantCulture) : DBNull.Value);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    list.Add(new FocusRecord
                    {
                        Id = r.GetInt64(0),
                        TaskId = r.GetString(1),
                        TaskTitle = r.GetString(2),
                        SegmentNo = r.GetInt32(3),
                        StartReason = r.GetString(4),
                        StartedAt = ParseFocusTime(r.GetString(5)) ?? DateTime.MinValue,
                        EndedAt = r.IsDBNull(6) ? (DateTime?)null : ParseFocusTime(r.GetString(6)),
                        DurationSeconds = r.GetDouble(7),
                        SuspendStartedAt = r.IsDBNull(8) ? (DateTime?)null : ParseFocusTime(r.GetString(8)),
                        ResumedAt = r.IsDBNull(9) ? (DateTime?)null : ParseFocusTime(r.GetString(9)),
                        SuspendSeconds = r.GetDouble(10),
                        EndReason = r.GetString(11),
                        Day = r.GetString(12),
                        PomodoroCount = r.IsDBNull(13) ? 0 : r.GetDouble(13),
                    });
                }
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
            return list;
        }

        /// <summary>按任务汇总专注耗时（年度 / 全周期），按总时长降序。</summary>
        public List<FocusTaskSummary> SummarizeFocusByTask(int? year = null)
        {
            LastError = null;
            var list = new List<FocusTaskSummary>();
            try
            {
                using var conn = Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"SELECT task_id, COALESCE(MAX(task_title), ''), COUNT(*),
       COALESCE(SUM(duration_seconds), 0), COALESCE(MAX(ended_at), MAX(started_at), ''),
       COALESCE(SUM(pomodoro_count), 0)
FROM focus_sessions
WHERE ($year IS NULL OR substr(day, 1, 4) = $year)
GROUP BY task_id
ORDER BY SUM(duration_seconds) DESC, task_id";
                cmd.Parameters.AddWithValue("$year", year.HasValue ? (object)year.Value.ToString(CultureInfo.InvariantCulture) : DBNull.Value);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    double total = r.GetDouble(3);
                    list.Add(new FocusTaskSummary
                    {
                        TaskId = r.GetString(0),
                        TaskTitle = r.GetString(1),
                        Segments = r.GetInt32(2),
                        TotalSeconds = total,
                        // 按 time 统计时口径：累加各计时段已记录的番茄数（严厉模式下被中断且未满 25min 的段为 0）
                        PomodoroCount = r.GetDouble(5),
                        LastActivityAt = r.GetString(4),
                    });
                }
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
            return list;
        }

        /// <summary>按日汇总指定年份的专注耗时（年度统计 / 折线图用），按日期升序。</summary>
        public List<FocusDaySummary> SummarizeFocusByDay(int year)
        {
            LastError = null;
            var list = new List<FocusDaySummary>();
            try
            {
                using var conn = Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"SELECT day, COALESCE(SUM(duration_seconds), 0), COUNT(*)
FROM focus_sessions
WHERE substr(day, 1, 4) = $year
GROUP BY day
ORDER BY day";
                cmd.Parameters.AddWithValue("$year", year.ToString(CultureInfo.InvariantCulture));
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    list.Add(new FocusDaySummary
                    {
                        Day = r.GetString(0),
                        TotalSeconds = r.GetDouble(1),
                        Segments = r.GetInt32(2),
                    });
                }
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
            return list;
        }

        /// <summary>指定年份（或不限年份）的专注总时长（秒）。</summary>
        public double TotalFocusSeconds(int? year = null)
        {
            try
            {
                using var conn = Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT COALESCE(SUM(duration_seconds), 0) FROM focus_sessions WHERE ($year IS NULL OR substr(day, 1, 4) = $year)";
                cmd.Parameters.AddWithValue("$year", year.HasValue ? (object)year.Value.ToString(CultureInfo.InvariantCulture) : DBNull.Value);
                return Convert.ToDouble(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return 0;
            }
        }

        /// <summary>某任务的有效专注总时长（秒）：focus_sessions 中该任务全部计时段的 duration_seconds 之和（不含挂起中断）。</summary>
        public double TaskFocusSeconds(string taskId)
        {
            LastError = null;
            try
            {
                using var conn = Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT COALESCE(SUM(duration_seconds), 0) FROM focus_sessions WHERE task_id = $task";
                cmd.Parameters.AddWithValue("$task", taskId ?? "");
                return Convert.ToDouble(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return 0;
            }
        }

        /// <summary>
        /// 某任务耗费番茄数：累加该任务各计时段已记录的 pomodoro_count（两位小数口径已在每段结算时确定）。
        /// 常规模式下即有效总工时 / 25min 折算；严厉模式下未满 25min 被中断的段记 0，未满 25min 但完成时仍记录。
        /// 任务完成时据此写入红章印与时间统计。
        /// </summary>
        public double TaskPomodoroCount(string taskId)
        {
            LastError = null;
            try
            {
                using var conn = Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT COALESCE(SUM(pomodoro_count), 0) FROM focus_sessions WHERE task_id = $task";
                cmd.Parameters.AddWithValue("$task", taskId ?? "");
                double sum = Convert.ToDouble(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                if (double.IsNaN(sum) || sum <= 0) return 0;
                return Math.Round(sum, 2, MidpointRounding.AwayFromZero);
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return 0;
            }
        }

        /// <summary>回写看板后重新记录各分类表的 md/row 指纹，避免下次同步把它当成外部修改。</summary>
        public void MarkExported(string boardPath)
        {
            try
            {
                var current = new TaskBoard(boardPath).ReadBoardTasks();
                using var conn = Open();
                using var tx = conn.BeginTransaction();
                foreach (var def in TaskKind.All)
                {
                    var existing = ReadRows(conn, tx, def.Table);
                    var kindRows = current.Where(x => TaskKind.Normalize(x.Kind) == def.Key).ToList();
                    for (int i = 0; i < kindRows.Count; i++)
                    {
                        var m = RowFromMarkdown(kindRows[i], existing.TryGetValue(kindRows[i].Id, out var old) ? old.Source : "任务看板.md", i);
                        string h = RowHash(m.Id, m.Desc, m.Time, m.Place, m.People, m.Task, m.Note, m.Other, m.Owner, m.DueText, m.Proposed, m.Status);
                        using var cmd = conn.CreateCommand();
                        cmd.Transaction = tx;
                        cmd.CommandText = $"UPDATE {def.Table} SET source = $s, board_order = $o, md_hash = $h, row_hash = $h, dirty = 0 WHERE id = $id";
                        cmd.Parameters.AddWithValue("$s", m.Source ?? "");
                        cmd.Parameters.AddWithValue("$o", i);
                        cmd.Parameters.AddWithValue("$h", h);
                        cmd.Parameters.AddWithValue("$id", m.Id);
                        cmd.ExecuteNonQuery();
                    }
                }
                string fileHash = Sha256(File.ReadAllText(boardPath, Encoding.UTF8));
                ClearMeta(conn, tx, "pending_export");
                SetMeta(conn, tx, "source_hash", fileHash);
                SetMeta(conn, tx, "synced_at", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                tx.Commit();
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
        }
    }
}
