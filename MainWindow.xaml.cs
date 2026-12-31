using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace DesktopMemo
{
    public partial class MainWindow : Window
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        private const uint MONITOR_DEFAULTTONEAREST = 2;

        private const int WM_NCLBUTTONDOWN = 0x00A1;
        private const int WM_NCLBUTTONDBLCLK = 0x00A3;
        private const int WM_ENTERSIZEMOVE = 0x0231;
        private const int WM_EXITSIZEMOVE = 0x0232;
        private const int HTCAPTION = 2;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_NOOWNERZORDER = 0x0200;
        private const int SM_XVIRTUALSCREEN = 76;
        private const int SM_YVIRTUALSCREEN = 77;
        private const int SM_CXVIRTUALSCREEN = 78;
        private const int SM_CYVIRTUALSCREEN = 79;

        private IntPtr _hwnd;
        private bool _nativeMoving;   // 系统原生移动/缩放循环进行中

        // ------------------------------------------------------------ 贴边自动隐藏
        private enum EdgeSide { None, Left, Right, Top }
        private const int EdgeHot = 12;        // 屏幕边缘热区厚度（物理像素）：鼠标进入即弹出
        private const int EdgeReveal = 8;      // 收起后卡片在屏幕内露出的宽度，作为可见把手
        private const int EdgeSnap = 12;       // 拖到距屏幕边缘 ≤ 该值即视为贴边
        private const double EdgeHideDelayMs = 700;   // 鼠标离开后多久自动收起

        private bool _showDone = true;         // 是否显示已完成任务（默认显示，置灰）
        private bool _edgeHideEnabled;         // 贴边隐藏开关（默认关）
        private bool _edgeHidden;              // 当前已收起到边缘
        private bool _edgeArmed;               // 收起后鼠标已离开热区，等待再次靠近才弹出（防止立刻弹回）
        private bool _edgeDocked;              // 窗口当前停靠在屏幕边缘（可自动收起）
        private bool _topmostBoost;            // 弹出时临时置顶（未钉住状态下保证不被遮挡）
        private EdgeSide _edgeSide = EdgeSide.None;
        private RECT _shownRect;               // 显示态正常位置（物理像素），收起后靠它弹回
        private DateTime _cursorLeftAt = DateTime.MinValue;
        private DispatcherTimer _edgeTimer;

        /// <summary>鼠标的屏幕坐标（物理像素）。缩放热区用这个算位移，统一走物理像素口径。</summary>
        private static (double X, double Y) GetCursorScreenPos()
        {
            GetCursorPos(out var p);
            return (p.X, p.Y);
        }

        /// <summary>多屏虚拟桌面边界（物理像素），所有显示器合并的外接矩形。</summary>
        private static (int L, int T, int W, int H) GetVirtualScreenPx()
        {
            return (GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_YVIRTUALSCREEN),
                    GetSystemMetrics(SM_CXVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));
        }

        /// <summary>窗口当前物理像素矩形；句柄未就绪时返回 false。</summary>
        private bool TryGetWindowPx(out RECT r)
        {
            r = default;
            return _hwnd != IntPtr.Zero && GetWindowRect(_hwnd, out r);
        }

        private double DpiScale()
        {
            double s = _hwnd == IntPtr.Zero ? 0 : GetDpiForWindow(_hwnd) / 96.0;
            return s > 0.1 ? s : 1.0;
        }

        private readonly TaskBoard _store = new TaskBoard();
        private readonly SqliteStore _db = new SqliteStore();
        private readonly DispatcherTimer _timer;
        private DateTime _lastBoardWriteUtc = DateTime.MinValue;   // 自己刚写完看板的时间（抑制自身写入触发的重读）
        private string _lastSyncSig = "";                          // 上次同步时看板文件的签名（大小+修改时间）
        private bool _dbSyncChecked;                               // 首次加载是否已做过「Shell→SQLite」注册

        // 钉住：置顶常驻（始终最前）；取消钉住后是普通窗口（可被其它窗口盖住）。拖动两种状态下都可进行。
        private bool _pinned;

        // 缩放（统一用物理像素计算，避免跨屏/DPI 换算歧义）
        private bool _resizing;
        private bool _resizeLeft, _resizeTop, _resizeRight, _resizeBottom;
        private double _resizeStartW, _resizeStartH, _resizeStartLeft, _resizeStartTop;
        private double _resizeStartCursorX, _resizeStartCursorY;
        private FrameworkElement _activeGrip;

        // 撤销：当前可撤销的一次操作
        private sealed class UndoRecord
        {
            public string TaskId;
            public string OldStatus;
            public string Title;
            public DateTime At;
        }
        private UndoRecord _undo;
        private DispatcherTimer _undoTimer;

        // 即将到期呼吸闪烁：自行驱动 Opacity（比 XAML 触发器可控；悬停时停闪只留高亮）
        private DispatcherTimer _breathTimer;

        private static readonly Brush PinActiveBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xD6, 0x66));

        public MainWindow()
        {
            InitializeComponent();
            try
            {
                var uri = new Uri("pack://application:,,,/DeskMemoWidget;component/app.ico", UriKind.Absolute);
                Icon = System.Windows.Media.Imaging.BitmapFrame.Create(uri);
            }
            catch { /* 图标加载失败不影响主功能 */ }
            // 缩放热区意外丢失鼠标捕获时结束缩放，避免 _resizing/捕获状态残留影响后续拖动
            foreach (var g in new FrameworkElement[] { GripTL, GripTR, GripBL, GripBR, GripTop, GripBottom, GripLeft, GripRight })
            {
                g.LostMouseCapture += Grip_LostMouseCapture;
            }

            // 每 7 秒检查一次看板是否变化并同步进 SQLite；文件有变才刷新界面
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
            _timer.Tick += (_, __) => PeriodicCheck();
            _timer.Start();

            _undoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _undoTimer.Tick += (_, __) => TickUndoTimer();

            _breathTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            _breathTimer.Tick += (_, __) => TickBreath();
            _breathTimer.Start();

            _edgeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            _edgeTimer.Tick += (_, __) => TickEdge();

            // 从任务栏/Alt+Tab 重新激活一个已收起的窗口时，直接弹回，避免"激活了却看不见"
            Activated += (_, __) => { if (_edgeHidden) ShowFromEdge(); };
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _hwnd = new WindowInteropHelper(this).Handle;
            var src = HwndSource.FromHwnd(_hwnd);
            src?.AddHook(WndProc);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // 全部包一层保护：窗口消息里抛异常会直接让进程闪退
            try
            {
                if (msg == WM_NCLBUTTONDBLCLK)
                {
                    // 双击标题栏不最大化（无边框便签固定尺寸）
                    handled = true;
                    return IntPtr.Zero;
                }
                if (msg == WM_ENTERSIZEMOVE)
                {
                    _nativeMoving = true;
                    Diag.Log("native-enter-move");
                    // 用户开始移动窗口：先解除停靠状态，松手后再按落点重新判定是否贴边
                    if (!_edgeHidden)
                    {
                        _edgeDocked = false;
                        _cursorLeftAt = DateTime.MinValue;
                    }
                }
                else if (msg == WM_EXITSIZEMOVE)
                {
                    _nativeMoving = false;
                    Diag.Log("native-exit-move");
                    DockIfAtEdge();
                    SaveState();   // 原生拖动结束即落盘，位置不会丢
                }
            }
            catch { /* 不让窗口过程异常拖垮进程 */ }
            return IntPtr.Zero;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            var st = _store.LoadState();

            // 默认置顶：状态文件缺省或首次启动时钉住；之后以用户切换结果为准
            _pinned = st.Pinned ?? true;
            ApplyPinState(save: false);

            // 位置/尺寸统一按物理像素恢复并夹回虚拟桌面，避免跨屏/缩放时坐标口径不一致
            RestoreWindowRect(st);

            // 显示已完成开关：默认开启（已完成项置灰保留）；关闭后隐藏
            _showDone = st.ShowDone ?? true;
            ChkShowDone.IsChecked = _showDone;

            // 贴边隐藏开关：默认关闭；打开后若窗口已在边缘则进入停靠
            _edgeHideEnabled = st.EdgeHide ?? false;
            ChkEdgeHide.IsChecked = _edgeHideEnabled;
            if (_edgeHideEnabled)
            {
                _edgeTimer.Start();
                DockIfAtEdge();
            }

            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            BeginAnimation(OpacityProperty, fade);

            Refresh();
        }

        /// <summary>按状态文件恢复窗口位置与尺寸：优先用物理像素字段 PX/PY/PW/PH，旧文件回退到 X/Y/W/H。</summary>
        private void RestoreWindowRect(WidgetState st)
        {
            if (_hwnd == IntPtr.Zero) return;

            double scale = DpiScale();
            var (vl, vt, vw, vh) = GetVirtualScreenPx();
            int minW = (int)Math.Ceiling(MinWidth * scale);
            int minH = (int)Math.Ceiling(MinHeight * scale);

            int w, h, left, top;
            if (st.PW is int pw && st.PH is int ph && pw > 0 && ph > 0)
            {
                w = Math.Max(minW, Math.Min(pw, Math.Max(minW, vw)));
                h = Math.Max(minH, Math.Min(ph, Math.Max(minH, vh)));
                left = st.PX ?? (vl + vw - w - (int)Math.Round(16 * scale));
                top = st.PY ?? (vt + (int)Math.Round(40 * scale));
            }
            else
            {
                w = Math.Max(minW, (int)Math.Round((st.W ?? 336) * scale));
                h = Math.Max(minH, (int)Math.Round((st.H ?? 404) * scale));
                w = Math.Min(w, Math.Max(minW, vw));
                h = Math.Min(h, Math.Max(minH, vh));
                var work = SystemParameters.WorkArea;   // 仅首次启动兜底：主屏右上角
                left = st.X.HasValue
                    ? (int)Math.Round(st.X.Value * scale)
                    : (int)Math.Round(work.Right * scale) - w - (int)Math.Round(16 * scale);
                top = st.Y.HasValue
                    ? (int)Math.Round(st.Y.Value * scale)
                    : (int)Math.Round(work.Top * scale) + (int)Math.Round(40 * scale);
            }

            // 夹回虚拟桌面内，避免窗口落在屏幕外抓不回来
            left = Math.Min(Math.Max(left, vl), Math.Max(vl, vl + vw - w));
            top = Math.Min(Math.Max(top, vt), Math.Max(vt, vt + vh - h));

            SetWindowPos(_hwnd, IntPtr.Zero, left, top, w, h, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            SaveState();
        }

        private void SaveState()
        {
            if (!IsLoaded) return;
            RECT r = default;
            bool hasPx = TryGetWindowPx(out r);
            if (_edgeHidden && _shownRect.Right > _shownRect.Left)
            {
                // 收起状态下保存"弹回后的正常位置"，不能把屏幕外的隐藏坐标当作用户位置存下来
                r = _shownRect;
                hasPx = true;
            }
            double scale = DpiScale();
            _store.UpdateState(s =>
            {
                if (hasPx)
                {
                    s.PX = r.Left; s.PY = r.Top;
                    s.PW = r.Right - r.Left; s.PH = r.Bottom - r.Top;
                }
                if (_edgeHidden && hasPx)
                {
                    s.X = r.Left / scale; s.Y = r.Top / scale;
                    s.W = (r.Right - r.Left) / scale; s.H = (r.Bottom - r.Top) / scale;
                }
                else
                {
                    s.X = Left; s.Y = Top; s.W = Width; s.H = Height;
                }
                s.Pinned = _pinned;
                s.EdgeHide = _edgeHideEnabled;
                s.ShowDone = _showDone;
            });
        }

        // ------------------------------------------------------------ 物理像素定位辅助

        private void SetWindowPxRect(int left, int top, int width, int height)
        {
            if (_hwnd == IntPtr.Zero) return;
            SetWindowPos(_hwnd, IntPtr.Zero, left, top, width, height,
                SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }

        private void SetWindowPxRect(RECT r)
        {
            SetWindowPxRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        }

        /// <summary>窗口所在显示器的物理像素范围（不含任务栏信息，贴边判定用全屏矩形）。</summary>
        private bool TryGetMonitorRect(out RECT mon)
        {
            mon = default;
            if (_hwnd == IntPtr.Zero) return false;
            var hMon = MonitorFromWindow(_hwnd, MONITOR_DEFAULTTONEAREST);
            if (hMon == IntPtr.Zero) return false;
            var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(MONITORINFO)) };
            if (!GetMonitorInfo(hMon, ref mi)) return false;
            mon = mi.rcMonitor;
            return true;
        }

        // ------------------------------------------------------------ 钉住

        private void ApplyPinState(bool save)
        {
            _topmostBoost = false;
            Topmost = _pinned;
            BtnPin.Foreground = _pinned ? PinActiveBrush : (Brush)FindResource("TextDimBrush");
            BtnPin.ToolTip = _pinned
                ? "已置顶：始终显示在最前（点击取消置顶，变为普通窗口）"
                : "置顶显示（点击钉住，始终在最前）";
            // 视觉提示：钉住时标题栏左侧色条变亮
            if (save) SaveState();
        }

        private void BtnPin_Click(object sender, RoutedEventArgs e)
        {
            _pinned = !_pinned;
            ApplyPinState(save: true);
        }

        /// <summary>是否在刷新前做一次同步：首次加载必做；之后仅在自己刚写过看板时先等等（避免读到写了一半的文件）。</summary>
        private bool ShouldSyncBeforeRead()
        {
            if (!_dbSyncChecked) return true;
            return (DateTime.UtcNow - _lastBoardWriteUtc).TotalMilliseconds >= 400;
        }

        /// <summary>
        /// 刷新时如果发现 SQLite 中的任务集合与 Markdown 看板不一致（例如上次同步遇到数据库锁），返回 true 让调用方重同步一次。
        /// </summary>
        private bool NeedsMdWinsResync(List<TaskItem> dbTasks)
        {
            try
            {
                var md = _store.ReadBoardTasks();
                if (md.Count != dbTasks.Count) return true;
                for (int i = 0; i < md.Count; i++)
                {
                    var a = md[i]; var b = dbTasks[i];
                    if (a.Id != b.Id || a.Status != b.Status || a.Desc != b.Desc || a.DueText != b.DueText) return true;
                }
            }
            catch { }
            return false;
        }

        private bool UseSqlite()
        {
            try { return _db.LastError == null && File.Exists(_db.DbPath); }
            catch { return false; }
        }

        /// <summary>
        /// 便签自己或其它程序（如外部工具整理任务）改了看板后，把改动同步进 SQLite；
        /// 同时确保 SQLite 里已有任务全部来自 任务看板.md（首次加载时若库是空的，会从看板全量导入）。
        /// </summary>
        private void SyncAfterBoardWrite()
        {
            _lastBoardWriteUtc = DateTime.UtcNow;
            Diag.Log("board-written; synchronizing SQLite");
            SyncNow();
        }

        private void SyncNow()
        {
            _lastSyncSig = "";   // 强制下一次 SyncBoardToDb 真正读文件
            SyncBoardToDb();
            if (_db.LastError != null) Diag.Log("sqlite-sync-error: " + _db.LastError);
        }

        // ------------------------------------------------------------ 数据（SQLite 为主，Markdown 为源）

        /// <summary>看板文件的变更签名（大小 + 最后写入时间）；文件不存在返回 "missing"。</summary>
        private string BoardSignature()
        {
            try
            {
                var fi = new FileInfo(_store.BoardPath);
                return fi.Exists ? fi.Length + ":" + fi.LastWriteTimeUtc.Ticks : "missing";
            }
            catch { return "error"; }
        }

        private bool MarkdownChanged()
        {
            return BoardSignature() != _lastSyncSig;
        }

        /// <summary>
        /// 把看板（Markdown）同步进 SQLite。返回是否有变化。
        /// 若 SQLite 中已有任务的 row_hash 与 md_hash 不一致（只有库被改过），把库内容回写看板。
        /// </summary>
        private bool SyncBoardToDb(bool quiet = false)
        {
            var sig = BoardSignature();
            if (sig == _lastSyncSig) return false;
            _lastSyncSig = sig;

            bool changed = _db.SyncFromMarkdown(_store.BoardPath, _store.SourceLabel(), out var merged, out var needsExport);
            if (_db.LastError != null)
            {
                if (!quiet) Diag.Log("sqlite-sync-error: " + _db.LastError);
                return false;
            }
            if (needsExport)
            {
                // 只有库变了（MD 未变）：以库为准回写看板，两边重新一致
                if (_db.ExportToBoard(_store.BoardPath))
                {
                    _db.MarkExported(_store.BoardPath);
                    _lastBoardWriteUtc = DateTime.UtcNow;
                    _lastSyncSig = BoardSignature();
                    changed = true;
                }
                else
                {
                    Diag.Log("sqlite-export-error: " + _db.LastError);
                }
            }
            return changed;
        }

        /// <summary>
        /// 每 7 秒的例行检查：
        /// 1) 看板文件变了 → 同步进 SQLite 并刷新界面；
        /// 2) 看板没变但 SQLite 里有库侧改动（dirty 行）→ 回写看板并刷新。
        /// </summary>
        private void PeriodicCheck()
        {
            // 自己刚写完看板的一小段时间内不处理，避免文件写入瞬间的半截内容被读进去
            if ((DateTime.UtcNow - _lastBoardWriteUtc).TotalMilliseconds < 400) return;

            bool mdChanged = MarkdownChanged();
            bool dbDirty = false;
            if (UseSqlite())
            {
                try { dbDirty = _db.CountDirty() > 0; } catch { dbDirty = false; }
            }
            if (!mdChanged && !dbDirty) return;

            if (mdChanged)
            {
                SyncBoardToDb(quiet: true);
            }
            else
            {
                // 只有库变了（例如别的进程改了状态）：以库为准回写看板
                if (_db.ExportToBoard(_store.BoardPath))
                {
                    _db.MarkExported(_store.BoardPath);
                    _lastBoardWriteUtc = DateTime.UtcNow;
                    _lastSyncSig = BoardSignature();
                }
                else
                {
                    Diag.Log("sqlite-export-error: " + _db.LastError);
                }
            }
            Refresh();
        }

        private void Refresh()
        {
            var now = DateTime.Now;
            // 读之前先把看板最新改动同步进 SQLite（看门狗/编辑器改过任务时这里即刻生效，不必等 7 秒定时器）
            if (ShouldSyncBeforeRead()) SyncBoardToDb();
            _dbSyncChecked = true;

            // 数据源：SQLite；数据库不可用时回退到 Markdown
            List<TaskItem> tasks;
            if (UseSqlite())
            {
                tasks = _db.VisibleTasks(now, 3);
                if (_db.LastError != null) tasks = _store.VisibleTasks(now, 3);   // 读失败回退 MD
            }
            else
            {
                tasks = _store.VisibleTasks(now, 3);
            }
            // 二次核对：如果同步/读取时发现库状态与 Markdown 不一致（例如上一次同步因临时锁失败），以 Markdown 为准再同步一次
            if (UseSqlite() && _db.LastError == null && NeedsMdWinsResync(tasks))
            {
                _lastSyncSig = "";
                SyncBoardToDb();
                if (UseSqlite() && _db.LastError == null) tasks = _db.VisibleTasks(now, 3);
            }
            if (!_showDone) tasks = tasks.Where(t => t.Status != "已完成").ToList();
            var vms = new List<TaskVm>();
            for (int i = 0; i < tasks.Count; i++)
            {
                vms.Add(TaskVm.From(tasks[i], i == 0, i == tasks.Count - 1));
            }
            Timeline.ItemsSource = vms;
            EmptyHint.Visibility = vms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            _hasDueSoon = false;
            for (int i = 0; i < vms.Count; i++) if (vms[i].IsDueSoon) { _hasDueSoon = true; break; }

            int active = 0;
            for (int i = 0; i < vms.Count; i++) if (!vms[i].IsCompleted) active++;
            var cn = "日一二三四五六"[(int)now.DayOfWeek];
            string hint = vms.Count == 0 ? "无临期任务" : (active == 0 ? "均已完成" : $"{active} 项临期");
            SubTitle.Text = $"{now.Month}月{now.Day}日 周{cn} · {hint}";
        }

        // ------------------------------------------------------------ 即将到期呼吸闪烁

        private double _breathPhase;
        private static readonly double BreathMin = 0.62;   // 最低不透明度
        private bool _hasDueSoon;                          // 当前有无即将到期项，没有就让计时器空转退出

        private void TickBreath()
        {
            // 原生拖动/缩放期间不刷新透明度：分层窗口每次改透明度都要整窗重绘，会拖慢拖动
            if (!_hasDueSoon || _nativeMoving || _resizing || !IsVisible) return;

            _breathPhase += 0.06 / 1.1;              // 周期 ~2.2s（1.1s 单程）
            if (_breathPhase >= 2) _breathPhase -= 2;
            // 0→1→0 的余弦曲线
            double wave = 0.5 * (1 - Math.Cos(Math.PI * _breathPhase));
            double opacity = BreathMin + (1 - BreathMin) * wave;

            var items = Timeline.ItemsSource as List<TaskVm>;
            if (items == null) return;
            foreach (var vm in items)
            {
                var container = Timeline.ItemContainerGenerator.ContainerFromItem(vm) as FrameworkElement;
                if (container == null) continue;
                double target = vm.IsDueSoon && !container.IsMouseOver ? opacity : 1.0;
                // 差值太小就不写，避免每 60ms 触发一次分层窗口重绘
                if (Math.Abs(container.Opacity - target) > 0.01) container.Opacity = target;
            }
        }

        // ------------------------------------------------------------ 贴边自动隐藏

        private void ChkShowDone_Changed(object sender, RoutedEventArgs e)
        {
            bool on = ChkShowDone.IsChecked == true;
            if (on == _showDone) return;
            _showDone = on;
            SaveState();
            Refresh();
        }

        private void ChkEdgeHide_Changed(object sender, RoutedEventArgs e)
        {
            bool on = ChkEdgeHide.IsChecked == true;
            if (on == _edgeHideEnabled) return;
            _edgeHideEnabled = on;
            if (on)
            {
                _edgeTimer.Start();
                DockIfAtEdge();
            }
            else
            {
                _edgeTimer.Stop();
                if (_edgeHidden) ShowFromEdge();
                _edgeHidden = false;
                _edgeDocked = false;
                _edgeArmed = false;
                _edgeSide = EdgeSide.None;
                _cursorLeftAt = DateTime.MinValue;
                ClearTopmostBoost();
            }
            SaveState();
        }

        private void ClearTopmostBoost()
        {
            if (!_topmostBoost) return;
            _topmostBoost = false;
            Topmost = _pinned;
        }

        /// <summary>判断当前窗口是否贴在某块显示器的外边缘（仅虚拟桌面最外侧的左/右/上边可贴）。
        /// 贴边时把窗口对齐到边缘，并记为停靠状态。</summary>
        private void DockIfAtEdge()
        {
            if (!_edgeHideEnabled || _edgeHidden) return;
            if (!TryGetDockEdge(out var side, out var aligned))
            {
                _edgeDocked = false;
                _edgeSide = EdgeSide.None;
                _cursorLeftAt = DateTime.MinValue;
                ClearTopmostBoost();
                return;
            }
            _edgeSide = side;
            _shownRect = aligned;
            _edgeDocked = true;
            _cursorLeftAt = DateTime.MinValue;
            if (!TryGetWindowPx(out var r) || r.Left != aligned.Left || r.Top != aligned.Top)
                SetWindowPxRect(aligned);   // 距边缘只差几像素时对齐贴边，弹出位置才齐整
            ClearTopmostBoost();
        }

        private bool TryGetDockEdge(out EdgeSide side, out RECT aligned)
        {
            side = EdgeSide.None;
            aligned = default;
            if (!TryGetWindowPx(out var r)) return false;
            if (!TryGetMonitorRect(out var mon)) return false;
            var (vl, vt, vw, vh) = GetVirtualScreenPx();
            int vr = vl + vw;
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            if (mon.Left == vl && r.Left <= mon.Left + EdgeSnap)
            {
                side = EdgeSide.Left;
                aligned = r;
                aligned.Left = mon.Left; aligned.Right = mon.Left + w;
                return true;
            }
            if (mon.Right == vr && r.Right >= mon.Right - EdgeSnap)
            {
                side = EdgeSide.Right;
                aligned = r;
                aligned.Right = mon.Right; aligned.Left = mon.Right - w;
                return true;
            }
            if (mon.Top == vt && r.Top <= mon.Top + EdgeSnap)
            {
                side = EdgeSide.Top;
                aligned = r;
                aligned.Top = mon.Top; aligned.Bottom = mon.Top + h;
                return true;
            }
            return false;
        }

        /// <summary>鼠标是否位于屏幕边缘的弹出热区（沿窗口所在的那一段边缘）。</summary>
        private bool InEdgeHotzone(double x, double y)
        {
            var (vl, vt, vw, vh) = GetVirtualScreenPx();
            int vr = vl + vw;
            switch (_edgeSide)
            {
                case EdgeSide.Left:
                    return x <= vl + EdgeHot && y >= _shownRect.Top - 4 && y <= _shownRect.Bottom + 4;
                case EdgeSide.Right:
                    return x >= vr - EdgeHot && y >= _shownRect.Top - 4 && y <= _shownRect.Bottom + 4;
                case EdgeSide.Top:
                    return y <= vt + EdgeHot && x >= _shownRect.Left - 4 && x <= _shownRect.Right + 4;
            }
            return false;
        }

        private static bool InRect(double x, double y, RECT r)
        {
            return x >= r.Left && x <= r.Right && y >= r.Top && y <= r.Bottom;
        }

        /// <summary>把窗口移出屏幕边缘，仅留 EdgeReveal 宽的卡片边作为可见把手。</summary>
        private void HideToEdge()
        {
            if (!_edgeHideEnabled || _edgeHidden || _edgeSide == EdgeSide.None) return;
            if (!TryGetWindowPx(out var r)) return;
            _shownRect = r;

            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            int margin = (int)Math.Round(RootBorder.Margin.Left * DpiScale());   // 卡片外侧的透明/阴影边距
            var (vl, vt, vw, vh) = GetVirtualScreenPx();
            int left = r.Left, top = r.Top;
            switch (_edgeSide)
            {
                case EdgeSide.Left:  left = vl + EdgeReveal + margin - w; break;   // 卡片右缘留在屏幕内 EdgeReveal 宽
                case EdgeSide.Right: left = vl + vw - EdgeReveal - margin; break;  // 卡片左缘留在屏幕内 EdgeReveal 宽
                case EdgeSide.Top:   top = vt + EdgeReveal + margin - h; break;    // 卡片下缘留在屏幕内 EdgeReveal 宽
            }

            var (cx, cy) = GetCursorScreenPos();
            _edgeArmed = !InEdgeHotzone(cx, cy);   // 鼠标还压在边缘时先不武装，等移开再靠近才弹
            _edgeHidden = true;
            _cursorLeftAt = DateTime.MinValue;
            _topmostBoost = false;
            if (!_pinned) Topmost = false;         // 收起后恢复普通窗口层级
            SetWindowPxRect(left, top, w, h);
        }

        /// <summary>从边缘弹回原来的完整位置。</summary>
        private void ShowFromEdge()
        {
            if (!_edgeHidden) return;
            _edgeHidden = false;
            _edgeArmed = false;
            _cursorLeftAt = DateTime.MinValue;
            if (_shownRect.Right > _shownRect.Left) SetWindowPxRect(_shownRect);
            if (!_pinned && !Topmost)
            {
                Topmost = true;        // 临时抬到最前，保证弹出时不被其它窗口盖住；收起/移动后恢复
                _topmostBoost = true;
            }
        }

        private void TickEdge()
        {
            if (!_edgeHideEnabled || _nativeMoving || _resizing || IsModalBusy) return;
            var (cx, cy) = GetCursorScreenPos();

            if (_edgeHidden)
            {
                if (!_edgeArmed)
                {
                    if (!InEdgeHotzone(cx, cy)) _edgeArmed = true;   // 鼠标离开热区后才允许下一次弹出
                    return;
                }
                if (InEdgeHotzone(cx, cy)) ShowFromEdge();
                return;
            }

            if (!_edgeDocked) return;

            // 显示态且已停靠：鼠标离开窗口一段时间后自动收起
            if (InRect(cx, cy, _shownRect))
            {
                _cursorLeftAt = DateTime.MinValue;
            }
            else if (_cursorLeftAt == DateTime.MinValue)
            {
                _cursorLeftAt = DateTime.Now;
            }
            else if ((DateTime.Now - _cursorLeftAt).TotalMilliseconds >= EdgeHideDelayMs)
            {
                HideToEdge();
            }
        }

        // ------------------------------------------------------------ 头部按钮 / 拖动

        // 拖动交给系统窗口管理器：ReleaseCapture 后发 WM_NCLBUTTONDOWN(HTCAPTION)，
        // 进入和拖动普通窗口标题栏完全相同的系统移动循环。
        // 之前自己逐帧改 Left/Top 的写法有两个毛病：高频鼠标下 WPF 逐帧 SetWindowPos 会积压卡顿；
        // 失焦窗口首次点击时鼠标捕获不稳，会出现「按住一会儿才拖得动」。交给系统后两者都没有。
        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            // 注意：不能因 ClickCount>1 直接 return。同一位置连点两下（或点一下再马上拖）时
            // WPF 会把第二次按下标成 ClickCount=2，早退会把这次拖动吃掉，表现就是「点了拖不动，
            // 停一会儿才拖得动」。双击标题栏也不会最大化：WM_NCLBUTTONDBLCLK 已在 WndProc 里吞掉。
            if (IsModalBusy) { e.Handled = true; return; }
            if (_edgeHidden) { e.Handled = true; return; }          // 收起态不拖，鼠标靠近会自动弹出
            if (e.OriginalSource is DependencyObject src && IsInsideButton(src)) return;
            if (_hwnd == IntPtr.Zero) return;

            // 缩放可能残留状态或鼠标捕获（例如松开事件丢失、在别处松开）：先复位，避免之后的移动被当成缩放拉回原位
            if (_resizing || _activeGrip != null) ResetResize();
            try { if (Mouse.Captured != null) Mouse.Capture(null); } catch { }

            e.Handled = true;
            RECT before = default;
            TryGetWindowPx(out before);
            try
            {
                Diag.Log($"drag-down click={e.ClickCount} before=({before.Left},{before.Top},{before.Right - before.Left}x{before.Bottom - before.Top})");
                ReleaseCapture();
                SendMessage(_hwnd, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
            }
            catch (Exception ex)
            {
                Diag.Log("drag-error " + ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                _nativeMoving = false;
                RECT after = default;
                if (TryGetWindowPx(out after))
                    Diag.Log($"drag-up rect=({after.Left},{after.Top},{after.Right - after.Left}x{after.Bottom - after.Top})");
                DockIfAtEdge();
                SaveState();
            }
        }

        private static bool IsInsideButton(DependencyObject src)
        {
            // 沿可视树向上找，遇到 Button 则视为交互控件，不触发拖动
            try
            {
                while (src != null)
                {
                    if (src is System.Windows.Controls.Primitives.ButtonBase) return true;
                    if (!(src is Visual || src is System.Windows.Media.Media3D.Visual3D)) break;
                    src = VisualTreeHelper.GetParent(src);
                }
            }
            catch { }
            return false;
        }

        /// <summary>新增任务的默认责任人：优先环境变量 SMART2DO_OWNER，否则当前 Windows 用户名。</summary>
        private static string DefaultOwner()
        {
            var env = Environment.GetEnvironmentVariable("SMART2DO_OWNER");
            if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
            try { return Environment.UserName ?? ""; } catch { return ""; }
        }

        private void BtnAdd_Click(object sender, RoutedEventArgs e)
        {
            if (IsModalBusy) return;
            IsModalBusy = true;
            try
            {
                var dlg = new AddTaskDialog { Owner = this };
                var ok = dlg.ShowDialog();
                if (ok == true && dlg.Value != null)
                {
                    var v = dlg.Value;
                    var newId = _store.AddTask(v.Matter, v.Time, v.Place, v.People, v.Task, v.Note, v.Other,
                                               DefaultOwner(), v.Due);
                    if (newId != null)
                    {
                        SyncAfterBoardWrite();   // 同步写入 SQLite
                        Refresh();
                    }
                }
            }
            finally
            {
                IsModalBusy = false;
            }
        }

        private void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            // 手动刷新：强制重新同步看板 → SQLite
            _lastSyncSig = "";
            Refresh();
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        // ------------------------------------------------------------ 缩放（四角 + 四边）

        private void GripTL_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => BeginResize(GripTL, true, true, false, false, e);
        private void GripTR_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => BeginResize(GripTR, false, true, true, false, e);
        private void GripBL_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => BeginResize(GripBL, true, false, false, true, e);
        private void GripBR_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => BeginResize(GripBR, false, false, true, true, e);
        private void GripTop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => BeginResize(GripTop, false, true, false, false, e);
        private void GripBottom_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => BeginResize(GripBottom, false, false, false, true, e);
        private void GripLeft_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => BeginResize(GripLeft, true, false, false, false, e);
        private void GripRight_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => BeginResize(GripRight, false, false, true, false, e);

        private void BeginResize(FrameworkElement grip, bool left, bool top, bool right, bool bottom, MouseButtonEventArgs e)
        {
            if (!TryGetWindowPx(out var r)) return;
            _resizing = true;
            _resizeLeft = left;
            _resizeTop = top;
            _resizeRight = right;
            _resizeBottom = bottom;
            _activeGrip = grip;

            var (cx, cy) = GetCursorScreenPos();
            _resizeStartCursorX = cx;
            _resizeStartCursorY = cy;
            _resizeStartLeft = r.Left;
            _resizeStartTop = r.Top;
            _resizeStartW = r.Right - r.Left;
            _resizeStartH = r.Bottom - r.Top;

            if (!grip.CaptureMouse()) grip.CaptureMouse();
            Diag.Log($"resize-down {grip.Name}");
            e.Handled = true;
        }

        /// <summary>清除缩放状态并释放所有鼠标捕获（缩放异常中断或残留时兜底）。</summary>
        private void ResetResize()
        {
            _resizing = false;
            _activeGrip = null;
            try { Mouse.Capture(null); } catch { }
            Diag.Log("resize-reset");
        }

        /// <summary>缩放过程中意外丢失鼠标捕获（例如窗口失活）：结束缩放并保存，避免状态残留。</summary>
        private void Grip_LostMouseCapture(object sender, MouseEventArgs e)
        {
            if (!_resizing || !ReferenceEquals(sender, _activeGrip)) return;
            _resizing = false;
            _activeGrip = null;
            Diag.Log("resize-lost-capture");
            DockIfAtEdge();
            SaveState();
        }

        private void Grip_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_resizing || _hwnd == IntPtr.Zero) return;

            var (cx, cy) = GetCursorScreenPos();
            double dx = cx - _resizeStartCursorX;
            double dy = cy - _resizeStartCursorY;

            var (vl, vt, vw, vh) = GetVirtualScreenPx();
            double scale = DpiScale();
            double minW = Math.Ceiling(MinWidth * scale);
            double minH = Math.Ceiling(MinHeight * scale);

            var r = ResizeMath.Compute(
                new ResizeMath.Rect(_resizeStartLeft, _resizeStartTop, _resizeStartW, _resizeStartH),
                dx, dy,
                _resizeLeft, _resizeTop, _resizeRight, _resizeBottom,
                minW, minH, vl, vt);

            // 右/下边界同样夹在虚拟桌面内
            double maxRight = vl + vw, maxBottom = vt + vh;
            double w = Math.Max(minW, Math.Min(r.Width, maxRight - r.Left));
            double h = Math.Max(minH, Math.Min(r.Height, maxBottom - r.Top));

            SetWindowPos(_hwnd, IntPtr.Zero, (int)Math.Round(r.Left), (int)Math.Round(r.Top),
                (int)Math.Round(w), (int)Math.Round(h),
                SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }

        private void Grip_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_resizing) return;
            Grip_MouseMove(sender, e);   // 按最终光标位置补算一次，避免松开前最后一小段位移丢失
            _resizing = false;
            var grip = _activeGrip;
            _activeGrip = null;
            try { grip?.ReleaseMouseCapture(); Mouse.Capture(null); } catch { }
            Diag.Log("resize-up");
            DockIfAtEdge();
            SaveState();
        }

        // ------------------------------------------------------------ 条目交互

        private void Item_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is TaskVm vm)
            {
                // 已完成的卡片只是置灰留痕，点击不再触发完成确认
                if (vm.IsCompleted) { e.Handled = true; return; }
                // 已有弹窗打开时避免重复触发（Modal 对话框会阻塞消息泵）
                if (IsModalBusy) { e.Handled = true; return; }

                // 点击完成前先确认，防止误点
                IsModalBusy = true;
                bool ok;
                try
                {
                    ok = ConfirmDialog.Ask(new WindowInteropHelper(this).Handle,
                        $"把「{vm.Id} {Shorten(vm.Title)}」标记为已完成？\n\n误点可在完成后用「撤销」恢复。",
                        "确认完成");
                }
                finally
                {
                    IsModalBusy = false;
                }

                if (!ok) { e.Handled = true; return; }

                var old = CurrentStatus(vm.Id);
                if (SetStatusBoth(vm.Id, "已完成"))
                {
                    RememberUndo(vm, old);
                    e.Handled = true;
                }
            }
        }

        private bool IsModalBusy;

        private string CurrentStatus(string id)
        {
            var t = _store.ReadBoardTasks().FirstOrDefault(x => x.Id == id);
            return t?.Status ?? "进行中";
        }

        /// <summary>改状态：先写 Markdown 看板（人可读主稿），再同步写入 SQLite，最后刷新界面。</summary>
        private bool SetStatusBoth(string id, string status)
        {
            bool mdOk = _store.SetStatus(id, status);
            if (mdOk) SyncAfterBoardWrite();
            Refresh();
            return mdOk;
        }

        private static string Shorten(string s)
        {
            s = (s ?? "").Replace("\n", " ").Trim();
            return s.Length <= 16 ? s : s.Substring(0, 16) + "…";
        }

        private void Item_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!(sender is FrameworkElement fe) || !(fe.DataContext is TaskVm vm)) return;

            var menu = new ContextMenu { Style = (Style)FindResource("DarkMenu") };
            if (vm.IsCompleted)
            {
                // 已完成项：提供恢复入口（左键点击已置灰留痕，不直接弹确认框）
                menu.Items.Add(MakeItem("恢复为进行中", () =>
                {
                    SetStatusBoth(vm.Id, "进行中");
                }));
            }
            else
            {
                menu.Items.Add(MakeItem("标记为已完成…", () =>
                {
                    IsModalBusy = true;
                    bool ok;
                    try
                    {
                        ok = ConfirmDialog.Ask(new WindowInteropHelper(this).Handle,
                            $"把「{vm.Id} {Shorten(vm.Title)}」标记为已完成？", "确认完成");
                    }
                    finally { IsModalBusy = false; }
                    if (!ok) return;
                    var old = CurrentStatus(vm.Id);
                    if (SetStatusBoth(vm.Id, "已完成")) { RememberUndo(vm, old); }
                }));
                menu.Items.Add(MakeItem("标记为已废弃…", () =>
                {
                    IsModalBusy = true;
                    bool ok;
                    try
                    {
                        ok = ConfirmDialog.Ask(new WindowInteropHelper(this).Handle,
                            $"把「{vm.Id} {Shorten(vm.Title)}」标记为已废弃？", "确认废弃");
                    }
                    finally { IsModalBusy = false; }
                    if (!ok) return;
                    var old = CurrentStatus(vm.Id);
                    if (SetStatusBoth(vm.Id, "已废弃")) { RememberUndo(vm, old); }
                }));
            }
            menu.Items.Add(MakeItem("复制事项", () =>
            {
                try { Clipboard.SetText($"{vm.Id} {vm.RawDesc}（截止 {vm.DueText}）"); } catch { }
            }));
            menu.Items.Add(MakeItem("刷新", Refresh));
            menu.Items.Add(MakeItem("退出", Close));
            menu.PlacementTarget = fe;
            menu.IsOpen = true;
            e.Handled = true;
        }

        private MenuItem MakeItem(string header, Action action)
        {
            var mi = new MenuItem { Header = header, Style = (Style)FindResource("DarkMenuItem") };
            mi.Click += (_, __) => action();
            return mi;
        }

        // ------------------------------------------------------------ 撤销

        private void RememberUndo(TaskVm vm, string oldStatus)
        {
            _undo = new UndoRecord { TaskId = vm.Id, OldStatus = oldStatus, Title = Shorten(vm.Title), At = DateTime.Now };
            UndoText.Text = $"已标记 {vm.Id} 为已完成 · 误点可恢复";
            UndoBar.Visibility = Visibility.Visible;
            _undoTimer.Stop();
            _undoTimer.Start();
        }

        private void TickUndoTimer()
        {
            if (_undo == null) { _undoTimer.Stop(); return; }
            var age = (DateTime.Now - _undo.At).TotalSeconds;
            if (age > 120)
            {
                _undoTimer.Stop();
                UndoBar.Visibility = Visibility.Collapsed;
            }
        }

        private void BtnUndo_Click(object sender, RoutedEventArgs e)
        {
            if (_undo == null) { UndoBar.Visibility = Visibility.Collapsed; return; }
            var u = _undo;
            _undo = null;
            _undoTimer.Stop();
            SetStatusBoth(u.TaskId, u.OldStatus);
            UndoBar.Visibility = Visibility.Collapsed;
        }

        private void BtnUndoDismiss_Click(object sender, RoutedEventArgs e)
        {
            _undo = null;
            _undoTimer.Stop();
            UndoBar.Visibility = Visibility.Collapsed;
        }
    }
}
