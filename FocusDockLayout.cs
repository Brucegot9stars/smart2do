using System;

namespace DesktopMemo
{
    /// <summary>番茄钟悬浮计时图标停靠的屏幕边缘。</summary>
    public enum FocusDockEdge
    {
        None = 0,
        Left,
        Right,
        Top,
        Bottom
    }

    /// <summary>
    /// 最小化后番茄钟悬浮计时图标的纯几何逻辑（便于自检，全部使用物理像素）：
    /// 默认位于工作区右下角；拖动可夹回工作区内；靠近屏幕边缘自动吸附；
    /// 吸附后可靠边隐藏（只留一条可见把手），悬停把手可恢复显示。
    /// 是否启用悬浮图标默认开启；是否靠边吸附 / 隐藏跟随主界面的「贴边隐藏」配置。
    /// </summary>
    public static class FocusDockLayout
    {
        /// <summary>默认位置距工作区右边缘 / 下边缘的留白（DIP）。</summary>
        public const int DefaultMargin = 16;
        /// <summary>距工作区边缘 ≤ 该值即吸附（DIP）。</summary>
        public const int SnapThreshold = 24;
        /// <summary>靠边隐藏后留在屏幕内的可见把手厚度（DIP）。</summary>
        public const int RevealStrip = 8;
        /// <summary>判定为拖动而非单击的位移阈值（DIP）。</summary>
        public const double DragThreshold = 4;

        /// <summary>最小化悬浮计时图标开关：配置缺省（null）时默认开启。</summary>
        public static bool IsDockEnabled(bool? saved) => saved ?? true;

        /// <summary>图标完整文本（如「T4 00:00:30」），与界面展示一致（图标 + 代号 + 计时 + 状态）。</summary>
        public static string ComposeText(string taskId, string elapsed)
        {
            var code = string.IsNullOrEmpty(taskId) ? "T?" : taskId.Trim();
            var text = string.IsNullOrEmpty(elapsed) ? "00:00:00" : elapsed.Trim();
            return code + " " + text;
        }

        /// <summary>
        /// 拖动释放后的落点：先把位置夹回工作区；仅当「贴边隐藏」开启时才做边缘吸附，
        /// 关闭时停在释放位置（仍被夹在工作区内，不吸附、不靠边隐藏）。
        /// </summary>
        public static void DropPosition(bool edgeHideEnabled, int x, int y, int w, int h,
            int workL, int workT, int workR, int workB, int threshold,
            out int dropX, out int dropY, out FocusDockEdge edge)
        {
            if (!edgeHideEnabled)
            {
                Clamp(x, y, workL, workT, workR, workB, w, h, out dropX, out dropY);
                edge = FocusDockEdge.None;
                return;
            }
            Snap(x, y, w, h, workL, workT, workR, workB, threshold, out dropX, out dropY, out edge);
        }

        /// <summary>把左上角位置夹进工作区 [workL, workR - w] × [workT, workB - h]，保证不超出可视边界。</summary>
        public static void Clamp(int wantX, int wantY, int workL, int workT, int workR, int workB,
            int w, int h, out int x, out int y)
        {
            if (w < 0) w = 0;
            if (h < 0) h = 0;
            int maxX = Math.Max(workL, workR - w);
            int maxY = Math.Max(workT, workB - h);
            x = Math.Min(Math.Max(wantX, workL), maxX);
            y = Math.Min(Math.Max(wantY, workT), maxY);
        }

        /// <summary>默认位置：工作区右下角（留 margin），并夹回工作区内。</summary>
        public static void DefaultPos(int workL, int workT, int workR, int workB,
            int w, int h, int margin, out int x, out int y)
        {
            Clamp(workR - w - margin, workB - h - margin, workL, workT, workR, workB, w, h, out x, out y);
        }

