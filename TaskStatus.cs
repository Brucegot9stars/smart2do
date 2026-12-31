using System;

namespace DesktopMemo
{
    /// <summary>
    /// 任务状态统一定义。
    /// 推荐集合（6 态）：进行中 / 挂起 / 未开始 / 待确认 / 已完成 / 取消。
    /// 说明：
    ///   - 「未开始」是默认状态，新建任务与重置到未开始都落在这里；
    ///   - 「挂起」同时表示番茄钟暂停（暂停即挂起并记录中断时间），不单独设「暂停」态；
    ///   - 「待确认」保留自旧看板数据（等待他人确认），避免历史任务丢语义；
    ///   - 「取消」承接旧的「已废弃」（读到时自动归一为取消）；
    ///   - 「逾期」由截止时间派生，不作为独立状态，避免与时间轴筛选重复维护。
    /// </summary>
    public static class TaskStatus
    {
        public const string NotStarted = "未开始";
        public const string InProgress = "进行中";
        public const string Suspended = "挂起";
        public const string PendingConfirm = "待确认";
        public const string Completed = "已完成";
        public const string Cancelled = "取消";

        /// <summary>旧版看板里的「已废弃」，归一为「取消」。</summary>
        public const string LegacyDeprecated = "已废弃";

        /// <summary>大纲与右键菜单的分组顺序（进行中优先，其次挂起、未开始、待确认、已完成、取消）。</summary>
        public static readonly string[] Order =
        {
            InProgress, Suspended, NotStarted, PendingConfirm, Completed, Cancelled,
        };

        /// <summary>时间轴可见状态：除「取消」外的全部状态（取消/旧已废弃不在时间轴展示）。</summary>
        public static bool IsVisible(string status)
        {
            var s = Normalize(status);
            return s == NotStarted || s == InProgress || s == Suspended || s == PendingConfirm || s == Completed;
        }

        /// <summary>状态归一：去 Markdown 反引号/空白；空值视为「未开始」；旧「已废弃」映射为「取消」。</summary>
        public static string Normalize(string status)
        {
            var s = (status ?? "").Trim('`', ' ', '\t');
            if (s.Length == 0) return NotStarted;
            if (s == LegacyDeprecated) return Cancelled;
            return s;
        }

        public static bool IsCompleted(string status) => Normalize(status) == Completed;
        public static bool IsCancelled(string status) => Normalize(status) == Cancelled;
        public static bool IsSuspended(string status) => Normalize(status) == Suspended;
        public static bool IsInProgress(string status) => Normalize(status) == InProgress;
        public static bool IsNotStarted(string status) => Normalize(status) == NotStarted;
    }
}
