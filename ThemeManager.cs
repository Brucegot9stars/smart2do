using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DesktopMemo
{
    public enum ThemeKind { Dark, Light }

    /// <summary>
    /// 一套主题调色板：界面颜色 + 任务卡片默认配色（深色 / 浅色各一份）。
    /// 界面颜色由 ThemeManager 写入 Application.Resources，XAML 通过 DynamicResource 引用；
    /// 卡片默认配色由 TaskVm / OutlineBuilder 在构建视图模型时读取。
    /// </summary>
    public sealed class ThemePalette
    {
        public ThemeKind Kind { get; private set; }

        // 窗口主体
        public Color WindowBgTop { get; private set; }
        public Color WindowBgBottom { get; private set; }
        public Color RootBorder { get; private set; }
        // 文本
        public Color Text { get; private set; }
        public Color TextDim { get; private set; }
        public Color TextFaint { get; private set; }
        public Color Label { get; private set; }
        public Color Date { get; private set; }
        public Color Time { get; private set; }
        public Color Line { get; private set; }
        public Color Accent { get; private set; }
        public Color Error { get; private set; }
        // 卡片
        public Color CardBackground { get; private set; }
        public Color CardHover { get; private set; }
        public Color CardBorder { get; private set; }
        public Color CardBorderHover { get; private set; }
        public Color CardDotFill { get; private set; }
        // 图标按钮
        public Color IconHover { get; private set; }
        public Color IconPressed { get; private set; }
        // 菜单
        public Color MenuBackground { get; private set; }
        public Color MenuBorder { get; private set; }
        public Color MenuForeground { get; private set; }
        public Color MenuItemHover { get; private set; }
        // 侧边栏
        public Color SidebarBackground { get; private set; }
        public Color SidebarBorder { get; private set; }
        public Color OutlineGroup { get; private set; }
        public Color OutlineHover { get; private set; }
        public Color SidebarSearchBackground { get; private set; }
        public Color SidebarSearchBorder { get; private set; }
        // 撤销条
        public Color UndoBackground { get; private set; }
        public Color UndoBorder { get; private set; }
        // 开关
        public Color SwitchTrack { get; private set; }
        public Color SwitchBorder { get; private set; }
        public Color SwitchKnob { get; private set; }
        // 滚动条
        public Color ScrollThumb { get; private set; }
        // 对话框
        public Color DialogBackground { get; private set; }
        public Color DialogFieldBackground { get; private set; }
        public Color DialogFieldBorder { get; private set; }
        public Color DialogButton { get; private set; }
        public Color DialogButtonHover { get; private set; }
        public Color DialogButtonForeground { get; private set; }
        public Color DialogPrimary { get; private set; }
        public Color DialogPrimaryHover { get; private set; }
        public Color Selection { get; private set; }

        // 任务卡片默认配色
        public Color TaskAccent { get; private set; }
        public Color TaskDanger { get; private set; }
        public Color TaskWarn { get; private set; }
        public Color TaskDone { get; private set; }
        public Color TaskMuted { get; private set; }
        public Color HighlightBorder { get; private set; }
        public Color HighlightBackground { get; private set; }
        public Color HighlightTitle { get; private set; }
        public Color CustomTitleBase { get; private set; }
        public double CustomBackgroundAmount { get; private set; }
        public double CustomTitleAmount { get; private set; }

        private static Color C(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        private static Color A(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

        public static readonly ThemePalette Dark = new ThemePalette
        {
            Kind = ThemeKind.Dark,
            WindowBgTop = A(0xF5222835), WindowBgBottom = A(0xF2181C25), RootBorder = C(0x4A5365),
            Text = C(0xEDF0F5), TextDim = C(0x98A0AC), TextFaint = C(0x6C7480), Label = C(0x8B9BB0),
            Date = C(0xC6CCD6), Time = C(0x808896), Line = C(0x404A5B), Accent = C(0xFFD666), Error = C(0xFF6161),
            CardBackground = C(0x262C37), CardHover = C(0x2F3644), CardBorder = C(0x3A4250), CardBorderHover = C(0x4C5568),
            CardDotFill = C(0x1D222C),
            IconHover = C(0x2A3140), IconPressed = C(0x333C4C),
            MenuBackground = C(0x262C37), MenuBorder = C(0x414A5C), MenuForeground = C(0xE8ECF2), MenuItemHover = C(0x333C4C),
            SidebarBackground = C(0x1B202B), SidebarBorder = C(0x3D4657), OutlineGroup = C(0x1E2633), OutlineHover = C(0x28303E),
            SidebarSearchBackground = C(0x141922), SidebarSearchBorder = C(0x3A4250),
            UndoBackground = A(0x22303F4F), UndoBorder = C(0x3D4A5E),
            SwitchTrack = C(0x39414F), SwitchBorder = C(0x4C5568), SwitchKnob = C(0xA6AEBB),
            ScrollThumb = C(0x454E60),
            DialogBackground = C(0x1A1F28), DialogFieldBackground = C(0x262C37), DialogFieldBorder = C(0x3A4250),
            DialogButton = C(0x333C4C), DialogButtonHover = C(0x414E63), DialogButtonForeground = C(0xE8ECF2),
            DialogPrimary = C(0xB8862E), DialogPrimaryHover = C(0xC9953B), Selection = C(0x4C6FA8),
            TaskAccent = C(0xFFD666), TaskDanger = C(0xFF6161), TaskWarn = C(0xFFAB4A), TaskDone = C(0x8A93A3), TaskMuted = C(0x6C7480),
            HighlightBorder = C(0xFFB84D), HighlightBackground = C(0x3B2F1B), HighlightTitle = C(0xFFE3A6),
            CustomTitleBase = Colors.White, CustomBackgroundAmount = 0.22, CustomTitleAmount = 0.45,
        };

        public static readonly ThemePalette Light = new ThemePalette
        {
            Kind = ThemeKind.Light,
            WindowBgTop = A(0xF5F7F9FC), WindowBgBottom = A(0xF7EEF1F6), RootBorder = C(0xC3CAD8),
            Text = C(0x1F2633), TextDim = C(0x4C5666), TextFaint = C(0x7A8494), Label = C(0x647084),
            Date = C(0x3B4555), Time = C(0x737D8D), Line = C(0xC5CCD9), Accent = C(0xC98A00), Error = C(0xC93B3B),
            CardBackground = C(0xFFFFFF), CardHover = C(0xF3F6FB), CardBorder = C(0xD6DCE7), CardBorderHover = C(0xAAB6C9),
            CardDotFill = C(0xFFFFFF),
            IconHover = C(0xE8EDF5), IconPressed = C(0xDCE3EE),
            MenuBackground = C(0xFFFFFF), MenuBorder = C(0xC9D1DE), MenuForeground = C(0x1F2633), MenuItemHover = C(0xE8EDF5),
            SidebarBackground = C(0xF4F6FA), SidebarBorder = C(0xD2D9E5), OutlineGroup = C(0xE8EDF5), OutlineHover = C(0xDCE4F0),
            SidebarSearchBackground = C(0xFFFFFF), SidebarSearchBorder = C(0xC9D1DE),
            UndoBackground = C(0xE9EFF9), UndoBorder = C(0xC5D0E2),
            SwitchTrack = C(0xCFD6E2), SwitchBorder = C(0xB9C2D1), SwitchKnob = C(0x6B7688),
            ScrollThumb = C(0xC1C9D6),
            DialogBackground = C(0xF5F7FA), DialogFieldBackground = C(0xFFFFFF), DialogFieldBorder = C(0xC9D1DE),
            DialogButton = C(0xE4E9F2), DialogButtonHover = C(0xD3DBE8), DialogButtonForeground = C(0x1F2633),
            DialogPrimary = C(0xC98A00), DialogPrimaryHover = C(0xD99B12), Selection = C(0x9FBFE8),
            TaskAccent = C(0xB07A00), TaskDanger = C(0xD64545), TaskWarn = C(0xD97706), TaskDone = C(0x8A93A3), TaskMuted = C(0x9AA3B0),
            HighlightBorder = C(0xD97706), HighlightBackground = C(0xFFF1D6), HighlightTitle = C(0x8A4B00),
            CustomTitleBase = Colors.Black, CustomBackgroundAmount = 0.14, CustomTitleAmount = 0.70,
        };
    }

    /// <summary>
    /// 主题管理：解析「跟随系统 / 浅色 / 深色」，把调色板写入应用资源（DynamicResource 即时生效），
    /// 在跟随系统模式下定时检测系统浅色开关并自动切换。
    /// </summary>
    public static class ThemeManager
    {
        private static string _mode = "system";
        private static bool _isLight;
        private static ThemePalette _current = ThemePalette.Dark;
        private static DispatcherTimer _watch;
        private static bool? _lastSystemLight;

        /// <summary>主题或调色板切换后触发（UI 线程）。</summary>
        public static event Action ThemeChanged;

        public static string Mode => _mode;
        public static bool IsLight => _isLight;
        public static ThemePalette CurrentPalette => _current;

        /// <summary>按设置项（system/light/dark）与系统浅色开关解析实际主题；纯函数，便于自检。</summary>
        public static ThemeKind ResolveTheme(string mode, bool systemPrefersLight)
        {
            switch ((mode ?? "").Trim().ToLowerInvariant())
            {
                case "light": return ThemeKind.Light;
                case "dark": return ThemeKind.Dark;
                default: return systemPrefersLight ? ThemeKind.Light : ThemeKind.Dark;
            }
        }

        /// <summary>读取 Windows 的「应用使用浅色模式」开关；读取失败按深色处理。</summary>
        public static bool SystemPrefersLight()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    var v = key?.GetValue("AppsUseLightTheme");
                    if (v is int i) return i != 0;
                    if (v is long l) return l != 0;
                }
            }
            catch { /* 注册表不可读时按深色 */ }
            return false;
        }

        /// <summary>按设置项应用主题（system 时读取系统开关），立即更新应用资源并触发 ThemeChanged。</summary>
        public static void Apply(string mode)
        {
            _mode = AppSettings.NormalizeTheme(mode);
            _lastSystemLight = SystemPrefersLight();
            ApplyResolved(ResolveTheme(_mode, _lastSystemLight.Value), raiseEvent: true);
            UpdateWatch();
        }

        private static void ApplyResolved(ThemeKind kind, bool raiseEvent)
        {
            _isLight = kind == ThemeKind.Light;
            _current = _isLight ? ThemePalette.Light : ThemePalette.Dark;
            var res = Application.Current != null ? Application.Current.Resources : null;
            if (res != null) ApplyResources(res, _current);
            if (raiseEvent) ThemeChanged?.Invoke();
        }

        private static void ApplyResources(ResourceDictionary res, ThemePalette p)
        {
            res["WindowBackgroundBrush"] = Gradient(p.WindowBgTop, p.WindowBgBottom);
            res["TextBrush"] = Brush(p.Text);
            res["TextDimBrush"] = Brush(p.TextDim);
            res["TextFaintBrush"] = Brush(p.TextFaint);
            res["LabelBrush"] = Brush(p.Label);
            res["DateBrush"] = Brush(p.Date);
            res["TimeBrush"] = Brush(p.Time);
            res["LineBrush"] = Brush(p.Line);
            res["AccentBrush"] = Brush(p.Accent);
            res["ErrorBrush"] = Brush(p.Error);
            res["RootBorderBrush"] = Brush(p.RootBorder);
            res["CardBackgroundBrush"] = Brush(p.CardBackground);
            res["CardHoverBrush"] = Brush(p.CardHover);
            res["CardBorderBrush"] = Brush(p.CardBorder);
            res["CardBorderHoverBrush"] = Brush(p.CardBorderHover);
            res["CardDotFillBrush"] = Brush(p.CardDotFill);
            res["IconHoverBrush"] = Brush(p.IconHover);
            res["IconPressedBrush"] = Brush(p.IconPressed);
            res["MenuBackgroundBrush"] = Brush(p.MenuBackground);
            res["MenuBorderBrush"] = Brush(p.MenuBorder);
            res["MenuForegroundBrush"] = Brush(p.MenuForeground);
            res["MenuItemHoverBrush"] = Brush(p.MenuItemHover);
            res["SidebarBackgroundBrush"] = Brush(p.SidebarBackground);
            res["SidebarBorderBrush"] = Brush(p.SidebarBorder);
            res["OutlineGroupBrush"] = Brush(p.OutlineGroup);
            res["OutlineHoverBrush"] = Brush(p.OutlineHover);
            res["SidebarSearchBackgroundBrush"] = Brush(p.SidebarSearchBackground);
            res["SidebarSearchBorderBrush"] = Brush(p.SidebarSearchBorder);
            res["UndoBackgroundBrush"] = Brush(p.UndoBackground);
            res["UndoBorderBrush"] = Brush(p.UndoBorder);
            res["SwitchTrackBrush"] = Brush(p.SwitchTrack);
            res["SwitchBorderBrush"] = Brush(p.SwitchBorder);
            res["SwitchKnobBrush"] = Brush(p.SwitchKnob);
            res["ScrollThumbBrush"] = Brush(p.ScrollThumb);
            res["DialogBackgroundBrush"] = Brush(p.DialogBackground);
            res["DialogFieldBackgroundBrush"] = Brush(p.DialogFieldBackground);
            res["DialogFieldBorderBrush"] = Brush(p.DialogFieldBorder);
            res["DialogButtonBrush"] = Brush(p.DialogButton);
            res["DialogButtonHoverBrush"] = Brush(p.DialogButtonHover);
            res["DialogButtonForegroundBrush"] = Brush(p.DialogButtonForeground);
            res["DialogPrimaryBrush"] = Brush(p.DialogPrimary);
            res["DialogPrimaryHoverBrush"] = Brush(p.DialogPrimaryHover);
            res["SelectionBrush"] = Brush(p.Selection);
        }

        private static SolidColorBrush Brush(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private static LinearGradientBrush Gradient(Color top, Color bottom)
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            g.GradientStops.Add(new GradientStop(top, 0));
            g.GradientStops.Add(new GradientStop(bottom, 1));
            g.Freeze();
            return g;
        }

        private static void UpdateWatch()
        {
            if (_mode != "system")
            {
                if (_watch != null) _watch.Stop();
                return;
            }
            if (_watch == null)
            {
                _watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                _watch.Tick += (_, __) =>
                {
                    if (_mode != "system") return;
                    bool light = SystemPrefersLight();
                    if (_lastSystemLight.HasValue && _lastSystemLight.Value == light) return;
                    _lastSystemLight = light;
                    ApplyResolved(ResolveTheme("system", light), raiseEvent: true);
                };
            }
            if (!_watch.IsEnabled) _watch.Start();
        }
    }
}
