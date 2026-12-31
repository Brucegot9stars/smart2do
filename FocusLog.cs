using System;
using System.Collections.Generic;
using System.Globalization;

namespace DesktopMemo
{
    /// <summary>
    /// 番茄折算：有效工作时间（不含挂起中断）每 25 分钟（1500 秒）计 1 个番茄，保留两位小数（四舍五入）。
    /// 严厉模式（默认关闭）：计时段未满 25 分钟被中断（暂停 / 切换任务 / 重置 / 取消）时不记录番茄数；
    /// 未满 25 分钟但任务被完成（停止 / 标记已完成）时仍按实际有效工时记录。
    /// </summary>
    public static class PomodoroMath
    {
        public const double SecondsPerPomodoro = 1500.0;

        /// <summary>计时段结束原因：任务已完成（停止 / 外部标记已完成），严厉模式下未满 25min 也记录番茄数。</summary>
        public const string EndReasonCompleted = "stopped";

        /// <summary>结束原因是否表示“任务已完成”。</summary>
        public static bool IsCompletedEnd(string endReason)
        {
            return string.Equals((endReason ?? "").Trim(), EndReasonCompleted, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>按有效秒数折算番茄数，保留两位小数（0 或负数返回 0）。</summary>
        public static double Count(double effectiveSeconds)
        {
            if (double.IsNaN(effectiveSeconds) || effectiveSeconds <= 0) return 0;
            return Math.Round(effectiveSeconds / SecondsPerPomodoro, 2, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// 按计时段结算番茄数：
        ///   - 严厉模式关闭：一律按有效工时折算；
        ///   - 严厉模式开启：任务已完成（endReason=stopped）按有效工时折算（未满 25min 也记录）；
        ///     被中断（暂停 / 切换 / 重置等）时未满 25min 记 0，满 25min 按有效工时折算。
        /// </summary>
        public static double CountForSegment(double effectiveSeconds, string endReason, bool strictMode)
        {
            double raw = Count(effectiveSeconds);
            if (raw <= 0) return 0;
            if (!strictMode) return raw;
            if (IsCompletedEnd(endReason)) return raw;
            return effectiveSeconds + 1e-6 < SecondsPerPomodoro ? 0 : raw;
        }

        /// <summary>番茄数文本（固定两位小数，如 0.40 / 2.50）。</summary>
        public static string Format(double count)
        {
            if (double.IsNaN(count) || count <= 0) count = 0;
            return count.ToString("0.00", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>一条任务耗时记录（focus_sessions 一行）：一次连续计时段。</summary>
    public class FocusRecord
    {
        public long Id { get; set; }
        public string TaskId { get; set; } = "";
        public string TaskTitle { get; set; } = "";
        public int SegmentNo { get; set; }
        /// <summary>本段开始原因：start（开始番茄）/ resume（恢复）/ reset_keep（重置后保持状态）</summary>
        public string StartReason { get; set; } = "start";
        public DateTime StartedAt { get; set; }
        public DateTime? EndedAt { get; set; }
        /// <summary>本段专注秒数（不含挂起时间）</summary>
        public double DurationSeconds { get; set; }
        /// <summary>本段折算番茄数（有效时长 / 25min，保留两位小数）</summary>
        public double PomodoroCount { get; set; }
        /// <summary>挂起（中断）开始时间</summary>
        public DateTime? SuspendStartedAt { get; set; }
        /// <summary>挂起后恢复时间</summary>
        public DateTime? ResumedAt { get; set; }
        /// <summary>挂起中断累计秒数</summary>
        public double SuspendSeconds { get; set; }
        /// <summary>结束原因：running / paused / switched / stopped / reset</summary>
        public string EndReason { get; set; } = "running";
        /// <summary>归属日期 yyyy-MM-dd（按开始时间，用于年度/日统计）</summary>
        public string Day { get; set; } = "";
    }

    /// <summary>按任务汇总的专注耗时（年度 / 全周期统计用）。</summary>
    public class FocusTaskSummary
    {
        public string TaskId { get; set; } = "";
        public string TaskTitle { get; set; } = "";
        public int Segments { get; set; }
        public double TotalSeconds { get; set; }
        /// <summary>该任务耗费番茄数（有效总工时 / 25min，保留两位小数）</summary>
        public double PomodoroCount { get; set; }
        public string LastActivityAt { get; set; } = "";
    }

    /// <summary>按日汇总的专注耗时。</summary>
    public class FocusDaySummary
    {
        public string Day { get; set; } = "";
        public double TotalSeconds { get; set; }
        public int Segments { get; set; }
    }

    /// <summary>番茄钟阶段：空闲 / 进行中 / 已挂起（暂停）。</summary>
    public enum FocusPhase { Idle, Running, Suspended }

    /// <summary>
    /// 当前番茄钟专注会话（随 widget_state.json 持久化；全局同一时间只允许一个任务计时）。
    /// </summary>
    public class FocusSessionState
    {
        public string TaskId { get; set; } = "";
        public string TaskTitle { get; set; } = "";
        public int SegmentNo { get; set; }
        /// <summary>当前（或最近一段）耗时记录 ID。</summary>
        public long SegmentId { get; set; }
        /// <summary>已完成计时段累计秒数（不含正在进行的段）。</summary>
        public double AccumulatedSeconds { get; set; }
        /// <summary>当前计时段开始时间；挂起时为 null。</summary>
        public DateTime? SegmentStartedAt { get; set; }
        /// <summary>是否处于挂起（暂停）状态。</summary>
        public bool Paused { get; set; }
        /// <summary>挂起（中断）开始时间。</summary>
        public DateTime? SuspendedAt { get; set; }
        public DateTime? SessionStartedAt { get; set; }

        public FocusSessionState Clone()
        {
            return new FocusSessionState
            {
                TaskId = TaskId,
                TaskTitle = TaskTitle,
                SegmentNo = SegmentNo,
                SegmentId = SegmentId,
                AccumulatedSeconds = AccumulatedSeconds,
                SegmentStartedAt = SegmentStartedAt,
                Paused = Paused,
                SuspendedAt = SuspendedAt,
                SessionStartedAt = SessionStartedAt,
            };
        }
    }

    /// <summary>
    /// 番茄钟状态机（纯逻辑，不依赖界面）：
    ///   Start With Tomato → 进行中并开启计时段；新任务启动前自动挂起上一个进行中任务并保存计时段；
    ///   暂停 → 挂起并记录中断时间；继续 → 恢复进行中开新段；重置 → 保持状态或回到未开始并清空本次计时；
    ///   停止 → 标记已完成并结算数据。
    /// 所有操作都会写入 SQLite 的独立耗时记录表 focus_sessions。
    /// </summary>
    public class FocusController
    {
        /// <summary>SQLite 存储（可为 null，自检状态机逻辑时可不落库）。</summary>
        public SqliteStore Db { get; set; }

        /// <summary>由宿主提供的改状态回调（写 Markdown + 同步 SQLite + 刷新界面）。</summary>
        public Action<string, string> ApplyStatus { get; set; }

        /// <summary>
        /// 严厉模式番茄计数（来自配置，默认关闭）：开启后未满 25min 被中断的计时段不记录番茄数，
        /// 未满 25min 但任务已完成时仍记录。每次结算计时段时读取并随记录落库。
        /// </summary>
        public bool StrictPomodoro { get; set; }

        /// <summary>状态/时间变化时触发（宿主保存 state 并刷新顶部栏）。</summary>
        public event Action Changed;

        public FocusSessionState State { get; private set; }

        public FocusPhase Phase => State == null ? FocusPhase.Idle : (State.Paused ? FocusPhase.Suspended : FocusPhase.Running);
        public string CurrentTaskId => State?.TaskId;
        public bool IsActive => State != null;

        /// <summary>正在回调宿主改状态期间为 true（宿主据此避免把内部状态变更再当成外部修改）。</summary>
        internal bool ApplyingStatus { get; private set; }

        /// <summary>恢复上次持久化的会话（应用重启后继续）。</summary>
        public void Restore(FocusSessionState saved, DateTime now)
        {
            if (saved == null || string.IsNullOrEmpty(saved.TaskId))
            {
                State = null;
                return;
            }
            State = saved.Clone();
            if (!State.Paused && !State.SegmentStartedAt.HasValue)
            {
                // 异常状态兜底：没有开始时间时按挂起处理，避免计时失控
                State.Paused = true;
                State.SuspendedAt = State.SuspendedAt ?? now;
            }
            Changed?.Invoke();
        }

        /// <summary>本次专注累计秒数（进行中实时累加当前段）。</summary>
        public double ElapsedSeconds(DateTime now)
        {
            if (State == null) return 0;
            double v = Math.Max(0, State.AccumulatedSeconds);
            if (!State.Paused && State.SegmentStartedAt.HasValue)
                v += Math.Max(0, (now - State.SegmentStartedAt.Value).TotalSeconds);
            return v;
        }

        /// <summary>格式化计时显示 HH:mm:ss。</summary>
        public static string FormatElapsed(double seconds)
        {
            if (seconds < 0 || double.IsNaN(seconds)) seconds = 0;
            int total = (int)Math.Floor(seconds);
            int h = total / 3600;
            int m = (total % 3600) / 60;
            int s = total % 60;
            return $"{h:00}:{m:00}:{s:00}";
        }

        /// <summary>
        /// Start With Tomato：开始（或继续）指定任务的番茄专注。
        /// 同一任务：挂起时恢复、进行中时无操作；新任务：先把上一个进行中任务自动挂起并保存当前计时段。
        /// </summary>
        public void Start(string taskId, string taskTitle, DateTime now)
        {
            if (string.IsNullOrEmpty(taskId)) return;

            if (State != null && State.TaskId == taskId)
            {
                if (State.Paused) Resume(now);
                return;
            }

            if (State != null)
            {
                // 全局唯一计时：把上一个任务挂起并保存当前计时段
                string prevId = State.TaskId;
                if (!State.Paused && State.SegmentStartedAt.HasValue)
                {
                    double live = Math.Max(0, (now - State.SegmentStartedAt.Value).TotalSeconds);
                    State.AccumulatedSeconds += live;
                    Db?.CompleteFocusSegment(State.SegmentId, now, live, "switched", now, StrictPomodoro);
                    NotifyStatus(prevId, TaskStatus.Suspended);
                }
                else if (State.Paused && State.SuspendedAt.HasValue && State.SegmentId > 0)
                {
                    // 上一个任务本已挂起：补齐挂起时长并标记为切换结束，状态保持挂起
                    double gap = Math.Max(0, (now - State.SuspendedAt.Value).TotalSeconds);
                    Db?.CloseSuspendedSegment(State.SegmentId, State.SuspendedAt ?? now, gap, "switched", StrictPomodoro);
                }
                State = null;
            }

            var st = new FocusSessionState
            {
                TaskId = taskId,
                TaskTitle = taskTitle ?? "",
                SegmentNo = 1,
                AccumulatedSeconds = 0,
                SegmentStartedAt = now,
                Paused = false,
                SuspendedAt = null,
                SessionStartedAt = now,
            };
            State = st;
            if (Db != null) st.SegmentId = Db.InsertFocusSegment(taskId, st.TaskTitle, 1, "start", now);
            Changed?.Invoke();
            NotifyStatus(taskId, TaskStatus.InProgress);
        }

        /// <summary>继续（从挂起恢复）：记录上一段挂起中断时长，开启新的计时段。</summary>
        public void Resume(DateTime now)
        {
            if (State == null || !State.Paused) return;
            double gap = State.SuspendedAt.HasValue ? Math.Max(0, (now - State.SuspendedAt.Value).TotalSeconds) : 0;
            if (Db != null && State.SegmentId > 0)
                Db.ResumeFocusSegment(State.SegmentId, State.SuspendedAt ?? now, now, gap);

            State.Paused = false;
            State.SuspendedAt = null;
            State.SegmentStartedAt = now;
            State.SegmentNo++;
            if (Db != null)
                State.SegmentId = Db.InsertFocusSegment(State.TaskId, State.TaskTitle, State.SegmentNo, "resume", now);
            Changed?.Invoke();
            NotifyStatus(State.TaskId, TaskStatus.InProgress);
        }

        /// <summary>暂停：任务转为挂起，结束当前计时段并记录中断时间。</summary>
        public void Pause(DateTime now)
        {
            if (State == null || State.Paused) return;
            double live = State.SegmentStartedAt.HasValue ? Math.Max(0, (now - State.SegmentStartedAt.Value).TotalSeconds) : 0;
            State.AccumulatedSeconds += live;
            if (Db != null && State.SegmentId > 0)
                Db.CompleteFocusSegment(State.SegmentId, now, live, "paused", now, StrictPomodoro);

            State.Paused = true;
            State.SuspendedAt = now;
            State.SegmentStartedAt = null;
            Changed?.Invoke();
            NotifyStatus(State.TaskId, TaskStatus.Suspended);
        }

        /// <summary>
        /// 重置：清空本次计时（累计归零），写入记录；
        /// keepStatus=true 保持当前状态（进行中从零继续 / 挂起保持挂起）；false 则回到未开始并结束会话。
        /// </summary>
        public void Reset(bool keepStatus, DateTime now)
        {
            if (State == null) return;
            string taskId = State.TaskId;
            if (!State.Paused)
            {
                double live = State.SegmentStartedAt.HasValue ? Math.Max(0, (now - State.SegmentStartedAt.Value).TotalSeconds) : 0;
                if (Db != null && State.SegmentId > 0)
                    Db.CompleteFocusSegment(State.SegmentId, now, live, "reset", null, StrictPomodoro);
                if (keepStatus)
                {
                    State.AccumulatedSeconds = 0;
                    State.SegmentStartedAt = now;
                    State.SegmentNo++;
                    if (Db != null)
                        State.SegmentId = Db.InsertFocusSegment(taskId, State.TaskTitle, State.SegmentNo, "reset_keep", now);
                    Changed?.Invoke();
                }
                else
                {
                    State = null;
                    Changed?.Invoke();
                    NotifyStatus(taskId, TaskStatus.NotStarted);
                }
            }
            else
            {
                double gap = State.SuspendedAt.HasValue ? Math.Max(0, (now - State.SuspendedAt.Value).TotalSeconds) : 0;
                if (Db != null && State.SegmentId > 0)
                    Db.CloseSuspendedSegment(State.SegmentId, State.SuspendedAt ?? now, gap, "reset", StrictPomodoro);
                if (keepStatus)
                {
                    State.AccumulatedSeconds = 0;
                    State.SuspendedAt = now;
                    Changed?.Invoke();
                }
                else
                {
                    State = null;
                    Changed?.Invoke();
                    NotifyStatus(taskId, TaskStatus.NotStarted);
                }
            }
        }

        /// <summary>停止：结算当前计时，把任务标记为已完成并结束会话。</summary>
        public void Stop(DateTime now)
        {
            if (State == null) return;
            string taskId = State.TaskId;
            if (!State.Paused)
            {
                double live = State.SegmentStartedAt.HasValue ? Math.Max(0, (now - State.SegmentStartedAt.Value).TotalSeconds) : 0;
                State.AccumulatedSeconds += live;
                if (Db != null && State.SegmentId > 0)
                    Db.CompleteFocusSegment(State.SegmentId, now, live, "stopped", null, StrictPomodoro);
            }
            else
            {
                double gap = State.SuspendedAt.HasValue ? Math.Max(0, (now - State.SuspendedAt.Value).TotalSeconds) : 0;
                if (Db != null && State.SegmentId > 0)
                    Db.CloseSuspendedSegment(State.SegmentId, State.SuspendedAt ?? now, gap, "stopped", StrictPomodoro);
            }
            State = null;
            Changed?.Invoke();
            NotifyStatus(taskId, TaskStatus.Completed);
        }

        /// <summary>
        /// 任务状态被外部修改（如右键菜单修改状态）时同步专注会话：
        /// 已完成→结束并结算；未开始/取消→结束会话；挂起→暂停；进行中→如已挂起则恢复。
        /// 不回调宿主改状态，避免递归。
        /// </summary>
        public void OnStatusChangedExternally(string taskId, string newStatus, DateTime now)
        {
            if (State == null || State.TaskId != taskId) return;
            var s = TaskStatus.Normalize(newStatus);
            if (s == TaskStatus.Completed)
            {
                if (!State.Paused && State.SegmentStartedAt.HasValue)
                {
                    double live = Math.Max(0, (now - State.SegmentStartedAt.Value).TotalSeconds);
                    State.AccumulatedSeconds += live;
                    Db?.CompleteFocusSegment(State.SegmentId, now, live, "stopped", null, StrictPomodoro);
                }
                else
                {
                    double gap = State.SuspendedAt.HasValue ? Math.Max(0, (now - State.SuspendedAt.Value).TotalSeconds) : 0;
                    if (State.SegmentId > 0) Db?.CloseSuspendedSegment(State.SegmentId, State.SuspendedAt ?? now, gap, "stopped", StrictPomodoro);
                }
                State = null;
                Changed?.Invoke();
            }
            else if (s == TaskStatus.Cancelled || s == TaskStatus.NotStarted)
            {
                if (!State.Paused && State.SegmentStartedAt.HasValue)
                {
                    double live = Math.Max(0, (now - State.SegmentStartedAt.Value).TotalSeconds);
                    Db?.CompleteFocusSegment(State.SegmentId, now, live, "reset", null, StrictPomodoro);
                }
                else
                {
                    double gap = State.SuspendedAt.HasValue ? Math.Max(0, (now - State.SuspendedAt.Value).TotalSeconds) : 0;
                    if (State.SegmentId > 0) Db?.CloseSuspendedSegment(State.SegmentId, State.SuspendedAt ?? now, gap, "reset", StrictPomodoro);
                }
                State = null;
                Changed?.Invoke();
            }
            else if (s == TaskStatus.Suspended)
            {
                if (!State.Paused) PauseInternal(now);
            }
            else if (s == TaskStatus.InProgress)
            {
                if (State.Paused) ResumeInternal(now);
            }
        }

        private void PauseInternal(DateTime now)
        {
            double live = State.SegmentStartedAt.HasValue ? Math.Max(0, (now - State.SegmentStartedAt.Value).TotalSeconds) : 0;
            State.AccumulatedSeconds += live;
            if (Db != null && State.SegmentId > 0)
                Db.CompleteFocusSegment(State.SegmentId, now, live, "paused", now, StrictPomodoro);
            State.Paused = true;
            State.SuspendedAt = now;
            State.SegmentStartedAt = null;
            Changed?.Invoke();
        }

        private void ResumeInternal(DateTime now)
        {
            double gap = State.SuspendedAt.HasValue ? Math.Max(0, (now - State.SuspendedAt.Value).TotalSeconds) : 0;
            if (Db != null && State.SegmentId > 0)
                Db.ResumeFocusSegment(State.SegmentId, State.SuspendedAt ?? now, now, gap);
            State.Paused = false;
            State.SuspendedAt = null;
            State.SegmentStartedAt = now;
            State.SegmentNo++;
            if (Db != null)
                State.SegmentId = Db.InsertFocusSegment(State.TaskId, State.TaskTitle, State.SegmentNo, "resume", now);
            Changed?.Invoke();
        }

        private void NotifyStatus(string taskId, string status)
        {
            var cb = ApplyStatus;
            if (cb == null) return;
            ApplyingStatus = true;
            try { cb(taskId, status); }
            finally { ApplyingStatus = false; }
        }
    }
}
