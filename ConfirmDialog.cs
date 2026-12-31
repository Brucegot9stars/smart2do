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
        private const uint MB_ICONQUESTION = 0x20;
        private const uint MB_SYSTEMMODAL = 0x1000;
        private const uint MB_TOPMOST = 0x40000;
        private const int IDYES = 6;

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