        /// <summary>
        /// 拖动释放时的吸附判定：先夹回工作区，再找最近的一条边；
        /// 距离 ≤ threshold 则贴合该边并返回对应边缘，否则保持当前位置、返回 None。
        /// </summary>
        public static void Snap(int x, int y, int w, int h, int workL, int workT, int workR, int workB,
            int threshold, out int snappedX, out int snappedY, out FocusDockEdge edge)
        {
            Clamp(x, y, workL, workT, workR, workB, w, h, out x, out y);
            snappedX = x;
            snappedY = y;
            edge = FocusDockEdge.None;

            int dl = x - workL;
            int dr = workR - (x + w);
            int dt = y - workT;
            int db = workB - (y + h);

            int best = dl;
            FocusDockEdge bestEdge = FocusDockEdge.Left;
            if (dr < best) { best = dr; bestEdge = FocusDockEdge.Right; }
            if (dt < best) { best = dt; bestEdge = FocusDockEdge.Top; }
            if (db < best) { best = db; bestEdge = FocusDockEdge.Bottom; }

            if (threshold < 0 || best > threshold) return;
            edge = bestEdge;
            switch (bestEdge)
            {
                case FocusDockEdge.Left: snappedX = workL; break;
                case FocusDockEdge.Right: snappedX = workR - w; break;
                case FocusDockEdge.Top: snappedY = workT; break;
                case FocusDockEdge.Bottom: snappedY = workB - h; break;
            }
        }

        /// <summary>
        /// 靠边隐藏位置：沿吸附边滑出工作区，只在屏幕内留下 reveal 厚的可见把手；
        /// 未吸附（None）时保持原位。
        /// </summary>
        public static void HiddenPos(int shownX, int shownY, int w, int h,
            int workL, int workT, int workR, int workB, FocusDockEdge edge, int reveal,
            out int hiddenX, out int hiddenY)
        {
            hiddenX = shownX;
            hiddenY = shownY;
            if (edge == FocusDockEdge.None) return;
            int revW = Math.Max(0, Math.Min(reveal, w));
            int revH = Math.Max(0, Math.Min(reveal, h));
            switch (edge)
            {
                case FocusDockEdge.Left: hiddenX = workL - (w - revW); break;
                case FocusDockEdge.Right: hiddenX = workR - revW; break;
                case FocusDockEdge.Top: hiddenY = workT - (h - revH); break;
                case FocusDockEdge.Bottom: hiddenY = workB - revH; break;
            }
        }

        /// <summary>
        /// 隐藏后仍留在屏幕内的可见把手矩形（用于悬停恢复）：沿吸附边、厚度为 reveal；
        /// 未吸附时即图标完整矩形。
        /// </summary>
        public static void RevealRect(int shownX, int shownY, int w, int h,
            int workL, int workT, int workR, int workB, FocusDockEdge edge, int reveal,
            out int l, out int t, out int r, out int b)
        {
            l = shownX;
            t = shownY;
            r = shownX + w;
            b = shownY + h;
            switch (edge)
            {
                case FocusDockEdge.Left:
                    l = workL; r = workL + Math.Max(0, Math.Min(reveal, w)); break;
                case FocusDockEdge.Right:
                    l = workR - Math.Max(0, Math.Min(reveal, w)); r = workR; break;
                case FocusDockEdge.Top:
                    t = workT; b = workT + Math.Max(0, Math.Min(reveal, h)); break;
                case FocusDockEdge.Bottom:
                    t = workB - Math.Max(0, Math.Min(reveal, h)); b = workB; break;
            }
        }

        /// <summary>点是否位于矩形内（左闭右开、上闭下开）。</summary>
        public static bool IsPointIn(int px, int py, int l, int t, int r, int b)
            => px >= l && px < r && py >= t && py < b;

        /// <summary>位移达到阈值即视为拖动，不再当作单击。</summary>
        public static bool ExceedsDragThreshold(double dx, double dy, double threshold = DragThreshold)
            => Math.Abs(dx) >= threshold || Math.Abs(dy) >= threshold;
    }
}
