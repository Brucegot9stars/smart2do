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
        private int _timelineLayout;           // 时间线树布局：0 左（默认）/ 1 中（左右交替）/ 2 右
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
        private SqliteStore _db = new SqliteStore(AppSettings.CurrentDbPath);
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
            public DateTime At;
        }
        private UndoRecord _undo;
        private DispatcherTimer _undoTimer;

        // 即将到期呼吸闪烁：自行驱动 Opacity（比 XAML 触发器可控；悬停时停闪只留高亮）
        private DispatcherTimer _breathTimer;

        // 左侧任务大纲侧边栏（默认收缩；展开时占独立列并把窗口加宽，内容区不被遮挡）
        private const double SidebarFullWidth = 244;
        private const double DefaultMinWidth = 252;
        private bool _sidebarOpen;
        private int _sidebarExtraPx;     // 展开侧边栏时额外增加的窗口宽度（物理像素）
        private int _sidebarShiftPx;     // 展开时为保持内容区位置不动而左移的像素（0 表示向右加宽）

        // 最大化 / 还原（自绘标题栏，最大化到当前显示器工作区，不覆盖任务栏）
        private bool _maximized;
        private bool _maximizedSidebarOpen;   // 最大化时侧边栏是否展开（决定 _restoreRectPx 是否含加宽量）
        private RECT _restoreRectPx;
        private List<TaskItem> _allTasks = new List<TaskItem>();
        private readonly HashSet<string> _collapsedGroups = new HashSet<string>(StringComparer.Ordinal);
        private DispatcherTimer _outlineNoteTimer;

        // 任务级外观覆盖（自定义颜色 / 手动高亮）：随 widget_state.json 持久化，不写入 Markdown 看板
        private readonly Dictionary<string, TaskStyle> _taskStyles = new Dictionary<string, TaskStyle>(StringComparer.Ordinal);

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

            _outlineNoteTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _outlineNoteTimer.Tick += (_, __) =>
            {
                _outlineNoteTimer.Stop();
                if (OutlineNote != null) OutlineNote.Visibility = Visibility.Collapsed;
            };

            // 从任务栏/Alt+Tab 重新激活一个已收起的窗口时，直接弹回，避免"激活了却看不见"
            Activated += (_, __) => { if (_edgeHidden) ShowFromEdge(); };

            // 主题切换（手动设置或跟随系统变化）后重建视图模型，并刷新代码里直接设置的画刷
            ThemeManager.ThemeChanged += OnThemeChanged;
        }

        private void OnThemeChanged()
        {
            if (!IsLoaded) return;
            ApplyPinState(save: false);
            UpdateSidebarButtonColor();
            SyncQuickThemeSwitch();
            Refresh();
        }

        // 标题栏左上角明暗快捷滑动开关：勾选 = 深色，未勾选 = 浅色；程序同步状态时避免回写
        private bool _syncingThemeSwitch;

        private void SyncQuickThemeSwitch()
        {
            if (ChkQuickTheme == null) return;
            _syncingThemeSwitch = true;
            try
            {
                ChkQuickTheme.IsChecked = !ThemeManager.IsLight;
                ChkQuickTheme.ToolTip = ThemeManager.IsLight
                    ? "明暗风格：当前浅色，点击切换为深色"
                    : "明暗风格：当前深色，点击切换为浅色";
            }
            finally { _syncingThemeSwitch = false; }
        }

        private void ChkQuickTheme_Changed(object sender, RoutedEventArgs e)
        {
            if (_syncingThemeSwitch || !IsLoaded) return;
            var target = ChkQuickTheme.IsChecked == true ? AppSettings.ThemeDark : AppSettings.ThemeLight;
            AppSettings.SaveTheme(target);
            ThemeManager.Apply(AppSettings.CurrentTheme);   // 触发 ThemeChanged → 同步开关/刷新界面
            Diag.Log($"quick-theme theme={AppSettings.CurrentTheme}");
            SyncQuickThemeSwitch();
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
                    // 双击标题栏：在最大化 / 还原之间切换（延后到消息返回后执行，避免在窗口过程里重入移动窗口）
                    handled = true;
                    if (!IsModalBusy)
                        Dispatcher.BeginInvoke(new Action(() => ToggleMaximize()), DispatcherPriority.Input);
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

            // 时间线树布局：默认左侧；恢复后同步三段式滑动开关位置与模板
            _timelineLayout = NormalizeTimelineLayout(st.TimelineLayout);
            SyncTimelineLayoutUi(animate: false);
            ApplyTimelineLayoutTemplate();

            // 贴边隐藏开关：默认关闭；打开后若窗口已在边缘则进入停靠
            _edgeHideEnabled = st.EdgeHide ?? false;
            ChkEdgeHide.IsChecked = _edgeHideEnabled;
            if (_edgeHideEnabled)
            {
                _edgeTimer.Start();
                DockIfAtEdge();
            }

            // 任务外观覆盖（颜色 / 高亮）
            _taskStyles.Clear();
            if (st.TaskStyles != null)
            {
                foreach (var kv in st.TaskStyles)
                {
                    if (string.IsNullOrEmpty(kv.Key) || kv.Value == null) continue;
                    var color = TaskStylePalette.NormalizeColor(kv.Value.Color);
                    if (color == null && !kv.Value.Highlight.HasValue) continue;
                    _taskStyles[kv.Key] = new TaskStyle { Color = color, Highlight = kv.Value.Highlight };
                }
            }

            // 应用窗口透明度（设置项，40%–100%）
            RootBorder.Opacity = AppSettings.CurrentOpacityFactor;

            // 同步标题栏明暗滑动开关到当前生效主题
            SyncQuickThemeSwitch();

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
            ThemeManager.ThemeChanged -= OnThemeChanged;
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
            // 最大化时保存还原后的普通窗口矩形，而不是铺满工作区的矩形
            bool hasSidebarExtra = _sidebarOpen;
            if (_maximized && _restoreRectPx.Right > _restoreRectPx.Left)
            {
                r = _restoreRectPx;
                hasPx = true;
                hasSidebarExtra = _maximizedSidebarOpen;
            }
            // 侧边栏加宽量不进入持久化状态：保存「收起侧边栏状态」下的窗口位置与宽度
            if (hasPx && hasSidebarExtra && (_sidebarExtraPx > 0 || _sidebarShiftPx > 0))
            {
                int baseWidth = (r.Right - r.Left) - _sidebarExtraPx;
                r.Left += _sidebarShiftPx;
                r.Right = r.Left + baseWidth;
            }
            _store.UpdateState(s =>
            {
                if (hasPx)
                {
                    double inv = 1.0 / scale;
                    s.PX = r.Left; s.PY = r.Top;
                    s.PW = r.Right - r.Left; s.PH = r.Bottom - r.Top;
                    s.X = r.Left * inv; s.Y = r.Top * inv;
                    s.W = (r.Right - r.Left) * inv; s.H = (r.Bottom - r.Top) * inv;
                }
                s.Pinned = _pinned;
                s.EdgeHide = _edgeHideEnabled;
                s.ShowDone = _showDone;
                s.TimelineLayout = _timelineLayout;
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

        /// <summary>窗口所在显示器的工作区（排除任务栏），最大化用。</summary>
        private bool TryGetMonitorWorkRect(out RECT work)
        {
            work = default;
            if (_hwnd == IntPtr.Zero) return false;
            var hMon = MonitorFromWindow(_hwnd, MONITOR_DEFAULTTONEAREST);
            if (hMon == IntPtr.Zero) return false;
            var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(MONITORINFO)) };
            if (!GetMonitorInfo(hMon, ref mi)) return false;
            work = mi.rcWork;
            return true;
        }

        // ------------------------------------------------------------ 钉住

        private void ApplyPinState(bool save)
        {
            _topmostBoost = false;
            Topmost = _pinned;
            BtnPin.Foreground = _pinned ? (Brush)FindResource("AccentBrush") : (Brush)FindResource("TextDimBrush");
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
                var map = new Dictionary<string, TaskItem>(StringComparer.Ordinal);
                foreach (var t in dbTasks) map[t.Id] = t;
                foreach (var a in md)
                {
                    if (!map.TryGetValue(a.Id, out var b)) return true;
                    if (a.Status != b.Status || a.Desc != b.Desc || a.DueText != b.DueText) return true;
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

        /// <summary>读出看板全部任务（SQLite 优先，不可用时回退 Markdown），Delta 按 now 计算。</summary>
        private List<TaskItem> ReadAllTasks(DateTime now)
        {
            List<TaskItem> all;
            if (UseSqlite())
            {
                all = _db.ReadBoardTasks(now);
                if (_db.LastError != null) all = _store.ReadBoardTasks();
            }
            else
            {
                all = _store.ReadBoardTasks();
            }
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Due.HasValue) all[i].Delta = all[i].Due.Value - now;
            }
            return all;
        }

        /// <summary>
        /// 时间轴可见任务：状态为进行中/待确认/已完成，且在配置的时间范围（日 / 周 / 月 / 年 / 全部，默认周）
        /// 内到期或已逾期，按截止升序。
        /// </summary>
        private static List<TaskItem> SelectVisibleTasks(List<TaskItem> all)
        {
            var window = AppSettings.TimelineRangeWindow(AppSettings.CurrentTimelineRange, AppSettings.CurrentTimelineCustomDays);
            return all.Where(t => t.Status == "进行中" || t.Status == "待确认" || t.Status == "已完成")
                      .Where(t => t.Due != null && (t.Delta.TotalSeconds < 0 || window == null || t.Delta <= window.Value))
                      .OrderBy(t => t.Due)
                      .ToList();
        }

        private void Refresh()
        {
            var now = DateTime.Now;
            // 读之前先把看板最新改动同步进 SQLite（看门狗/编辑器改过任务时这里即刻生效，不必等 7 秒定时器）
            if (ShouldSyncBeforeRead()) SyncBoardToDb();
            _dbSyncChecked = true;

            // 数据源：SQLite；数据库不可用时回退到 Markdown
            var allTasks = ReadAllTasks(now);
            var tasks = SelectVisibleTasks(allTasks);

            // 二次核对：如果同步/读取时发现库状态与 Markdown 不一致（例如上一次同步因临时锁失败），以 Markdown 为准再同步一次
            if (UseSqlite() && _db.LastError == null && NeedsMdWinsResync(allTasks))
            {
                _lastSyncSig = "";
                SyncBoardToDb();
                if (UseSqlite() && _db.LastError == null)
                {
                    allTasks = ReadAllTasks(now);
                    tasks = SelectVisibleTasks(allTasks);
                }
            }
            if (!_showDone) tasks = tasks.Where(t => t.Status != "已完成").ToList();
            var vms = new List<TaskVm>();
            for (int i = 0; i < tasks.Count; i++)
            {
                vms.Add(TaskVm.From(tasks[i], i == 0, i == tasks.Count - 1, StyleFor(tasks[i].Id),
                    _timelineLayout, i % 2 == 0));
            }
            Timeline.ItemsSource = vms;
            EmptyHint.Visibility = vms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            _hasHighlight = false;
            for (int i = 0; i < vms.Count; i++) if (vms[i].IsHighlighted) { _hasHighlight = true; break; }

            int active = 0;
            for (int i = 0; i < vms.Count; i++) if (!vms[i].IsCompleted) active++;
            var cn = "日一二三四五六"[(int)now.DayOfWeek];
            string hint = vms.Count == 0
                ? (AppSettings.CurrentTimelineRange == AppSettings.RangeAll ? "暂无任务" : "无临期任务")
                : (active == 0 ? "均已完成" : $"{active} 项临期");
            SubTitle.Text = $"{now.Month}月{now.Day}日 周{cn} · {hint}";

            UpdateOutline(allTasks, now);
        }

        // ------------------------------------------------------------ 高亮呼吸（按时间自动 / 右键手动）

        private double _breathPhase;
        private static readonly double BreathMin = 0.62;   // 最低不透明度
        private bool _hasHighlight;                        // 当前有无需要呼吸的项，没有就让计时器空转退出

        private void TickBreath()
        {
            // 原生拖动/缩放期间不刷新透明度：分层窗口每次改透明度都要整窗重绘，会拖慢拖动
            if (_nativeMoving || _resizing || !IsVisible) return;

            var items = Timeline.ItemsSource as List<TaskVm>;
            if (items == null) return;

            if (!_hasHighlight)
            {
                // 没有任何高亮项时把残留的呼吸透明度复位（例如刚关闭手动高亮）
                foreach (var vm in items)
                {
                    var c = Timeline.ItemContainerGenerator.ContainerFromItem(vm) as FrameworkElement;
                    if (c != null && c.Opacity < 0.999) c.Opacity = 1.0;
                }
                return;
            }

            _breathPhase += 0.06 / 1.1;              // 周期 ~2.2s（1.1s 单程）
            if (_breathPhase >= 2) _breathPhase -= 2;
            // 0→1→0 的余弦曲线
            double wave = 0.5 * (1 - Math.Cos(Math.PI * _breathPhase));
            double opacity = BreathMin + (1 - BreathMin) * wave;

            foreach (var vm in items)
            {
                var container = Timeline.ItemContainerGenerator.ContainerFromItem(vm) as FrameworkElement;
                if (container == null) continue;
                double target = vm.IsHighlighted && !container.IsMouseOver ? opacity : 1.0;
                // 差值太小就不写，避免每 60ms 触发一次分层窗口重绘
                if (Math.Abs(container.Opacity - target) > 0.01) container.Opacity = target;
            }
        }

        // ------------------------------------------------------------ 贴边自动隐藏

        /// <summary>时间线树布局规范化：仅 0 左 / 1 中 / 2 右，其它值回退 0（左侧，默认）。</summary>
        private static int NormalizeTimelineLayout(int? v)
        {
            return v == 1 || v == 2 ? v.Value : 0;
        }

        /// <summary>三段式滑动开关点击：切到对应时间线布局（立即生效并保存）。</summary>
        private void TimelineLayout_Click(object sender, RoutedEventArgs e)
        {
            int layout = ReferenceEquals(sender, RbTimelineCenter) ? 1 : (ReferenceEquals(sender, RbTimelineRight) ? 2 : 0);
            SetTimelineLayout(layout, save: true);
        }

        private void SetTimelineLayout(int layout, bool save)
        {
            layout = NormalizeTimelineLayout(layout);
            bool changed = layout != _timelineLayout;
            _timelineLayout = layout;
            SyncTimelineLayoutUi(animate: changed);
            ApplyTimelineLayoutTemplate();
            if (changed && save)
            {
                SaveState();
                Refresh();
                Diag.Log($"timeline-layout={_timelineLayout}");
            }
        }

        /// <summary>同步三段式滑动开关的选中项与滑块位置。</summary>
        private void SyncTimelineLayoutUi(bool animate)
        {
            if (RbTimelineLeft == null) return;
            RbTimelineLeft.IsChecked = _timelineLayout == 0;
            RbTimelineCenter.IsChecked = _timelineLayout == 1;
            RbTimelineRight.IsChecked = _timelineLayout == 2;
            if (TimelineThumbOffset == null) return;
            double target = _timelineLayout * 22;
            if (!animate)
            {
                TimelineThumbOffset.BeginAnimation(TranslateTransform.XProperty, null);
                TimelineThumbOffset.X = target;
            }
            else
            {
                TimelineThumbOffset.BeginAnimation(TranslateTransform.XProperty,
                    new DoubleAnimation(target, TimeSpan.FromMilliseconds(150))
                    {
                        EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                    });
            }
        }

        private void ApplyTimelineLayoutTemplate()
        {
            if (Timeline == null) return;
            string key = _timelineLayout == 1 ? "TaskTemplateCenter" : (_timelineLayout == 2 ? "TaskTemplateRight" : "TaskTemplateLeft");
            Timeline.ItemTemplate = (DataTemplate)FindResource(key);
        }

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
            if (_maximized) { _edgeDocked = false; return; }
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
            // 停一会儿才拖得动」。双击切换最大化由 WM_NCLBUTTONDBLCLK 处理。
            if (IsModalBusy) { e.Handled = true; return; }
            if (_edgeHidden) { e.Handled = true; return; }          // 收起态不拖，鼠标靠近会自动弹出
            if (e.OriginalSource is DependencyObject src && IsInsideButton(src)) return;
            if (_hwnd == IntPtr.Zero) return;

            // 最大化状态下按住标题栏拖动：先还原成普通窗口，再以光标相对位置继续拖动
            if (_maximized)
            {
                RECT cur = default, restore = _restoreRectPx;
                if (TryGetWindowPx(out cur) && restore.Right > restore.Left)
                {
                    var (cx, cy) = GetCursorScreenPos();
                    int rw = restore.Right - restore.Left, rh = restore.Bottom - restore.Top;
                    double ratioX = cur.Right > cur.Left
                        ? Math.Max(0, Math.Min(1, (cx - cur.Left) / (double)(cur.Right - cur.Left)))
                        : 0.5;
                    var (vl, vt, vw, vh) = GetVirtualScreenPx();
                    int nl = (int)Math.Round(cx - ratioX * rw);
                    int nt = restore.Top;
                    nl = Math.Min(Math.Max(nl, vl), Math.Max(vl, vl + vw - rw));
                    nt = Math.Min(Math.Max(nt, vt), Math.Max(vt, vt + vh - rh));
                    RestoreFromMaximized();
                    if (TryGetWindowPx(out cur))
                    {
                        int w = cur.Right - cur.Left, h = cur.Bottom - cur.Top;
                        nl = Math.Min(Math.Max(nl, vl), Math.Max(vl, vl + vw - w));
                        SetWindowPxRect(nl, nt, w, h);
                    }
                }
                else
                {
                    RestoreFromMaximized();
                }
            }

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

        // ------------------------------------------------------------ 配置（数据库工作目录 / 日志目录）

        private void BtnSettings_Click(object sender, RoutedEventArgs e)
        {
            if (IsModalBusy) return;
            IsModalBusy = true;
            try
            {
                var dlg = new SettingsDialog { Owner = this };
                if (dlg.ShowDialog() == true)
                {
                    ApplySettings(dlg.DbDirValue, dlg.LogDirValue, dlg.OpacityPercentValue, dlg.ThemeValue,
                        dlg.FontFamilyValue, dlg.TitleFontFamilyValue, dlg.ContentFontFamilyValue,
                        dlg.ContentFontSizeValue, dlg.TitleFontSizeValue, dlg.SplitTypographyValue, dlg.TitleBoldValue,
                        dlg.TimelineRangeValue, dlg.TimelineCustomDaysValue);
                }
            }
            finally
            {
                IsModalBusy = false;
            }
        }

        /// <summary>
        /// 保存配置并立即生效：数据库目录变化时重建连接并重新同步；日志目录 Diag/崩溃日志每次写入时实时读取；
        /// 明暗风格、窗口透明度与字体字号立即应用到界面。
        /// </summary>
        private void ApplySettings(string dbDir, string logDir, double opacityPercent, string theme,
            string fontFamily, string titleFontFamily, string contentFontFamily,
            double contentFontSize, double titleFontSize, bool splitTypography, bool titleBold,
            string timelineRange, int timelineCustomDays)
        {
            var oldDbPath = AppSettings.CurrentDbPath;
            AppSettings.Save(dbDir, logDir, opacityPercent, theme,
                fontFamily, titleFontFamily, contentFontFamily, contentFontSize, titleFontSize, splitTypography, titleBold,
                timelineRange, timelineCustomDays);
            if (!string.Equals(oldDbPath, AppSettings.CurrentDbPath, StringComparison.OrdinalIgnoreCase))
            {
                _db = new SqliteStore(AppSettings.CurrentDbPath);
                _dbSyncChecked = false;
                _lastSyncSig = "";
            }
            RootBorder.Opacity = AppSettings.CurrentOpacityFactor;
            Typography.Apply();                              // 字体 / 字号 / 标题加粗
            ThemeManager.Apply(AppSettings.CurrentTheme);   // 触发 ThemeChanged → 重新取色刷新
            Diag.Log($"settings-changed db={AppSettings.CurrentDbPath} log={AppSettings.CurrentLogDir} opacity={AppSettings.CurrentOpacityPercent:0} theme={AppSettings.CurrentTheme} font={AppSettings.CurrentFontFamily} split={AppSettings.CurrentSplitTypography} titleSize={AppSettings.CurrentTitleFontSize:0.#} contentSize={AppSettings.CurrentContentFontSize:0.#} bold={AppSettings.CurrentTitleBold} range={AppSettings.CurrentTimelineRange} customDays={AppSettings.CurrentTimelineCustomDays}");
            Refresh();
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

        // ------------------------------------------------------------ 最小化 / 最大化 / 还原

        private void BtnMin_Click(object sender, RoutedEventArgs e)
        {
            try { WindowState = WindowState.Minimized; } catch { }
        }

        private void BtnMax_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

        private void ToggleMaximize()
        {
            if (_maximized) RestoreFromMaximized();
            else MaximizeWindow();
        }

        /// <summary>最大化到当前显示器工作区（不覆盖任务栏）：记住普通矩形，去掉外扩阴影与圆角。</summary>
        private void MaximizeWindow()
        {
            if (_maximized || _hwnd == IntPtr.Zero) return;
            if (!TryGetWindowPx(out var r)) return;
            if (!TryGetMonitorWorkRect(out var work)) return;
            if (_edgeHidden) ShowFromEdge();
            _edgeDocked = false;
            _restoreRectPx = r;
            _maximizedSidebarOpen = _sidebarOpen;
            _maximized = true;
            RootBorder.Margin = new Thickness(0);
            RootBorder.CornerRadius = new CornerRadius(0);
            MinWidth = DefaultMinWidth;
            SetWindowPxRect(work.Left, work.Top, work.Right - work.Left, work.Bottom - work.Top);
            UpdateMaxButton();
            SaveState();
            Diag.Log($"maximize rect=({work.Left},{work.Top},{work.Right - work.Left}x{work.Bottom - work.Top})");
        }

        /// <summary>还原到最大化前的窗口位置与大小；最大化期间若切换过侧边栏，还原后补齐对应宽度。</summary>
        private void RestoreFromMaximized()
        {
            if (!_maximized) return;
            _maximized = false;
            RootBorder.Margin = new Thickness(14);
            RootBorder.CornerRadius = new CornerRadius(14);
            if (_hwnd != IntPtr.Zero && _restoreRectPx.Right > _restoreRectPx.Left)
                SetWindowPxRect(_restoreRectPx);
            MinWidth = _sidebarOpen ? DefaultMinWidth + SidebarFullWidth : DefaultMinWidth;
            UpdateMaxButton();
            bool openNow = _sidebarOpen;
            if (openNow != _maximizedSidebarOpen)
            {
                if (openNow) { _sidebarExtraPx = 0; _sidebarShiftPx = 0; ExpandWindowForSidebar(); }
                else CollapseWindowForSidebar();
            }
            SaveState();
            Diag.Log($"restore rect=({_restoreRectPx.Left},{_restoreRectPx.Top},{_restoreRectPx.Right - _restoreRectPx.Left}x{_restoreRectPx.Bottom - _restoreRectPx.Top})");
        }

        private void UpdateMaxButton()
        {
            if (BtnMax == null) return;
            BtnMax.Content = _maximized ? "\uE923" : "\uE922";
            BtnMax.ToolTip = _maximized ? "向下还原（双击标题栏亦可切换）" : "最大化（双击标题栏亦可切换）";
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
            if (_maximized) { e.Handled = true; return; }   // 最大化时不可手动缩放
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

        // ------------------------------------------------------------ 左侧边栏：任务大纲 + 搜索

        /// <summary>窗口宽度变化时同步侧边栏宽度：常规保持 244；仅当窗口极窄时收缩，避免内容列被压没。</summary>
        private void RootBorder_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (SidebarPanel == null) return;
            SidebarPanel.Width = Math.Max(140, Math.Min(SidebarFullWidth, e.NewSize.Width - 170));
        }

        /// <summary>
        /// 展开侧边栏前加宽窗口：优先向右扩展（窗口左上角不动，标题栏 ☰ 按钮留在原处，
        /// 便于再次单击直接一键收起）；右侧空间不够再向左扩展，仍不够则取空间较大的一侧。
        /// </summary>
        private void ExpandWindowForSidebar()
        {
            if (_maximized) return;   // 最大化时窗口已铺满工作区，无需再借宽度
            _sidebarExtraPx = 0;
            _sidebarShiftPx = 0;
            MinWidth = DefaultMinWidth + SidebarFullWidth;
            if (_hwnd == IntPtr.Zero || !TryGetWindowPx(out var r)) return;

            double scale = DpiScale();
            int extraPx = (int)Math.Round(SidebarFullWidth * scale);
            int shiftPx = 0, addPx = extraPx;
            if (TryGetMonitorRect(out var mon))
            {
                int availLeft = Math.Max(0, r.Left - mon.Left);
                int availRight = Math.Max(0, mon.Right - r.Right);
                if (availRight >= extraPx) { shiftPx = 0; addPx = extraPx; }          // 优先右扩：按钮不动
                else if (availLeft >= extraPx) { shiftPx = extraPx; addPx = extraPx; } // 右侧不够才左扩
                else if (availRight >= availLeft) { shiftPx = 0; addPx = availRight; }
                else { shiftPx = availLeft; addPx = availLeft; }
            }
            if (addPx <= 0) return;
            _sidebarExtraPx = addPx;
            _sidebarShiftPx = shiftPx;
            SetWindowPxRect(r.Left - shiftPx, r.Top, r.Right - r.Left + addPx, r.Bottom - r.Top);
        }

        /// <summary>收起侧边栏后还原窗口宽度与位置（撤销展开时的加宽/左移）。</summary>
        private void CollapseWindowForSidebar()
        {
            if (_maximized) return;   // 最大化状态下收起侧边栏不改窗口尺寸，还原时统一处理
            int addPx = _sidebarExtraPx, shiftPx = _sidebarShiftPx;
            _sidebarExtraPx = 0;
            _sidebarShiftPx = 0;
            if (_hwnd != IntPtr.Zero && TryGetWindowPx(out var r) && addPx > 0)
            {
                int minPx = (int)Math.Ceiling(DefaultMinWidth * DpiScale());
                int w = Math.Max(minPx, (r.Right - r.Left) - addPx);
                SetWindowPxRect(r.Left + shiftPx, r.Top, w, r.Bottom - r.Top);
            }
            MinWidth = DefaultMinWidth;
        }

        private void UpdateSidebarButtonColor()
        {
            if (BtnSidebar == null) return;
            BtnSidebar.Foreground = _sidebarOpen ? (Brush)FindResource("AccentBrush") : (Brush)FindResource("TextDimBrush");
            BtnSidebar.Content = _sidebarOpen ? "\uE76B" : "\uE700";
            BtnSidebar.ToolTip = _sidebarOpen ? "收起任务大纲" : "展开任务大纲（搜索任务）";
        }

        private void BtnSidebar_Click(object sender, RoutedEventArgs e) => SetSidebarOpen(!_sidebarOpen);

        private void SetSidebarOpen(bool open)
        {
            if (_sidebarOpen == open) return;
            _sidebarOpen = open;
            if (open)
            {
                ExpandWindowForSidebar();
                SidebarPanel.Visibility = Visibility.Visible;
            }
            else
            {
                SidebarPanel.Visibility = Visibility.Collapsed;
                CollapseWindowForSidebar();
            }
            UpdateSidebarButtonColor();
            if (open)
            {
                HideOutlineNote();
                UpdateOutline(_allTasks, DateTime.Now);
                var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                };
                SidebarPanel.BeginAnimation(OpacityProperty, fade);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { OutlineSearch.Focus(); Keyboard.Focus(OutlineSearch); } catch { }
                }), DispatcherPriority.Input);
            }
            else
            {
                try { if (OutlineSearch.Text.Length > 0) OutlineSearch.Clear(); } catch { }
            }
        }

        private void OutlineSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (OutlineList == null) return;
            var q = OutlineSearch.Text ?? "";
            SearchPlaceholder.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            SearchClear.Visibility = q.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            UpdateOutline(_allTasks, DateTime.Now);
        }

        private void OutlineSearch_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (!string.IsNullOrEmpty(OutlineSearch.Text)) OutlineSearch.Clear();
                else SetSidebarOpen(false);
                e.Handled = true;
            }
        }

        private void OutlineSearchClear_Click(object sender, RoutedEventArgs e)
        {
            OutlineSearch.Clear();
            try { OutlineSearch.Focus(); } catch { }
        }

        /// <summary>按当前搜索词重建大纲列表（分组 + 任务）。</summary>
        private void UpdateOutline(List<TaskItem> allTasks, DateTime now)
        {
            _allTasks = allTasks ?? new List<TaskItem>();
            if (OutlineList == null) return;
            string q = (OutlineSearch?.Text ?? "").Trim();
            var items = OutlineBuilder.Build(_allTasks, q, _collapsedGroups, now, _taskStyles);
            OutlineList.ItemsSource = items;
            OutlineEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            OutlineEmpty.Text = q.Length > 0 ? "没有匹配的任务" : "看板里还没有任务";
            int matched = 0;
            for (int i = 0; i < items.Count; i++) if (!items[i].IsGroup) matched++;
            OutlineCount.Text = q.Length > 0 ? $"{matched}/{_allTasks.Count}" : _allTasks.Count.ToString();
            UpdateOutlineToggleAllButton();
        }

        /// <summary>点击分组标题：展开 / 收起该分组。</summary>
        private void OutlineGroup_Click(object sender, MouseButtonEventArgs e)
        {
            if (!(sender is FrameworkElement fe) || !(fe.DataContext is OutlineItem it) || !it.IsGroup) return;
            if (!string.IsNullOrEmpty(it.GroupKey))
            {
                if (!_collapsedGroups.Remove(it.GroupKey)) _collapsedGroups.Add(it.GroupKey);
                UpdateOutline(_allTasks, DateTime.Now);
            }
            e.Handled = true;
        }

        /// <summary>侧边栏大纲分类的一键展开 / 收起：全部收起时一键展开全部，否则一键收起全部。</summary>
        private void BtnOutlineToggleAll_Click(object sender, RoutedEventArgs e)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            if (_allTasks != null)
                foreach (var t in _allTasks) if (t != null) keys.Add(OutlineBuilder.NormalizeStatus(t.Status));
            if (keys.Count == 0) return;
            bool allCollapsed = true;
            foreach (var k in keys) if (!_collapsedGroups.Contains(k)) { allCollapsed = false; break; }
            if (allCollapsed) _collapsedGroups.Clear();
            else
            {
                _collapsedGroups.Clear();
                foreach (var k in keys) _collapsedGroups.Add(k);
            }
            UpdateOutline(_allTasks, DateTime.Now);
        }

        /// <summary>同步大纲「一键展开 / 收起全部分类」按钮的图标与提示。</summary>
        private void UpdateOutlineToggleAllButton()
        {
            if (BtnOutlineToggleAll == null) return;
            var keys = new HashSet<string>(StringComparer.Ordinal);
            if (_allTasks != null)
                foreach (var t in _allTasks) if (t != null) keys.Add(OutlineBuilder.NormalizeStatus(t.Status));
            bool allCollapsed = keys.Count > 0;
            foreach (var k in keys) if (!_collapsedGroups.Contains(k)) { allCollapsed = false; break; }
            bool searching = !string.IsNullOrWhiteSpace(OutlineSearch?.Text);
            BtnOutlineToggleAll.IsEnabled = !searching;
            BtnOutlineToggleAll.Opacity = searching ? 0.35 : 1.0;
            BtnOutlineToggleAll.Content = allCollapsed ? "\uE70D" : "\uE70E";
            BtnOutlineToggleAll.ToolTip = searching
                ? "搜索时命中分组保持展开，清空搜索后可一键收起"
                : (allCollapsed ? "展开全部分类" : "收起全部分类");
        }

        /// <summary>点击大纲任务：若在时间轴中则收起侧边栏并滚动到对应卡片；否则在侧边栏底部给出提示。</summary>
        private void OutlineTask_Click(object sender, MouseButtonEventArgs e)
        {
            if (!(sender is FrameworkElement fe) || !(fe.DataContext is OutlineItem it) || it.IsGroup) return;
            e.Handled = true;

            TaskVm target = null;
            var vms = Timeline.ItemsSource as List<TaskVm>;
            if (vms != null)
            {
                for (int i = 0; i < vms.Count; i++) if (vms[i].Id == it.Id) { target = vms[i]; break; }
            }
            if (target == null)
            {
                ShowOutlineNote($"{it.Id} 不在当前时间轴范围内（{it.Status}，范围：{AppSettings.CurrentTimelineRange}）");
                return;
            }
            SetSidebarOpen(false);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    Timeline.UpdateLayout();
                    if (Timeline.ItemContainerGenerator.ContainerFromItem(target) is FrameworkElement container)
                        container.BringIntoView();
                }
                catch { }
            }), DispatcherPriority.Background);
        }

        private void OutlineTask_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!(sender is FrameworkElement fe) || !(fe.DataContext is OutlineItem it) || it.IsGroup) return;
            var menu = BuildTaskMenu(it.Id, it.Desc, it.RawDesc, it.DueText, it.Status);
            menu.PlacementTarget = fe;
            menu.IsOpen = true;
            e.Handled = true;
        }

        private void ShowOutlineNote(string text)
        {
            if (OutlineNote == null) return;
            OutlineNote.Text = text;
            OutlineNote.Visibility = Visibility.Visible;
            _outlineNoteTimer.Stop();
            _outlineNoteTimer.Start();
        }

        private void HideOutlineNote()
        {
            if (_outlineNoteTimer != null) _outlineNoteTimer.Stop();
            if (OutlineNote != null) OutlineNote.Visibility = Visibility.Collapsed;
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
                    RememberUndo(vm.Id, old);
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
            var menu = BuildTaskMenu(vm.Id, vm.RawDesc, vm.RawDesc, vm.DueText, vm.IsCompleted ? "已完成" : "进行中");
            menu.PlacementTarget = fe;
            menu.IsOpen = true;
            e.Handled = true;
        }

        /// <summary>时间轴卡片与侧边栏大纲共用的右键菜单。</summary>
        private ContextMenu BuildTaskMenu(string id, string desc, string rawDesc, string dueText, string status)
        {
            var menu = new ContextMenu { Style = (Style)FindResource("DarkMenu") };
            if (status == "已完成")
            {
                // 已完成项：提供恢复入口（左键点击已置灰留痕，不直接弹确认框）
                menu.Items.Add(MakeItem("恢复为进行中", () =>
                {
                    SetStatusBoth(id, "进行中");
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
                            $"把「{id} {Shorten(desc)}」标记为已完成？", "确认完成");
                    }
                    finally { IsModalBusy = false; }
                    if (!ok) return;
                    var old = CurrentStatus(id);
                    if (SetStatusBoth(id, "已完成")) { RememberUndo(id, old); }
                }));
                menu.Items.Add(MakeItem("标记为已废弃…", () =>
                {
                    IsModalBusy = true;
                    bool ok;
                    try
                    {
                        ok = ConfirmDialog.Ask(new WindowInteropHelper(this).Handle,
                            $"把「{id} {Shorten(desc)}」标记为已废弃？", "确认废弃");
                    }
                    finally { IsModalBusy = false; }
                    if (!ok) return;
                    var old = CurrentStatus(id);
                    if (SetStatusBoth(id, "已废弃")) { RememberUndo(id, old); }
                }));
            }
            // 手动高亮：默认按时间自动（截止前 5 分钟），也可右键强制常亮或关闭
            var cur = StyleFor(id);
            var curColor = cur != null ? TaskStylePalette.NormalizeColor(cur.Color) : null;

            var hlMenu = new MenuItem { Header = "高亮提醒  ›", Style = (Style)FindResource("DarkMenuItem") };
            hlMenu.Items.Add(MakeChoice("按时间自动（截止前 5 分钟）", cur?.Highlight == null, () => SetTaskHighlight(id, null)));
            hlMenu.Items.Add(MakeChoice("手动高亮（常亮呼吸）", cur?.Highlight == true, () => SetTaskHighlight(id, true)));
            hlMenu.Items.Add(MakeChoice("关闭高亮", cur?.Highlight == false, () => SetTaskHighlight(id, false)));
            menu.Items.Add(hlMenu);

            // 颜色：设置后覆盖默认配色；「默认」表示不设置颜色、按剩余时间自动配色
            var colorMenu = new MenuItem { Header = "设置颜色  ›", Style = (Style)FindResource("DarkMenuItem") };
            colorMenu.Items.Add(MakeColorChoice("默认（按时间自动配色）", null, curColor == null, id));
            foreach (var c in TaskStylePalette.Colors)
                colorMenu.Items.Add(MakeColorChoice(c.Name, c.Hex, curColor == c.Hex, id));
            menu.Items.Add(colorMenu);

            menu.Items.Add(MakeItem("复制事项", () =>
            {
                try { Clipboard.SetText($"{id} {rawDesc}（截止 {dueText}）"); } catch { }
            }));
            menu.Items.Add(MakeItem("刷新", Refresh));
            menu.Items.Add(MakeItem("退出", Close));
            return menu;
        }

        private TaskStyle StyleFor(string id)
        {
            return !string.IsNullOrEmpty(id) && _taskStyles.TryGetValue(id, out var s) ? s : null;
        }

        private void SetTaskHighlight(string id, bool? mode)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (!_taskStyles.TryGetValue(id, out var s)) { s = new TaskStyle(); _taskStyles[id] = s; }
            s.Highlight = mode;
            NormalizeStyle(id, s);
            SaveTaskStyles();
            Refresh();
        }

        /// <summary>hex 为 null/空表示取消自定义颜色、恢复默认（按剩余时间）配色。</summary>
        private void SetTaskColor(string id, string hex)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (!_taskStyles.TryGetValue(id, out var s)) { s = new TaskStyle(); _taskStyles[id] = s; }
            s.Color = TaskStylePalette.NormalizeColor(hex);
            NormalizeStyle(id, s);
            SaveTaskStyles();
            Refresh();
        }

        private void NormalizeStyle(string id, TaskStyle s)
        {
            s.Color = TaskStylePalette.NormalizeColor(s.Color);
            if (s.IsEmpty) _taskStyles.Remove(id);
        }

        /// <summary>把任务外观覆盖写入 widget_state.json（保留状态文件中的其他字段）。</summary>
        private void SaveTaskStyles()
        {
            var copy = new Dictionary<string, TaskStyle>(StringComparer.Ordinal);
            foreach (var kv in _taskStyles)
            {
                if (kv.Value != null && !kv.Value.IsEmpty)
                    copy[kv.Key] = new TaskStyle { Color = kv.Value.Color, Highlight = kv.Value.Highlight };
            }
            _store.UpdateState(s => { s.TaskStyles = copy; });
        }

        /// <summary>带 ✓ 选中标记的菜单项（用于高亮三态与颜色选择）。</summary>
        private MenuItem MakeChoice(string text, bool selected, Action action)
        {
            return MakeChoiceCore(text, selected, null, action);
        }

        private MenuItem MakeColorChoice(string text, string hex, bool selected, string id)
        {
            var swatch = hex != null ? TaskStylePalette.BrushOf(hex) : null;
            return MakeChoiceCore(text, selected, swatch, () => SetTaskColor(id, hex));
        }

        private MenuItem MakeChoiceCore(string text, bool selected, Brush swatch, Action action)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(new TextBlock
            {
                Text = selected ? "✓" : "",
                Width = 14,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource("AccentBrush"),
            });
            if (swatch != null)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = "●",
                    FontSize = 9,
                    Margin = new Thickness(0, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = swatch,
                });
            }
            panel.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource("TextBrush"),
            });
            var mi = new MenuItem { Style = (Style)FindResource("DarkMenuItem"), Header = panel };
            mi.Click += (_, __) => action();
            return mi;
        }

        private MenuItem MakeItem(string header, Action action)
        {
            var mi = new MenuItem { Header = header, Style = (Style)FindResource("DarkMenuItem") };
            mi.Click += (_, __) => action();
            return mi;
        }

        // ------------------------------------------------------------ 撤销

        private void RememberUndo(string taskId, string oldStatus)
        {
            _undo = new UndoRecord { TaskId = taskId, OldStatus = oldStatus, At = DateTime.Now };
            UndoText.Text = $"已标记 {taskId} 为已完成 · 误点可恢复";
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
