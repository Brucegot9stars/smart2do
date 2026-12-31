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

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);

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
        private string _activeKind = TaskKind.Task;   // 当前时间轴标签页（任务 / 备忘 …）
        private bool _fusionView;              // 多轴融合查看（默认关闭）
        private bool _initializingUi;          // 启动恢复状态期间抑制标签页 / 开关事件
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

        // 番茄钟专注（全局同一时间仅一个任务计时）：当前会话 + 顶部状态栏计时器
        private FocusController _focus;
        private DispatcherTimer _focusTimer;
        private bool _closing;
        // 最小化前窗口状态（还原时用）
        private WindowState _stateBeforeMinimize = WindowState.Normal;
        // 最小化后显示的悬浮计时图标（任务代号 + 计时面板 + 继续/暂停、重置、停止 图标按钮；靠边隐藏跟随「贴边隐藏」配置）
        private FocusDockWindow _dockIcon;
        private bool _dockIconEnabled = true;   // 最小化悬浮图标开关（默认开启，随 widget_state.json 持久化）

        // 最后完成的任务（卡片上叠加斜向红章印显示耗费番茄数）：随 widget_state.json 持久化
        private string _lastCompletedTaskId;
        private double _lastCompletedPomodoro;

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

            // 番茄钟控制器：状态回调写看板/库并刷新；状态变化时持久化会话并更新顶部状态栏
            _focus = new FocusController
            {
                Db = _db,
                ApplyStatus = (id, status) => SetStatusBoth(id, status),
                StrictPomodoro = AppSettings.CurrentStrictPomodoro,
            };
            _focus.Changed += () =>
            {
                PersistFocusState();
                UpdateFocusBar();
            };
            _focusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _focusTimer.Tick += (_, __) => UpdateFocusTimerText();

            // 记录最小化前的窗口状态，供还原时恢复为普通 / 最大化；
            // 并用同一套逻辑切换「顶部中央番茄钟栏」与「最小化悬浮计时图标」，保证只显示一处且计时连续
            StateChanged += (_, __) =>
            {
                if (WindowState != WindowState.Minimized) _stateBeforeMinimize = WindowState;
                UpdateFocusBar();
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

            // 迁移旧数据编码：早期版本备忘条目也写 T 编码，启动时统一改成本类型前缀（备忘 M 开头）
            try
            {
                int migratedIds = _store.NormalizeLegacyIds();
                if (migratedIds > 0) Diag.Log($"legacy-id-migrated count={migratedIds}");
            }
            catch { }

            // 默认置顶：状态文件缺省或首次启动时钉住；之后以用户切换结果为准
            _pinned = st.Pinned ?? true;
            ApplyPinState(save: false);

            // 位置/尺寸统一按物理像素恢复并夹回虚拟桌面，避免跨屏/缩放时坐标口径不一致
            RestoreWindowRect(st);

            _initializingUi = true;

            // 显示已完成开关：默认开启（已完成项置灰保留）；关闭后隐藏
            _showDone = st.ShowDone ?? true;
            ChkShowDone.IsChecked = _showDone;

            // 时间轴分类标签页（默认任务类）与多轴融合查看开关（默认关闭）
            _activeKind = TaskKind.Normalize(st.TimelineKind);
            _fusionView = st.FusionView ?? false;
            ChkFusion.IsChecked = _fusionView;
            BuildKindTabs();

            // 最小化悬浮计时图标开关：默认开启（缺省/旧状态文件无该字段时视为开启）
            _dockIconEnabled = FocusDockLayout.IsDockEnabled(st.DockIcon);
            ChkDockIcon.IsChecked = _dockIconEnabled;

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

            // 恢复上次未结束的番茄钟会话（挂起态保持冻结；运行态继续累计）
            _focus.Restore(st.ActiveFocus, DateTime.Now);
            UpdateFocusBar();

            // 最后完成的任务（红章印显示耗费番茄数）
            _lastCompletedTaskId = st.LastCompletedTaskId;
            _lastCompletedPomodoro = st.LastCompletedPomodoro ?? 0;

            // 应用窗口透明度（设置项，40%–100%）
            RootBorder.Opacity = AppSettings.CurrentOpacityFactor;

            // 同步标题栏明暗滑动开关到当前生效主题
            SyncQuickThemeSwitch();

            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            BeginAnimation(OpacityProperty, fade);

            _initializingUi = false;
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
            _closing = true;
            // 退出时若仍在计时，自动按「暂停」结算计时段并转挂起，避免下次启动时长失真
            try
            {
                if (_focus != null && _focus.Phase == FocusPhase.Running)
                    _focus.Pause(DateTime.Now);
            }
            catch { }
            _focusTimer?.Stop();
            try { _dockIcon?.Close(); } catch { }
            _dockIcon = null;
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
                s.DockIcon = _dockIconEnabled;
                s.ShowDone = _showDone;
                s.TimelineLayout = _timelineLayout;
                s.TimelineKind = _activeKind;
                s.FusionView = _fusionView;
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
            return all.Where(t => TaskKind.Normalize(t.Kind) != TaskKind.Task || TaskStatus.IsVisible(t.Status))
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
            var inRange = SelectVisibleTasks(allTasks);

            // 二次核对：如果同步/读取时发现库状态与 Markdown 不一致（例如上一次同步因临时锁失败），以 Markdown 为准再同步一次
            if (UseSqlite() && _db.LastError == null && NeedsMdWinsResync(allTasks))
            {
                _lastSyncSig = "";
                SyncBoardToDb();
                if (UseSqlite() && _db.LastError == null)
                {
                    allTasks = ReadAllTasks(now);
                    inRange = SelectVisibleTasks(allTasks);
                }
            }
            // 分类标签页 / 多轴融合：融合查看开启时合并全部类型；否则只显示当前标签页对应类型的时间轴
            var tasks = _fusionView
                ? new List<TaskItem>(inRange)
                : inRange.Where(t => TaskKind.Normalize(t.Kind) == _activeKind).ToList();
            // 显示已完成开关仅作用于任务类（备忘类没有状态）
            if (!_showDone) tasks = tasks.Where(t => TaskKind.Normalize(t.Kind) != TaskKind.Task || t.Status != "已完成").ToList();
            var vms = new List<TaskVm>();
            string focusId = _focus != null ? _focus.CurrentTaskId : null;
            bool focusPaused = _focus != null && _focus.Phase == FocusPhase.Suspended;
            for (int i = 0; i < tasks.Count; i++)
            {
                vms.Add(TaskVm.From(tasks[i], i == 0, i == tasks.Count - 1, StyleFor(tasks[i].Id),
                    _timelineLayout, i % 2 == 0, focusId, focusPaused, _lastCompletedTaskId, _lastCompletedPomodoro,
                    AppSettings.CurrentHideEmptyTaskFields, _fusionView));
            }
            Timeline.ItemsSource = vms;
            EmptyHint.Visibility = vms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyHint.Text = _fusionView
                ? "当前时间范围没有到期的任务或备忘"
                : (_activeKind == TaskKind.Memo ? "当前时间范围没有到期的备忘" : "当前时间范围没有到期任务");

            _hasHighlight = false;
            for (int i = 0; i < vms.Count; i++) if (vms[i].IsHighlighted) { _hasHighlight = true; break; }

            int active = 0;
            for (int i = 0; i < vms.Count; i++) if (vms[i].IsTask && !vms[i].IsCompleted) active++;
            var cn = "日一二三四五六"[(int)now.DayOfWeek];
            string kindWord = _fusionView ? "项" : (TaskKind.Label(_activeKind) + "项");
            string hint;
            if (_fusionView)
                hint = vms.Count == 0 ? (AppSettings.CurrentTimelineRange == AppSettings.RangeAll ? "暂无任务或备忘" : "无临期任务或备忘")
                    : (active == 0 ? "无待办任务" : $"{active} 项待办");
            else if (_activeKind == TaskKind.Memo)
                hint = vms.Count == 0 ? (AppSettings.CurrentTimelineRange == AppSettings.RangeAll ? "暂无备忘" : "无临期备忘") : $"{vms.Count} 项备忘";
            else
                hint = vms.Count == 0 ? (AppSettings.CurrentTimelineRange == AppSettings.RangeAll ? "暂无任务" : "无临期任务")
                    : (active == 0 ? "均已完成" : $"{active} 项临期");
            SubTitle.Text = $"{now.Month}月{now.Day}日 周{cn} · {hint}";

            UpdateKindTabs(inRange);
            UpdateOutline(allTasks, now);
            UpdateFocusBar();
        }

        // ------------------------------------------------------------ 时间轴分类标签页 / 多轴融合

        /// <summary>按注册表动态生成时间轴分类标签页（任务 / 备忘 …），后续新增类型自动出现。</summary>
        private void BuildKindTabs()
        {
            if (TimelineTabs == null) return;
            TimelineTabs.Children.Clear();
            foreach (var def in TaskKind.All)
            {
                var rb = new RadioButton
                {
                    Style = (Style)FindResource("KindTab"),
                    Content = def.Label,
                    GroupName = "TimelineKind",
                    Tag = def.Key,
                    IsChecked = def.Key == _activeKind,
                    ToolTip = def.Label + "时间轴：" + def.Description,
                };
                rb.Checked += KindTab_Checked;
                TimelineTabs.Children.Add(rb);
            }
        }

        private void KindTab_Checked(object sender, RoutedEventArgs e)
        {
            if (_initializingUi) return;
            if (_fusionView) return;
            if (!(sender is FrameworkElement fe) || !(fe.Tag is string key)) return;
            key = TaskKind.Normalize(key);
            if (key == _activeKind) return;
            _activeKind = key;
            SaveState();
            Refresh();
        }

        private void ChkFusion_Changed(object sender, RoutedEventArgs e)
        {
            if (_initializingUi) return;
            bool on = ChkFusion.IsChecked == true;
            if (on == _fusionView) return;
            _fusionView = on;
            SaveState();
            Refresh();
        }

        /// <summary>同步标签页文案（含当前范围内各分类数量）、选中态与启用状态（融合查看时标签页置灰）。</summary>
        private void UpdateKindTabs(List<TaskItem> inRange)
        {
            if (TimelineTabs == null) return;
            foreach (var obj in TimelineTabs.Children)
            {
                if (!(obj is RadioButton rb) || !(rb.Tag is string key)) continue;
                var def = TaskKind.Get(key);
                int cnt = 0;
                if (inRange != null)
                {
                    for (int i = 0; i < inRange.Count; i++)
                    {
                        var t = inRange[i];
                        if (TaskKind.Normalize(t.Kind) != key) continue;
                        if (!_showDone && def.IsTask && t.Status == TaskStatus.Completed) continue;
                        cnt++;
                    }
                }
                rb.Content = cnt > 0 ? $"{def.Label} {cnt}" : def.Label;
                rb.IsChecked = key == _activeKind;
                rb.IsEnabled = !_fusionView;
            }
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
            // 最小化悬浮图标是否靠边吸附 / 靠边隐藏跟随主界面的「贴边隐藏」配置
            _dockIcon?.SetEdgeHideEnabled(on);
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

        /// <summary>最小化悬浮计时图标开关：默认开启；关闭后最小化时不再显示悬浮图标（顶部中央栏不受影响）。</summary>
        private void ChkDockIcon_Changed(object sender, RoutedEventArgs e)
        {
            bool on = ChkDockIcon.IsChecked == true;
            if (on == _dockIconEnabled) return;
            _dockIconEnabled = on;
            SaveState();
            UpdateFocusBar();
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
            if (WindowState == WindowState.Minimized) return;   // 最小化时主窗口已隐藏，不做热区/收起判定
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
                        dlg.TimelineRangeValue, dlg.TimelineCustomDaysValue, dlg.StrictPomodoroValue);
                }
            }
            finally
            {
                IsModalBusy = false;
            }
        }

        /// <summary>
        /// 保存配置并立即生效：数据库目录变化时重建连接并重新同步；日志目录 Diag/崩溃日志每次写入时实时读取；
        /// 明暗风格、窗口透明度与字体字号立即应用到界面；番茄钟严厉模式立即作用于后续计时段的番茄数结算。
        /// </summary>
        private void ApplySettings(string dbDir, string logDir, double opacityPercent, string theme,
            string fontFamily, string titleFontFamily, string contentFontFamily,
            double contentFontSize, double titleFontSize, bool splitTypography, bool titleBold,
            string timelineRange, int timelineCustomDays, bool strictPomodoro)
        {
            var oldDbPath = AppSettings.CurrentDbPath;
            AppSettings.Save(dbDir, logDir, opacityPercent, theme,
                fontFamily, titleFontFamily, contentFontFamily, contentFontSize, titleFontSize, splitTypography, titleBold,
                timelineRange, timelineCustomDays, strictPomodoro, AppSettings.CurrentHideEmptyTaskFields);
            if (!string.Equals(oldDbPath, AppSettings.CurrentDbPath, StringComparison.OrdinalIgnoreCase))
            {
                _db = new SqliteStore(AppSettings.CurrentDbPath);
                if (_focus != null) _focus.Db = _db;
                _dbSyncChecked = false;
                _lastSyncSig = "";
            }
            if (_focus != null) _focus.StrictPomodoro = AppSettings.CurrentStrictPomodoro;
            RootBorder.Opacity = AppSettings.CurrentOpacityFactor;
            Typography.Apply();                              // 字体 / 字号 / 标题加粗
            ThemeManager.Apply(AppSettings.CurrentTheme);   // 触发 ThemeChanged → 重新取色刷新
            Diag.Log($"settings-changed db={AppSettings.CurrentDbPath} log={AppSettings.CurrentLogDir} opacity={AppSettings.CurrentOpacityPercent:0} theme={AppSettings.CurrentTheme} font={AppSettings.CurrentFontFamily} split={AppSettings.CurrentSplitTypography} titleSize={AppSettings.CurrentTitleFontSize:0.#} contentSize={AppSettings.CurrentContentFontSize:0.#} bold={AppSettings.CurrentTitleBold} range={AppSettings.CurrentTimelineRange} customDays={AppSettings.CurrentTimelineCustomDays} strictPomodoro={AppSettings.CurrentStrictPomodoro}");
            Refresh();
        }

        private void BtnAdd_Click(object sender, RoutedEventArgs e)
        {
            if (IsModalBusy) return;
            IsModalBusy = true;
            try
            {
                // 添加对话框默认选中当前标签页的分类（标题相应显示「添加任务 / 添加备忘」）
                var dlg = new AddTaskDialog(defaultKind: _fusionView ? TaskKind.Task : _activeKind) { Owner = this };
                var ok = dlg.ShowDialog();
                if (ok == true && dlg.Value != null)
                {
                    var v = dlg.Value;
                    string kind = TaskKind.Normalize(v.Kind);
                    var newId = _store.AddTask(v.Matter, v.Time, v.Place, v.People, v.Task, v.Note, v.Other,
                                               DefaultOwner(), v.Due, kind);
                    if (newId != null)
                    {
                        // 新增后切到对应类型的时间轴标签页（融合查看时无需切换），确保新条目可见
                        if (!_fusionView && _activeKind != kind)
                        {
                            _activeKind = kind;
                            SaveState();
                        }
                        SyncAfterBoardWrite();   // 同步写入 SQLite
                        Refresh();
                        Diag.Log($"task-added id={newId} kind={kind}");
                    }
                }
            }
            finally
            {
                IsModalBusy = false;
            }
        }

        /// <summary>
        /// 编辑已添加的任务：复用「添加任务」对话框（预填现有六段内容 + 截止时间，标题/按钮改为编辑/保存），
        /// 确认后按任务 ID 回写看板对应行（保留 ID、责任人、提出日期与状态不变），再同步 SQLite 并刷新界面。
        /// </summary>
        private void EditTask(string id)
        {
            if (IsModalBusy || string.IsNullOrEmpty(id)) return;
            TaskItem item = null;
            try
            {
                item = _store.ReadBoardTasks().FirstOrDefault(x => x.Id == id)
                       ?? _allTasks.FirstOrDefault(x => x.Id == id);
            }
            catch { }
            if (item == null) return;

            IsModalBusy = true;
            try
            {
                var dlg = new AddTaskDialog(item) { Owner = this };
                if (dlg.ShowDialog() != true || dlg.Value == null) return;
                var v = dlg.Value;
                string oldKind = TaskKind.Normalize(item.Kind);
                string newKind = TaskKind.Normalize(v.Kind);
                string ownerOverride = null;
                string focusId = _focus != null ? _focus.CurrentTaskId : null;
                bool focusing = _focus != null && _focus.IsActive && focusId == id;

                if (newKind != oldKind)
                {
                    // 修改类型 → 转表：先分析不兼容条目（状态 / 责任人 / 番茄计时 / 截止时间）
                    DateTime.TryParse(v.Due, out var editedDue);
                    var analysis = new TaskItem
                    {
                        Id = id, Kind = oldKind,
                        Desc = v.Matter, Time = v.Time, Place = v.Place, People = v.People, Task = v.Task,
                        Note = v.Note, Other = v.Other, DueText = v.Due,
                        Due = editedDue == default(DateTime) ? (DateTime?)null : editedDue,
                        Owner = item.Owner, Status = item.Status,
                    };
                    var incompat = TaskKindConversion.Analyze(analysis, newKind, focusing);
                    if (incompat.Count > 0)
                    {
                        // 不兼容的条目：弹出编辑框（目标类型）修改后确认转换；取消则放弃整个修改
                        string fromLabel = TaskKind.Label(oldKind);
                        string toLabel = TaskKind.Label(newKind);
                        string notice = $"将把 {id} 从「{fromLabel}」表转到「{toLabel}」表，并改用{toLabel}编码（{TaskKind.PrefixOf(newKind)} 开头）。\n" + TaskKindConversion.Describe(incompat);
                        var conv = new AddTaskDialog(analysis, notice, newKind,
                            $"转换为「{toLabel}」 — 修改不兼容条目", "确认转换") { Owner = this };
                        if (conv.ShowDialog() != true || conv.Value == null)
                        {
                            Diag.Log($"task-convert-cancelled id={id} from={oldKind} to={newKind}");
                            return;
                        }
                        v = conv.Value;
                        newKind = TaskKind.Normalize(v.Kind);
                    }

                    if (focusing && newKind == TaskKind.Memo)
                    {
                        // 任务转备忘：自动结束该任务的番茄计时（按重置结算并回到未开始）
                        try { _focus.Reset(false, DateTime.Now); } catch { }
                        bool stillFocus = _focus != null && _focus.CurrentTaskId == id && _focus.IsActive;
                        Diag.Log($"task-convert-focus-reset id={id} active={stillFocus}");
                    }
                    if (newKind == TaskKind.Task && string.IsNullOrWhiteSpace(item.Owner))
                        ownerOverride = DefaultOwner();
                }

                // 转表时会改用目标类型编码（任务 T / 备忘 M），返回最终编码；失败返回 null
                string savedId = _store.UpdateTask(id, v.Matter, v.Time, v.Place, v.People, v.Task, v.Note, v.Other,
                    v.Due, newKind, ownerOverride);
                if (savedId == null) return;
                if (newKind != oldKind)
                {
                    // 转表后切到目标类型的标签页，便于立刻看到迁移结果（融合查看时无需切换）
                    if (!_fusionView && _activeKind != newKind)
                    {
                        _activeKind = newKind;
                        SaveState();
                    }
                    Diag.Log($"task-kind-changed id={id} newId={savedId} from={oldKind} to={newKind} owner={ownerOverride ?? item.Owner}");
                }
                // 正在番茄钟计时的任务改了事项：同步会话里的任务标题，避免耗时记录仍显示旧标题
                if (_focus != null && _focus.CurrentTaskId == id && _focus.State != null)
                {
                    _focus.State.TaskTitle = (v.Matter ?? "").Replace("\n", " ").Trim();
                    PersistFocusState();
                }
                SyncAfterBoardWrite();
                Refresh();
                Diag.Log($"task-edited id={savedId}");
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

        private void BtnMin_Click(object sender, RoutedEventArgs e) => MinimizeMainWindow();

        /// <summary>
        /// 最小化主窗口：先退出贴边收起/临时置顶，再交给系统原生最小化——
        /// 主内容立即隐藏、不占任何屏幕区域、不遮挡其他窗口；任务栏按钮保留为恢复入口。
        /// </summary>
        private void MinimizeMainWindow()
        {
            if (_edgeHidden) ShowFromEdge();
            _edgeDocked = false;
            _edgeArmed = false;
            _edgeSide = EdgeSide.None;
            _cursorLeftAt = DateTime.MinValue;
            ClearTopmostBoost();
            try { WindowState = WindowState.Minimized; } catch { }
            UpdateFocusBar();
        }

        /// <summary>
        /// 从最小化恢复窗口：还原最小化前的状态（普通/最大化），
        /// 按用户的置顶设置恢复层级并把焦点交回主窗口，避免恢复后被别的窗口盖住或一直压着别人。
        /// </summary>
        private void RestoreMainWindow()
        {
            try
            {
                // 先收起最小化时的悬浮计时图标，恢复后只保留窗口顶部中央的番茄钟栏
                HideFocusDock();
                var target = _stateBeforeMinimize == WindowState.Maximized
                    ? WindowState.Maximized
                    : WindowState.Normal;
                if (WindowState == WindowState.Minimized) WindowState = target;
                if (!IsVisible) Show();
                Topmost = _pinned;
                UpdateFocusBar();
                BringToFront();
                // 状态切换后系统可能稍后才完成激活，下一轮输入优先级再兜底一次焦点
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { if (!_closing && WindowState != WindowState.Minimized) BringToFront(); } catch { }
                }), DispatcherPriority.Input);
            }
            catch (Exception ex)
            {
                Diag.Log("restore-main-error: " + ex.Message);
            }
        }

        /// <summary>
        /// 把主窗口提到最前并抢回焦点：
        /// - 已置顶（_pinned）：重申 HWND_TOPMOST；
        /// - 未置顶：临时 TOPMOST 再降回 NOTOPMOST，只把窗口抬到普通窗口最上层，不长期遮挡其他窗口；
        /// - Activate/Focus 后再用 SetForegroundWindow 兜底，突破前台锁。
        /// </summary>
        private void BringToFront()
        {
            if (_hwnd == IntPtr.Zero) return;
            if (_pinned)
            {
                SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
            }
            else
            {
                SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
                SetWindowPos(_hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
            }
            try { Activate(); } catch { }
            try { Focus(); } catch { }
            ForceForeground(_hwnd);
        }

        /// <summary>强制把窗口设为前台（前台锁生效时临时挂接当前前台线程的输入队列）。</summary>
        private static void ForceForeground(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero || GetForegroundWindow() == hwnd) return;
                uint fgThread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
                uint curThread = GetCurrentThreadId();
                bool attached = fgThread != 0 && fgThread != curThread && AttachThreadInput(curThread, fgThread, true);
                try
                {
                    BringWindowToTop(hwnd);
                    SetForegroundWindow(hwnd);
                }
                finally
                {
                    if (attached) AttachThreadInput(curThread, fgThread, false);
                }
            }
            catch { }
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

        // ------------------------------------------------------------ 左侧边栏：大纲 + 搜索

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
            BtnSidebar.ToolTip = _sidebarOpen ? "收起大纲" : "展开大纲（搜索条目）";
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
                foreach (var t in _allTasks) if (t != null) keys.Add(OutlineBuilder.GroupKeyOf(t));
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
                foreach (var t in _allTasks) if (t != null) keys.Add(OutlineBuilder.GroupKeyOf(t));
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

            // 侧边栏大纲双击任务项：打开编辑任务对话框（单击仍为滚动定位）
            if (e.ClickCount == 2)
            {
                Dispatcher.BeginInvoke(new Action(() => EditTask(it.Id)), DispatcherPriority.Input);
                return;
            }

            TaskVm target = null;
            var vms = Timeline.ItemsSource as List<TaskVm>;
            if (vms != null)
            {
                for (int i = 0; i < vms.Count; i++) if (vms[i].Id == it.Id) { target = vms[i]; break; }
            }
            if (target == null)
            {
                bool otherKind = !_fusionView && TaskKind.Normalize(it.Kind) != _activeKind;
                ShowOutlineNote(otherKind
                    ? $"{it.Id} 属于「{TaskKind.Label(it.Kind)}」时间轴，请切换到「{TaskKind.Label(it.Kind)}」标签页查看"
                    : $"{it.Id} 不在当前时间轴范围内（{(TaskKind.IsTask(it.Kind) ? it.Status : "备忘")}，范围：{AppSettings.CurrentTimelineRange}）");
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
            var menu = BuildTaskMenu(it.Id, it.Desc, it.RawDesc, it.DueText, it.Status, it.Kind);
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
            // 点击卡片内的番茄小图标等按钮时保持按钮自身行为，不抢焦点、不改变任务项焦点
            if (e.OriginalSource is DependencyObject src && IsInsideButton(src)) { e.Handled = true; return; }
            if (sender is FrameworkElement fe && fe.DataContext is TaskVm vm)
            {
                // 普通单击：仅让被点击的任务项获得键盘焦点。
                // 不弹「确认已完成」对话框，不改变任务状态，不写看板/数据库，也不触发保存同步等任何业务副作用；
                // 任务状态变更只发生在番茄钟停止（完成）或右键菜单操作。
                try
                {
                    if (!fe.Focusable) fe.Focusable = true;
                    if (!fe.Focus()) Keyboard.Focus(fe);
                }
                catch { /* 聚焦失败不影响主流程 */ }
                e.Handled = true;
                // 双击任务卡片：打开编辑任务对话框
                if (e.ClickCount == 2)
                    Dispatcher.BeginInvoke(new Action(() => EditTask(vm.Id)), DispatcherPriority.Input);
            }
        }

        private bool IsModalBusy;

        private string CurrentStatus(string id)
        {
            var t = _store.ReadBoardTasks().FirstOrDefault(x => x.Id == id);
            return t?.Status ?? TaskStatus.NotStarted;
        }

        /// <summary>改状态：先同步番茄钟会话（若改的是当前计时任务），再写 Markdown 看板与 SQLite，最后刷新界面。</summary>
        private bool SetStatusBoth(string id, string status)
        {
            status = TaskStatus.Normalize(status);
            if (_focus != null && !_focus.ApplyingStatus && _focus.CurrentTaskId == id)
                _focus.OnStatusChangedExternally(id, status, DateTime.Now);
            bool mdOk = _store.SetStatus(id, status);
            if (mdOk) SyncAfterBoardWrite();
            // 任务完成：记录该任务的耗费番茄数（有效工时 / 25min，两位小数），供时间统计与卡片红章印使用
            if (mdOk && status == TaskStatus.Completed) RecordTaskCompletion(id);
            if (!_closing) Refresh();
            return mdOk;
        }

        /// <summary>
        /// 记录“最后完成的任务”及其耗费番茄数：
        /// 从 focus_sessions 汇总该任务有效专注时长折算番茄数（每 25min 一个，保留两位小数），
        /// 写入 widget_state.json（LastCompletedTaskId / LastCompletedPomodoro / LastCompletedAt），
        /// 界面据此在最后完成的任务卡片上叠加斜向红章印。
        /// </summary>
        private void RecordTaskCompletion(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            double pomodoro = 0;
            try
            {
                if (UseSqlite()) pomodoro = _db.TaskPomodoroCount(id);
            }
            catch { /* 统计失败不影响任务完成 */ }
            _lastCompletedTaskId = id;
            _lastCompletedPomodoro = pomodoro;
            try
            {
                _store.UpdateState(s =>
                {
                    s.LastCompletedTaskId = id;
                    s.LastCompletedPomodoro = pomodoro;
                    s.LastCompletedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                });
            }
            catch { }
            Diag.Log($"task-completed id={id} pomodoro={PomodoroMath.Format(pomodoro)}");
        }

        private static string Shorten(string s)
        {
            s = (s ?? "").Replace("\n", " ").Trim();
            return s.Length <= 16 ? s : s.Substring(0, 16) + "…";
        }

        private void Item_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!(sender is FrameworkElement fe) || !(fe.DataContext is TaskVm vm)) return;
            var menu = BuildTaskMenu(vm.Id, vm.RawDesc, vm.RawDesc, vm.DueText, vm.Status, vm.Kind);
            menu.PlacementTarget = fe;
            menu.IsOpen = true;
            e.Handled = true;
        }

        /// <summary>时间轴卡片与侧边栏大纲共用的右键菜单（备忘类没有状态与番茄计时入口）。</summary>
        private ContextMenu BuildTaskMenu(string id, string desc, string rawDesc, string dueText, string status, string kind = null)
        {
            var menu = new ContextMenu { Style = (Style)FindResource("DarkMenu") };
            kind = TaskKind.Normalize(kind);
            bool isTask = TaskKind.IsTask(kind);
            string kindLabel = TaskKind.Label(kind);
            if (isTask) status = TaskStatus.Normalize(status);
            bool currentRunning = isTask && _focus != null && _focus.CurrentTaskId == id && _focus.Phase == FocusPhase.Running;
            bool currentSuspended = isTask && _focus != null && _focus.CurrentTaskId == id && _focus.Phase == FocusPhase.Suspended;

            // 编辑入口：右键菜单 + 双击卡片/大纲条目（可在编辑框里修改类型触发转表）
            menu.Items.Add(MakeItem($"编辑{kindLabel}…", () => EditTask(id)));

            if (isTask)
            {
                // 番茄钟入口：Start With Tomato（当前任务进行中时置灰展示状态）；备忘类不参与番茄计时
                if (currentRunning)
                {
                    var runningItem = MakeItem("番茄专注中…", () => { });
                    runningItem.IsEnabled = false;
                    menu.Items.Add(runningItem);
                }
                else
                {
                    menu.Items.Add(MakeItem(currentSuspended ? "继续番茄专注（Start With Tomato）" : "开始番茄专注（Start With Tomato）",
                        () => StartTomato(id, desc)));
                }
            }

            if (!isTask)
            {
                // 备忘类不是任务：没有任务状态操作，直接进入高亮 / 颜色 / 复制等通用菜单
            }
            else if (status == TaskStatus.Completed)
            {
                // 已完成项：提供恢复入口（左键单击仅聚焦任务项，不改变状态）
                menu.Items.Add(MakeItem("恢复为进行中", () =>
                {
                    var old = CurrentStatus(id);
                    if (SetStatusBoth(id, TaskStatus.InProgress)) RememberUndo(id, old, TaskStatus.InProgress);
                }));
            }
            else
            {
                if (status != TaskStatus.InProgress)
                    menu.Items.Add(MakeItem("标记为进行中", () =>
                    {
                        var old = CurrentStatus(id);
                        if (SetStatusBoth(id, TaskStatus.InProgress)) RememberUndo(id, old, TaskStatus.InProgress);
                    }));
                if (status != TaskStatus.Suspended)
                    menu.Items.Add(MakeItem("标记为挂起", () =>
                    {
                        var old = CurrentStatus(id);
                        if (SetStatusBoth(id, TaskStatus.Suspended)) RememberUndo(id, old, TaskStatus.Suspended);
                    }));
                if (status != TaskStatus.NotStarted)
                    menu.Items.Add(MakeItem("标记为未开始", () =>
                    {
                        var old = CurrentStatus(id);
                        if (SetStatusBoth(id, TaskStatus.NotStarted)) RememberUndo(id, old, TaskStatus.NotStarted);
                    }));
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
                    if (SetStatusBoth(id, TaskStatus.Completed)) { RememberUndo(id, old); }
                }));
                menu.Items.Add(MakeItem("标记为取消…", () =>
                {
                    IsModalBusy = true;
                    bool ok;
                    try
                    {
                        ok = ConfirmDialog.Ask(new WindowInteropHelper(this).Handle,
                            $"把「{id} {Shorten(desc)}」标记为取消？", "确认取消");
                    }
                    finally { IsModalBusy = false; }
                    if (!ok) return;
                    var old = CurrentStatus(id);
                    if (SetStatusBoth(id, TaskStatus.Cancelled)) { RememberUndo(id, old, TaskStatus.Cancelled); }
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

        // ------------------------------------------------------------ 番茄钟专注（Start With Tomato）

        /// <summary>Start With Tomato：开始（或继续）指定任务的番茄专注；自动挂起上一个进行中任务。</summary>
        private void StartTomato(string id, string desc)
        {
            if (string.IsNullOrEmpty(id) || IsModalBusy) return;
            // 仅任务类可触发番茄计时（备忘类仅记录、不参与专注计时）
            var task = _allTasks.FirstOrDefault(x => x.Id == id);
            if (task != null && !TaskKind.IsTask(task.Kind)) return;
            try
            {
                _focus.Start(id, (desc ?? "").Replace("\n", " ").Trim(), DateTime.Now);
                Diag.Log($"focus-start task={id}");
            }
            catch (Exception ex)
            {
                Diag.Log("focus-start-error: " + ex.Message);
            }
        }

        /// <summary>点击时间轴卡片标题旁的番茄小图标：Start With Tomato。</summary>
        private void TaskTomato_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is FrameworkElement fe && fe.DataContext is TaskVm vm)
            {
                if (!vm.IsTask) return;   // 备忘类不参与番茄计时
                StartTomato(vm.Id, vm.RawDesc);
            }
        }

        private void BtnFocusPause_Click(object sender, RoutedEventArgs e) => ToggleFocusPause();

        /// <summary>暂停 / 继续切换（顶部中央栏与最小化悬浮图标的按钮共用）。</summary>
        private void ToggleFocusPause()
        {
            if (_focus == null) return;
            var now = DateTime.Now;
            if (_focus.Phase == FocusPhase.Running)
            {
                _focus.Pause(now);
                Diag.Log("focus-pause task=" + _focus.CurrentTaskId);
            }
            else if (_focus.Phase == FocusPhase.Suspended)
            {
                _focus.Resume(now);
                Diag.Log("focus-resume task=" + _focus.CurrentTaskId);
            }
        }

        private void BtnFocusReset_Click(object sender, RoutedEventArgs e) => ResetFocus(IntPtr.Zero);

        /// <summary>重置本次计时（顶部中央栏与最小化悬浮图标的按钮共用）；owner 为弹窗归属窗口句柄。</summary>
        private void ResetFocus(IntPtr ownerHwnd)
        {
            if (_focus == null || !_focus.IsActive || IsModalBusy) return;
            IsModalBusy = true;
            ConfirmDialog.ResetChoice choice;
            try
            {
                var owner = ownerHwnd != IntPtr.Zero ? ownerHwnd : new WindowInteropHelper(this).Handle;
                choice = ConfirmDialog.AskResetChoice(owner,
                    "重置当前番茄钟计时：\n\n是(Y)：保持当前状态，仅清空本次计时\n否(N)：回到未开始，并清空本次计时\n取消：不重置",
                    "重置番茄钟");
            }
            finally { IsModalBusy = false; }
            if (choice == ConfirmDialog.ResetChoice.Cancel) return;
            _focus.Reset(choice == ConfirmDialog.ResetChoice.KeepStatus, DateTime.Now);
            Diag.Log($"focus-reset keep={choice == ConfirmDialog.ResetChoice.KeepStatus}");
        }

        private void BtnFocusStop_Click(object sender, RoutedEventArgs e) => StopFocus();

        /// <summary>停止并标记任务已完成（顶部中央栏与最小化悬浮图标的按钮共用）。</summary>
        private void StopFocus()
        {
            if (_focus == null || !_focus.IsActive) return;
            var id = _focus.CurrentTaskId;
            var old = _focus.Phase == FocusPhase.Suspended ? TaskStatus.Suspended : TaskStatus.InProgress;
            _focus.Stop(DateTime.Now);
            if (!string.IsNullOrEmpty(id)) RememberUndo(id, old);
            Diag.Log("focus-stop task=" + id);
        }

        /// <summary>
        /// 同步番茄钟专注展示：正常/最大化时固定在标题栏内（与最小化 / 退出按钮同一行高度、水平居中），
        /// 最小化时只保留桌面悬浮计时图标（FocusDockWindow）；同一时刻只显示一处。
        /// 计时始终由同一个 _focus 控制器与 _focusTimer 驱动，最小化 / 恢复切换不会重置或重复计时。
        /// </summary>
        private void UpdateFocusBar()
        {
            if (PomodoroBar == null) return;
            bool active = _focus != null && _focus.IsActive;
            bool minimized = WindowState == WindowState.Minimized;
            bool showBar = active && !minimized;
            PomodoroBar.Visibility = showBar ? Visibility.Visible : Visibility.Collapsed;
            // 番茄钟栏在标题栏内水平居中显示时，把应用标题淡出（保留占位，标题栏高度不跳动），避免文字与计时条重叠
            if (TitleStack != null)
            {
                TitleStack.Opacity = showBar ? 0 : 1;
                TitleStack.IsHitTestVisible = !showBar;
            }
            if (!active)
            {
                _focusTimer?.Stop();
                HideFocusDock();
                return;
            }
            if (_focusTimer != null && !_focusTimer.IsEnabled) _focusTimer.Start();
            var st = _focus.State;
            FocusTaskCode.Text = st.TaskId;
            bool paused = _focus.Phase == FocusPhase.Suspended;
            FocusStatusHint.Text = paused ? "已挂起" : "专注中";
            BtnFocusPause.Content = paused ? "继续" : "暂停";
            BtnFocusPause.ToolTip = paused ? "继续：恢复为进行中并开启新计时段" : "暂停：任务转为挂起并记录中断时间";
            UpdateFocusTimerText();
            if (minimized && _dockIconEnabled) ShowFocusDock(st.TaskId, paused);
            else HideFocusDock();
        }

        private void UpdateFocusTimerText()
        {
            if (FocusTimerText == null || _focus == null) return;
            if (!_focus.IsActive)
            {
                _focusTimer?.Stop();
                HideFocusDock();
                return;
            }
            var text = FocusController.FormatElapsed(_focus.ElapsedSeconds(DateTime.Now));
            if (FocusTimerText.Text != text) FocusTimerText.Text = text;
            if (_dockIcon != null && _dockIcon.IsVisible)
                _dockIcon.UpdateFocus(_focus.CurrentTaskId, text, _focus.Phase == FocusPhase.Suspended);
        }

        // ------------------------------------------------------------ 最小化悬浮计时图标（吸附屏幕边缘 / 靠边隐藏）

        /// <summary>
        /// 显示（或刷新）最小化后的悬浮计时图标：任务代号 + 计时面板 + 继续/暂停、重置、停止 三个图标按钮，
        /// 是否靠边吸附 / 靠边隐藏跟随主界面的「贴边隐藏」配置。
        /// </summary>
        private void ShowFocusDock(string taskId, bool paused)
        {
            try
            {
                if (_closing || _focus == null || !_focus.IsActive) return;
                if (!_dockIconEnabled) { HideFocusDock(); return; }
                if (_dockIcon == null)
                {
                    _dockIcon = new FocusDockWindow();
                    _dockIcon.RestoreRequested += RestoreFromFocusDock;
                    _dockIcon.PauseToggleRequested += ToggleFocusPause;
                    _dockIcon.ResetRequested += () => ResetFocus(_dockIcon?.Handle ?? IntPtr.Zero);
                    _dockIcon.StopRequested += StopFocus;
                }
                _dockIcon.SetEdgeHideEnabled(_edgeHideEnabled);
                _dockIcon.ShowForFocus(taskId,
                    FocusController.FormatElapsed(_focus.ElapsedSeconds(DateTime.Now)), paused);
            }
            catch (Exception ex)
            {
                Diag.Log("focus-dock-error: " + ex.Message);
            }
        }

        /// <summary>隐藏最小化悬浮计时图标（窗口恢复或番茄钟结束时调用，确保同一时刻只显示一处）。</summary>
        private void HideFocusDock()
        {
            try { _dockIcon?.HideDock(); } catch { }
        }

        /// <summary>单击最小化悬浮计时图标：还原主窗口，随后切回顶部中央番茄钟栏显示。</summary>
        private void RestoreFromFocusDock()
        {
            RestoreMainWindow();
        }


        /// <summary>把当前番茄钟会话写入 widget_state.json（重启后可恢复，空闲时清空）。</summary>
        private void PersistFocusState()
        {
            if (_store == null) return;
            var snapshot = _focus?.State?.Clone();
            _store.UpdateState(s => { s.ActiveFocus = snapshot; });
        }

        // ------------------------------------------------------------ 撤销

        private void RememberUndo(string taskId, string oldStatus, string label = TaskStatus.Completed)
        {
            _undo = new UndoRecord { TaskId = taskId, OldStatus = oldStatus, At = DateTime.Now };
            UndoText.Text = $"已标记 {taskId} 为{label} · 误点可恢复";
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
