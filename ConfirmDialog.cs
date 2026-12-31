using System;
using System.Runtime.InteropServices;
using System.Text;

namespace DesktopMemo
{
    /// <summary>
    /// 用 Windows 原生 MessageBox 做确认，避免自绘弹窗的样式/焦点问题。
    /// 通过顶级窗口句柄保证弹窗归属本组件。
    /// </summary>
    internal static class ConfirmDialog
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);

        private const uint MB_YESNO = 0x4;
        private const uint MB_YESNOCANCEL = 0x3;
        private const uint MB_ICONQUESTION = 0x20;
        private const uint MB_SYSTEMMODAL = 0x1000;
        private const uint MB_TOPMOST = 0x40000;
        private const int IDYES = 6;
        private const int IDNO = 7;
        private const int IDCANCEL = 2;

        /// <summary>重置番茄钟时的三选一结果。</summary>
        public enum ResetChoice { Cancel = 0, KeepStatus = 1, BackToNotStarted = 2 }

        /// <summary>三选确认框：是 = 保持当前状态，否 = 回到未开始，取消 = 不重置。</summary>
        public static ResetChoice AskResetChoice(IntPtr owner, string text, string caption)
        {
            try
            {
                int r = MessageBox(owner == IntPtr.Zero ? IntPtr.Zero : owner, text, caption,
                    MB_YESNOCANCEL | MB_ICONQUESTION | MB_SYSTEMMODAL | MB_TOPMOST);
                if (r == IDYES) return ResetChoice.KeepStatus;
                if (r == IDNO) return ResetChoice.BackToNotStarted;
                return ResetChoice.Cancel;
            }
            catch
            {
                return ResetChoice.Cancel;
            }
        }

        public static bool Ask(IntPtr owner, string text, string caption)
        {
            try
            {
                var h = owner == IntPtr.Zero ? IntPtr.Zero : owner;
                int r = MessageBox(h, text, caption, MB_YESNO | MB_ICONQUESTION | MB_SYSTEMMODAL | MB_TOPMOST);
                return r == IDYES;
            }
            catch
            {
                return false;
            }
        }
    }
}
