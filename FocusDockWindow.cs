using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DesktopMemo
{
    /// <summary>
    /// 主窗口最小化后显示的番茄钟悬浮计时图标（任务代号 + 计时面板 + 继续/暂停、重置、停止 三个图标按钮，如「🍅 T4 00:00:30 ⏸ ↻ ⏹」）：
    /// - 无边框置顶小窗，不抢焦点、不进任务栏与 Alt+Tab；
    /// - 单击空白处还原主窗口；按住拖动跟随指针并夹在工作区内；
    /// - 是否靠边吸附 / 靠边隐藏跟随主界面的「贴边隐藏」配置：开启时靠近工作区边缘自动吸附，吸附后鼠标移开可靠边隐藏（只留可见把手）、悬停把手恢复显示；关闭时仅自由停留；
    /// - 计时数值由 MainWindow 的统一计时器刷新，本窗口只负责展示与交互（按钮事件交由 MainWindow 驱动同一个 FocusController）。
    /// </summary>
    public class FocusDockWindow : Window
    {
        // ------------------------------------------------------------ Win32

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        private const uint MONITOR_DEFAULTTONEAREST = 2;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_NOOWNERZORDER = 0x0200;
        private const int SM_CXSCREEN = 0;
        private const int SM_CYSCREEN = 1;
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

        private const double HideDelayMs = 650;

        // ------------------------------------------------------------ 状态

        private readonly Border _pill;
        private readonly TextBlock _code;
        private readonly TextBlock _timer;
        private readonly TextBlock _hint;
        private readonly Button _btnPause;
        private readonly Button _btnReset;
        private readonly Button _btnStop;
        private readonly DispatcherTimer _tick;
        private IntPtr _hwnd;

        private int _shownX, _shownY, _shownW, _shownH;
        private FocusDockEdge _docked = FocusDockEdge.None;
        private bool _edgeHideEnabled = true;   // 跟随主界面「贴边隐藏」配置（由 MainWindow 同步）
        private bool _posInit;
        private bool _hidden;
        private bool _pressing;
        private bool _dragging;
        private bool? _lastPaused;
        private POINT _pressCursor;
        private RECT _pressRect;
        private DateTime _leaveSince = DateTime.MinValue;

        /// <summary>单击悬浮计时图标空白处：请求还原主窗口。</summary>
        public event Action RestoreRequested;
        /// <summary>点击继续 / 暂停图标按钮：请求切换暂停状态（挂起 ⇄ 进行中）。</summary>
        public event Action PauseToggleRequested;
        /// <summary>点击重置图标按钮：请求重置本次计时。</summary>
        public event Action ResetRequested;
        /// <summary>点击停止图标按钮：请求停止并标记任务已完成。</summary>
        public event Action StopRequested;

        /// <summary>悬浮窗原生句柄（重置确认框等需要 owner 时使用）。</summary>
        public IntPtr Handle => _hwnd;

        public FocusDockWindow()
        {
            Title = "番茄钟专注";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Topmost = true;
            SizeToContent = SizeToContent.WidthAndHeight;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var icon = new Grid
            {
                Width = 14,
                Height = 13,
                Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            icon.Children.Add(new Ellipse
            {
                Width = 13,
                Height = 12,
                Fill = new SolidColorBrush(Color.FromRgb(0xE5, 0x53, 0x3D)),
                VerticalAlignment = VerticalAlignment.Bottom
            });
            icon.Children.Add(new Ellipse
            {
                Width = 4.5,
                Height = 3,
                Fill = new SolidColorBrush(Color.FromRgb(0x4E, 0xA8, 0x5E)),
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Center
            });

            _code = new TextBlock
            {
                Text = "T0",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            };
            _code.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");

            _timer = new TextBlock
            {
                Text = "00:00:00",
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            _timer.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            _hint = new TextBlock
            {
                Text = "已挂起",
                FontSize = 8.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(5, 0, 0, 0),
                Visibility = Visibility.Collapsed
            };
            _hint.SetResourceReference(TextBlock.ForegroundProperty, "TextFaintBrush");

            var sep = new Border
            {
                Width = 1,
                Height = 13,
                Margin = new Thickness(6, 0, 3, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            sep.SetResourceReference(Border.BackgroundProperty, "CardBorderHoverBrush");

            _btnPause = MakeDockButton("\uE769", "暂停：任务转为挂起并记录中断时间", () => Raise(PauseToggleRequested));
            _btnReset = MakeDockButton("\uE72C", "重置：选择保持当前状态或回到未开始，并清空本次计时", () => Raise(ResetRequested));
            _btnStop = MakeDockButton("\uE71A", "停止：标记为已完成并结算本次专注数据", () => Raise(StopRequested));

            var stack = new StackPanel { Orientation = Orientation.Horizontal };
            stack.Children.Add(icon);
            stack.Children.Add(_code);
            stack.Children.Add(_timer);
            stack.Children.Add(_hint);
            stack.Children.Add(sep);
            stack.Children.Add(_btnPause);
            stack.Children.Add(_btnReset);
            stack.Children.Add(_btnStop);

            _pill = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 3, 5, 3),
                Cursor = Cursors.SizeAll,
                ToolTip = "番茄钟计时 · 单击空白处还原主窗口 · 按住拖动",
                Child = stack,
                Effect = new DropShadowEffect
                {
                    BlurRadius = 10,
                    ShadowDepth = 1,
                    Direction = 270,
                    Opacity = 0.38,
                    Color = Colors.Black
                }
            };
            _pill.SetResourceReference(Border.BackgroundProperty, "CardBackgroundBrush");
            _pill.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            _pill.MouseLeftButtonDown += Pill_MouseLeftButtonDown;
            _pill.MouseMove += Pill_MouseMove;
            _pill.MouseLeftButtonUp += Pill_MouseLeftButtonUp;
            _pill.LostMouseCapture += Pill_LostMouseCapture;

            Content = _pill;

            _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            _tick.Tick += (_, __) => TickDock();

            SourceInitialized += (_, __) =>
            {
                _hwnd = new WindowInteropHelper(this).Handle;
                ApplyNoActivateStyle();
            };
        }

        /// <summary>
        /// 悬浮图标上的小图标按钮（继续 / 暂停、重置、停止）：沿用应用内 IconButton 的模板与主题色，
        /// 仅缩小尺寸；按钮自行处理鼠标按下，不会触发外层的拖动 / 单击还原。
        /// </summary>
        private Button MakeDockButton(string glyph, string tip, Action onClick)
        {
            Style style;
            var baseStyle = TryFindResource("IconButton") as Style;
            if (baseStyle != null)
            {
                style = new Style(typeof(Button), baseStyle);
            }
            else
            {
                style = new Style(typeof(Button));
                style.Setters.Add(new Setter(FontFamilyProperty, new FontFamily("Segoe MDL2 Assets")));
            }
            style.Setters.Add(new Setter(FocusableProperty, false));
            style.Setters.Add(new Setter(CursorProperty, Cursors.Hand));
            style.Setters.Add(new Setter(WidthProperty, 20.0));
            style.Setters.Add(new Setter(HeightProperty, 20.0));
            style.Setters.Add(new Setter(FontSizeProperty, 9.5));
            style.Setters.Add(new Setter(MarginProperty, new Thickness(1, 0, 0, 0)));
            var b = new Button
            {
                Content = glyph,
                ToolTip = tip,
                Style = style,
                VerticalAlignment = VerticalAlignment.Center,
            };
            b.Click += (_, __) => onClick?.Invoke();
            return b;
        }

        private static void Raise(Action handler)
        {
            try { handler?.Invoke(); }
            catch (Exception ex) { Diag.Log("focus-dock-action-error: " + ex.Message); }
        }

        // ------------------------------------------------------------ 对外接口

        /// <summary>
        /// 设置是否靠边吸附 / 靠边隐藏（跟随主界面「贴边隐藏」开关）。
        /// 关闭时若正靠边隐藏则立即展开，并解除吸附状态，拖动释放后只停在释放位置。
        /// </summary>
        public void SetEdgeHideEnabled(bool enabled)
        {
            _edgeHideEnabled = enabled;
            if (_pill != null)
            {
                _pill.ToolTip = enabled
                    ? "番茄钟计时 · 单击空白处还原主窗口 · 按住拖动，靠近屏幕边缘自动吸附并可靠边隐藏"
                    : "番茄钟计时 · 单击空白处还原主窗口 · 按住拖动到任意位置（靠边隐藏已关闭）";
            }
            if (!enabled)
            {
                if (_hidden) ShowExpanded();
                _docked = FocusDockEdge.None;
                _leaveSince = DateTime.MinValue;
            }
        }

        /// <summary>
        /// 显示并刷新计时内容。首次显示放在工作区右下角；再次显示恢复上次位置与吸附状态
        /// （若上次停在靠边隐藏态，会展开为完整图标方便看到计时）。
        /// </summary>
        public void ShowForFocus(string taskId, string elapsed, bool paused)
        {
            try
            {
                UpdateContent(taskId, elapsed, paused);
                if (IsVisible) return;

                Opacity = 0;
                Show();
                if (_hwnd == IntPtr.Zero)
                {
                    _hwnd = new WindowInteropHelper(this).Handle;
                    if (_hwnd != IntPtr.Zero) ApplyNoActivateStyle();
                }
                UpdateLayout();
                _pressing = false;
                _dragging = false;
                _hidden = false;
                _leaveSince = DateTime.MinValue;
                if (_pill != null) _pill.Opacity = 1.0;

                if (!_posInit)
                {
                    if (_hwnd != IntPtr.Zero && GetWindowRect(_hwnd, out var r))
                    {
                        int w = r.Right - r.Left, h = r.Bottom - r.Top;
                        GetWork(out int wl, out int wt, out int wr, out int wb);
                        FocusDockLayout.DefaultPos(wl, wt, wr, wb, w, h, Px(FocusDockLayout.DefaultMargin),
                            out int x, out int y);
                        _docked = FocusDockEdge.None;
                        _shownX = x; _shownY = y; _shownW = w; _shownH = h;
                        MoveTo(x, y);
                        _posInit = true;
                    }
                }
                else
                {
                    RefreshAnchor();
                }

                Opacity = 1;
                if (!_tick.IsEnabled) _tick.Start();
            }
            catch (Exception ex)
            {
                Diag.Log("focus-dock-show-error: " + ex.Message);
            }
        }

        /// <summary>刷新任务代号 / 计时 / 挂起状态；只在内容宽度可能变化时重新贴合锚点。</summary>
        public void UpdateFocus(string taskId, string elapsed, bool paused)
        {
            try { UpdateContent(taskId, elapsed, paused); }
            catch (Exception ex) { Diag.Log("focus-dock-update-error: " + ex.Message); }
        }

        /// <summary>隐藏悬浮图标（主窗口恢复或番茄钟结束时调用）。</summary>
        public void HideDock()
        {
            _tick.Stop();
            _pressing = false;
            _dragging = false;
            _hidden = false;
            _leaveSince = DateTime.MinValue;
            if (_pill != null) _pill.Opacity = 1.0;
            try { if (IsVisible) Hide(); } catch { }
        }

        // ------------------------------------------------------------ 内容刷新

        private void UpdateContent(string taskId, string elapsed, bool paused)
        {
            var code = string.IsNullOrEmpty(taskId) ? "T?" : taskId.Trim();
            var time = string.IsNullOrEmpty(elapsed) ? "00:00:00" : elapsed.Trim();
            bool dirty = false;
            if (_code.Text != code) { _code.Text = code; dirty = true; }
            if (_timer.Text != time) _timer.Text = time;
            var vis = paused ? Visibility.Visible : Visibility.Collapsed;
            if (_hint.Visibility != vis) { _hint.Visibility = vis; dirty = true; }
            if (_lastPaused != paused)
            {
                _lastPaused = paused;
                _pill.SetResourceReference(Border.BorderBrushProperty, paused ? "CardBorderHoverBrush" : "AccentBrush");
                // 三个图标按钮：继续/暂停动态切换（挂起时显示 ▶ 继续，运行中显示 ⏸ 暂停），重置 ↻、停止 ⏹ 固定
                _btnPause.Content = paused ? "\uE768" : "\uE769";
                _btnPause.ToolTip = paused
                    ? "继续：恢复为进行中并开启新计时段"
                    : "暂停：任务转为挂起并记录中断时间";
            }
            if (dirty && IsVisible && _hwnd != IntPtr.Zero && !_dragging && !_pressing)
            {
                UpdateLayout();
                RefreshAnchor();
            }
        }

        /// <summary>
        /// 按当前尺寸重新贴合锚点：已吸附则贴边、未吸附则夹回工作区；处于隐藏态时保持隐藏把手位置。
        /// </summary>
        private void RefreshAnchor()
        {
            if (_hwnd == IntPtr.Zero || !GetWindowRect(_hwnd, out var r)) return;
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            if (w <= 0 || h <= 0) return;
            GetWork(out int wl, out int wt, out int wr, out int wb);
            int x = r.Left, y = r.Top;
            switch (_docked)
            {
                case FocusDockEdge.Left: x = wl; break;
                case FocusDockEdge.Right: x = wr - w; break;
                case FocusDockEdge.Top: y = wt; break;
                case FocusDockEdge.Bottom: y = wb - h; break;
            }
            FocusDockLayout.Clamp(x, y, wl, wt, wr, wb, w, h, out x, out y);
            _shownX = x; _shownY = y; _shownW = w; _shownH = h;
            if (_hidden) HideToEdge();
            else MoveTo(x, y);
        }

        // ------------------------------------------------------------ 鼠标：单击还原 / 拖动 / 吸附

        private void Pill_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            e.Handled = true;
            if (_hwnd == IntPtr.Zero) return;
            if (_hidden) ShowExpanded();
            if (!GetCursorPos(out _pressCursor) || !GetWindowRect(_hwnd, out _pressRect)) return;
            _pressing = true;
            _dragging = false;
            _leaveSince = DateTime.MinValue;
            try { _pill.CaptureMouse(); } catch { }
        }

        private void Pill_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_pressing) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndPress();
                return;
            }
            if (!GetCursorPos(out var p)) return;
            int dx = p.X - _pressCursor.X, dy = p.Y - _pressCursor.Y;
            if (!_dragging)
            {
                if (!FocusDockLayout.ExceedsDragThreshold(dx, dy, FocusDockLayout.DragThreshold * DpiScale())) return;
                _dragging = true;
                _hidden = false;
                _pill.Opacity = 0.92;
            }
            int w = _pressRect.Right - _pressRect.Left, h = _pressRect.Bottom - _pressRect.Top;
            GetWork(out int wl, out int wt, out int wr, out int wb);
            FocusDockLayout.Clamp(_pressRect.Left + dx, _pressRect.Top + dy, wl, wt, wr, wb, w, h,
                out int nx, out int ny);
            MoveTo(nx, ny);
            e.Handled = true;
        }

        private void Pill_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_pressing) { e.Handled = true; return; }
            e.Handled = true;
            EndPress();
        }

        private void Pill_LostMouseCapture(object sender, MouseEventArgs e)
        {
            if (_pressing) EndPress(releaseCapture: false);
        }

        /// <summary>结束按压：未拖动视为单击（还原主窗口）；拖动过则按释放位置吸附屏幕边缘。</summary>
        private void EndPress(bool releaseCapture = true)
        {
            bool moved = _dragging;
            _pressing = false;
            _dragging = false;
            if (_pill != null) _pill.Opacity = 1.0;
            if (releaseCapture)
            {
                try { _pill?.ReleaseMouseCapture(); } catch { }
            }
            if (!moved)
            {
                // 延后到鼠标事件返回之后再还原窗口，避免在自身事件里隐藏窗口
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { RestoreRequested?.Invoke(); } catch { }
                }));
                return;
            }
            if (_hwnd == IntPtr.Zero || !GetWindowRect(_hwnd, out var r)) return;
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            GetWork(out int wl, out int wt, out int wr, out int wb);
            // 是否吸附跟随主界面「贴边隐藏」配置：关闭时仅夹回工作区，停在释放位置且不靠边隐藏
            FocusDockLayout.DropPosition(_edgeHideEnabled, r.Left, r.Top, w, h, wl, wt, wr, wb,
                Px(FocusDockLayout.SnapThreshold), out int sx, out int sy, out var edge);
            _docked = edge;
            _shownX = sx; _shownY = sy; _shownW = w; _shownH = h;
            _hidden = false;
            _leaveSince = DateTime.MinValue;
            MoveTo(sx, sy);
            Diag.Log($"focus-dock-drop x={sx} y={sy} edge={edge} edgeHide={_edgeHideEnabled}");
        }

        // ------------------------------------------------------------ 靠边隐藏 / 悬停恢复

        private void TickDock()
        {
            if (!IsVisible || _hwnd == IntPtr.Zero) return;
            if (_pressing || _dragging) return;
            if (!GetCursorPos(out var p)) return;
            if (!_edgeHideEnabled)
            {
                // 靠边隐藏关闭：始终完整显示，不吸附、不收起
                _leaveSince = DateTime.MinValue;
                if (_hidden) ShowExpanded();
                return;
            }
            if (_docked == FocusDockEdge.None)
            {
                _leaveSince = DateTime.MinValue;
                if (_hidden) ShowExpanded();
                return;
            }
            GetWork(out int wl, out int wt, out int wr, out int wb);
            int reveal = Px(FocusDockLayout.RevealStrip);
            FocusDockLayout.RevealRect(_shownX, _shownY, _shownW, _shownH, wl, wt, wr, wb, _docked, reveal,
                out int rl, out int rt, out int rr, out int rb);
            bool inReveal = FocusDockLayout.IsPointIn(p.X, p.Y, rl - 2, rt - 2, rr + 2, rb + 2);
            if (_hidden)
            {
                if (inReveal) ShowExpanded();
                return;
            }
            bool inIcon = FocusDockLayout.IsPointIn(p.X, p.Y,
                _shownX - 2, _shownY - 2, _shownX + _shownW + 2, _shownY + _shownH + 2);
            if (inIcon || inReveal)
            {
                _leaveSince = DateTime.MinValue;
                return;
            }
            if (_leaveSince == DateTime.MinValue)
            {
                _leaveSince = DateTime.UtcNow;
                return;
            }
            if ((DateTime.UtcNow - _leaveSince).TotalMilliseconds < HideDelayMs) return;
            HideToEdge();
        }

        private void HideToEdge()
        {
            if (_docked == FocusDockEdge.None || _hwnd == IntPtr.Zero) return;
            GetWork(out int wl, out int wt, out int wr, out int wb);
            FocusDockLayout.HiddenPos(_shownX, _shownY, _shownW, _shownH, wl, wt, wr, wb,
                _docked, Px(FocusDockLayout.RevealStrip), out int hx, out int hy);
            MoveTo(hx, hy);
            _hidden = true;
            _leaveSince = DateTime.MinValue;
        }

        private void ShowExpanded()
        {
            if (_hwnd == IntPtr.Zero || _shownW <= 0) return;
            MoveTo(_shownX, _shownY);
            _hidden = false;
            _leaveSince = DateTime.MinValue;
        }

        // ------------------------------------------------------------ 定位辅助

        private void ApplyNoActivateStyle()
        {
            if (_hwnd == IntPtr.Zero) return;
            try
            {
                int ex = GetWindowLong(_hwnd, GWL_EXSTYLE);
                SetWindowLong(_hwnd, GWL_EXSTYLE, ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
            }
            catch { }
        }

        private void MoveTo(int x, int y)
        {
            if (_hwnd == IntPtr.Zero) return;
            SetWindowPos(_hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }

        private double DpiScale()
        {
            double s = _hwnd == IntPtr.Zero ? 0 : GetDpiForWindow(_hwnd) / 96.0;
            return s > 0.1 ? s : 1.0;
        }

        private int Px(double dip) => (int)Math.Round(dip * DpiScale());

        /// <summary>图标所在显示器的工作区（物理像素，已排除任务栏）。</summary>
        private void GetWork(out int l, out int t, out int r, out int b)
        {
            if (_hwnd != IntPtr.Zero)
            {
                var hMon = MonitorFromWindow(_hwnd, MONITOR_DEFAULTTONEAREST);
                if (hMon != IntPtr.Zero)
                {
                    var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                    if (GetMonitorInfo(hMon, ref mi))
                    {
                        l = mi.rcWork.Left; t = mi.rcWork.Top;
                        r = mi.rcWork.Right; b = mi.rcWork.Bottom;
                        return;
                    }
                }
            }
            // 兜底：主屏整屏（物理像素）
            l = 0; t = 0;
            r = Math.Max(1, GetSystemMetrics(SM_CXSCREEN));
            b = Math.Max(1, GetSystemMetrics(SM_CYSCREEN));
        }
    }
}
