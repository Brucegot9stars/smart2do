using System;
using System.Collections.Generic;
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
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS tasks (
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
    md_hash       TEXT,                         -- 可空：Markdown 内容为空的指纹（库侧单方修改时保留旧值）
    dirty         INTEGER NOT NULL DEFAULT 0,  -- 1=库侧单独改过（Markdown 未变时以库为准回写）
    row_hash      TEXT NOT NULL DEFAULT '',
    created_at    TEXT NOT NULL DEFAULT (datetime('now','localtime')),
    updated_at    TEXT NOT NULL DEFAULT (datetime('now','localtime'))
);
CREATE INDEX IF NOT EXISTS idx_tasks_status ON tasks(status);
CREATE INDEX IF NOT EXISTS idx_tasks_due ON tasks(due_at);
CREATE TABLE IF NOT EXISTS meta (
    key   TEXT PRIMARY KEY,
    value TEXT NOT NULL DEFAULT ''
);";
            cmd.ExecuteNonQuery();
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
                Status = (t.Status ?? "").Trim('`', ' '),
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

                var existing = ReadRows(conn, tx);
                var mdIds = new HashSet<string>(md.Select(x => x.Id));

                // 1) 删除：MD 里已不存在的任务
                foreach (var id in existing.Keys.Where(k => !mdIds.Contains(k)).ToList())
                {
                    using var del = conn.CreateCommand();
                    del.Transaction = tx;
                    del.CommandText = "DELETE FROM tasks WHERE id = $id";
                    del.Parameters.AddWithValue("$id", id);
                    del.ExecuteNonQuery();
                    changed = true;
                    existing.Remove(id);
                }

                // 2) 插入 / 更新
                foreach (var m in md)
                {
                    string mdRowHash = RowHash(m.Id, m.Desc, m.Time, m.Place, m.People, m.Task, m.Note, m.Other, m.Owner, m.DueText, m.Proposed, m.Status);
                    if (!existing.TryGetValue(m.Id, out var ex))
                    {
                        Upsert(conn, tx, m, mdRowHash); SetMdHash(conn, tx, m.Id, mdRowHash);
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
                        Upsert(conn, tx, m, mdRowHash); SetMdHash(conn, tx, m.Id, mdRowHash); MarkDirty(conn, tx, m.Id, false);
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
                            Upsert(conn, tx, m, mdRowHash); SetMdHash(conn, tx, m.Id, mdRowHash);
                            changed = true;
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



        private static void MarkDirty(SqliteConnection conn, SqliteTransaction tx, string id, bool dirty)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE tasks SET dirty = $d WHERE id = $id";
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

        private static void SetMdHash(SqliteConnection conn, SqliteTransaction tx, string id, string mdHash)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE tasks SET md_hash = $h WHERE id = $id";
            cmd.Parameters.AddWithValue("$h", mdHash ?? "");
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }

        /// <summary>写入/更新一行内容字段（不触碰 md_hash，由调用方决定何时对齐 md_hash）。</summary>
        private static void Upsert(SqliteConnection conn, SqliteTransaction tx, TaskItem t, string rowHash)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            // 说明：md_hash 只有在 Markdown 内容变化时才更新，其余情况保留旧值，
            // 这样库侧改动（row_hash 变而 md_hash 未变）在下次同步时能被识别为「只有库变了」。
            // 说明：md_hash 记录「上次与 Markdown 内容一致的指纹」，只在内容一致（或 md 改后重新对齐）时由调用方单独更新；
            // 库里因为库侧修改而变化时不动 md_hash，这样下次同步能识别「只有库变了」并回写 Markdown。
            cmd.CommandText = @"
INSERT INTO tasks(id, matter, time_text, place, people, task_text, note, other_text, owner, due_text, due_at, proposed, status, source, board_order, md_hash, row_hash, updated_at)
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

        private static Dictionary<string, TaskItem> ReadRows(SqliteConnection conn, SqliteTransaction tx)
        {
            var map = new Dictionary<string, TaskItem>(StringComparer.Ordinal);
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = @"SELECT id, matter, time_text, place, people, task_text, note, other_text, owner, due_text,
                                       COALESCE(due_at, ''), proposed, status, source, board_order, md_hash, row_hash, dirty
                                FROM tasks ORDER BY board_order, id";
            // 说明：列序与下方索引一一对应（0..16），proposed 在 11
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var t = new TaskItem
                {
                    Id = r.GetString(0),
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
                    Status = (r.GetString(12) ?? "").Trim('`', ' '),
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

        /// <summary>是否存在某个任务 ID（同步前判断 AddTask 产生的 ID 是否冲突用）。</summary>
        public bool HasTask(string id)
        {
            try
            {
                using var conn = Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT 1 FROM tasks WHERE id = $id LIMIT 1";
                cmd.Parameters.AddWithValue("$id", id ?? "");
                return cmd.ExecuteScalar() != null;
            }
            catch { return false; }
        }

        // ------------------------------------------------------------ 读取

        /// <summary>读出全部任务（按看板顺序），每个任务的 Delta 已按 now 计算。</summary>
        public List<TaskItem> ReadBoardTasks(DateTime now)
        {
            LastError = null;
            var list = new List<TaskItem>();
            try
            {
                using var conn = Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"SELECT id, matter, time_text, place, people, task_text, note, other_text, owner, due_text,
                                           COALESCE(due_at, ''), proposed, status, source, board_order
                                    FROM tasks ORDER BY board_order, id";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var due = ParseStoredDue(r.GetString(10));
                    var t = new TaskItem
                    {
                        Id = r.GetString(0),
                        Desc = r.GetString(1),
                        Time = r.GetString(2),
                        Place = r.GetString(3),
                        People = r.GetString(4),
                        Task = r.GetString(5),
                        Note = r.GetString(6),
                        Other = r.GetString(7),
                        Owner = r.GetString(8),
                        DueText = r.GetString(9),
                        Due = due,
                        Proposed = r.GetString(11),
                        Status = r.GetString(12).Trim('`', ' '),
                        Source = r.GetString(13),
                        BoardOrder = r.GetInt32(14),
                    };
                    if (due.HasValue) t.Delta = due.Value - now;
                    list.Add(t);
                }
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
            return list;
        }

        /// <summary>3 天内到期或已逾期、且状态可见（进行中/待确认/已完成）的任务，按截止时间排序。</summary>
        public List<TaskItem> VisibleTasks(DateTime now, int windowDays = 3)
        {
            return ReadBoardTasks(now)
                .Where(t => t.Status == "进行中" || t.Status == "待确认" || t.Status == "已完成")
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
        /// 更新单个任务的状态。语义：标记为库侧修改——row_hash/md_hash 都设为「旧 md_hash 不变 + 仅状态变化」的值，
        /// 即 md_hash 保持旧值、row_hash 设为新内容哈希，这样下次 SyncFromMarkdown 能识别「只有库变了」并回写 Markdown。
        /// </summary>
        public bool UpdateStatus(string taskId, string newStatus)
        {
            LastError = null;
            try
            {
                using var conn = Open();
                using var tx = conn.BeginTransaction();
                var existing = ReadRows(conn, tx);
                if (!existing.TryGetValue(taskId, out var t)) return false;
                t.Status = (newStatus ?? "").Trim('`', ' ');
                string h = RowHash(t.Id, t.Desc ?? "", t.Time ?? "", t.Place ?? "", t.People ?? "", t.Task ?? "", t.Note ?? "", t.Other ?? "",
                    t.Owner ?? "", t.DueText ?? "", t.Proposed ?? "", t.Status ?? "");
                Upsert(conn, tx, t, h);
                // 标记为「库侧单独改过」：下次同步时若 Markdown 未变，就以库为准回写 Markdown
                MarkDirty(conn, tx, t.Id, true);
                tx.Commit();
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        /// <summary>回写看板后重新记录 md/row 指纹，避免下次同步把它当成外部修改。</summary>
        public void MarkExported(string boardPath)
        {
            try
            {
                var current = new TaskBoard(boardPath).ReadBoardTasks();
                using var conn = Open();
                using var tx = conn.BeginTransaction();
                var existing = ReadRows(conn, tx);
                for (int i = 0; i < current.Count; i++)
                {
                    var m = RowFromMarkdown(current[i], existing.TryGetValue(current[i].Id, out var old) ? old.Source : "任务看板.md", i);
                    string h = RowHash(m.Id, m.Desc, m.Time, m.Place, m.People, m.Task, m.Note, m.Other, m.Owner, m.DueText, m.Proposed, m.Status);
                    using var cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = "UPDATE tasks SET source = $s, board_order = $o, md_hash = $h, row_hash = $h, dirty = 0 WHERE id = $id";
                    cmd.Parameters.AddWithValue("$s", m.Source ?? "");
                    cmd.Parameters.AddWithValue("$o", i);
                    cmd.Parameters.AddWithValue("$h", h);
                    cmd.Parameters.AddWithValue("$id", m.Id);
                    cmd.ExecuteNonQuery();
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
