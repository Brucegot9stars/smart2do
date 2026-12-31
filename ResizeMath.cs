using System;

namespace DesktopMemo
{
    /// <summary>
    /// 缩放计算的纯函数版本：给定起始矩形、拖拽增量与拖拽边，返回新矩形。
    /// 单独抽出便于无鼠标环境下的自检（--selftest）。
    /// </summary>
    public static class ResizeMath
    {
        public struct Rect
        {
            public double Left, Top, Width, Height;
            public Rect(double l, double t, double w, double h) { Left = l; Top = t; Width = w; Height = h; }
            public override string ToString() => $"({Left:0.#},{Top:0.#},{Width:0.#}x{Height:0.#})";
        }

        public static Rect Compute(
            Rect start, double dx, double dy,
            bool left, bool top, bool right, bool bottom,
            double minW, double minH,
            double workLeft, double workTop)
        {
            double newW = start.Width, newH = start.Height, newLeft = start.Left, newTop = start.Top;

            if (left)
            {
                newW = Math.Max(minW, start.Width - dx);
                newLeft = start.Left + (start.Width - newW);
            }
            else if (right)
            {
                newW = Math.Max(minW, start.Width + dx);
            }

            if (top)
            {
                newH = Math.Max(minH, start.Height - dy);
                newTop = start.Top + (start.Height - newH);
            }
            else if (bottom)
            {
                newH = Math.Max(minH, start.Height + dy);
            }

            // 防止往左上拖出屏幕外
            if (newLeft < workLeft) { newW -= (workLeft - newLeft); newLeft = workLeft; }
            if (newTop < workTop) { newH -= (workTop - newTop); newTop = workTop; }

            newW = Math.Max(minW, newW);
            newH = Math.Max(minH, newH);
            return new Rect(newLeft, newTop, newW, newH);
        }
    }
}
