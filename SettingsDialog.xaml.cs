using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace DesktopMemo
{
    /// <summary>字体下拉项：Name 为真实字体名，Label 为展示文字。</summary>
    public sealed class FontOption
    {
        public string Name { get; set; }
        public string Label { get; set; }
        public override string ToString() => Label ?? Name;
    }

    /// <summary>配置对话框：数据库工作目录、日志目录、明暗风格、窗口透明度、字体字号与标题加粗。</summary>
    public partial class SettingsDialog : Window
    {
        public string DbDirValue { get; private set; }
        public string LogDirValue { get; private set; }
        public string ThemeValue { get; private set; }
        public double OpacityPercentValue { get; private set; }

        public string FontFamilyValue { get; private set; }
        public string TitleFontFamilyValue { get; private set; }
        public string ContentFontFamilyValue { get; private set; }
        public double ContentFontSizeValue { get; private set; }
        public double TitleFontSizeValue { get; private set; }
        public bool SplitTypographyValue { get; private set; }
        public bool TitleBoldValue { get; private set; }
        public string TimelineRangeValue { get; private set; }
        public int TimelineCustomDaysValue { get; private set; }
        public bool StrictPomodoroValue { get; private set; }

        private bool _ready;
        private List<FontOption> _fontOptions;

        public SettingsDialog()
        {
            InitializeComponent();
            DbDirValue = AppSettings.CurrentDbDir;
            LogDirValue = AppSettings.CurrentLogDir;
            ThemeValue = AppSettings.CurrentTheme;
            OpacityPercentValue = AppSettings.CurrentOpacityPercent;
            FontFamilyValue = AppSettings.CurrentFontFamily;
            TitleFontFamilyValue = AppSettings.CurrentTitleFontFamily;
            ContentFontFamilyValue = AppSettings.CurrentContentFontFamily;
            ContentFontSizeValue = AppSettings.CurrentContentFontSize;
            TitleFontSizeValue = AppSettings.CurrentTitleFontSize;
            SplitTypographyValue = AppSettings.CurrentSplitTypography;
            TitleBoldValue = AppSettings.CurrentTitleBold;
            TimelineRangeValue = AppSettings.CurrentTimelineRange;
            TimelineCustomDaysValue = AppSettings.CurrentTimelineCustomDays;
            StrictPomodoroValue = AppSettings.CurrentStrictPomodoro;
            TbRangeDays.Text = TimelineCustomDaysValue.ToString();

            TbDbDir.Text = DbDirValue;
            TbLogDir.Text = LogDirValue;
            DbHint.Text = $"数据库文件为 <目录>\\{SqliteStore.DefaultDbFileName}；留空使用默认目录：{AppSettings.DefaultDbDir}。"
                        + "更换目录后会在新目录重新同步看板任务，原数据库保留在原处。";
            LogHint.Text = "拖动/崩溃日志（desk_widget_drag.log、desk_widget_crash.log）写入该目录；"
                         + $"留空使用默认目录：{AppSettings.DefaultLogDir}。";

            SldOpacity.Value = OpacityPercentValue;
            OpacityLabel.Text = $"{OpacityPercentValue:0}%";
            switch (ThemeValue)
            {
                case AppSettings.ThemeLight: RbThemeLight.IsChecked = true; break;
                case AppSettings.ThemeDark: RbThemeDark.IsChecked = true; break;
                default: RbThemeSystem.IsChecked = true; break;
            }
            UpdateThemeHint();

            switch (TimelineRangeValue)
            {
                case AppSettings.RangeDay: RbRangeDay.IsChecked = true; break;
                case AppSettings.RangeMonth: RbRangeMonth.IsChecked = true; break;
                case AppSettings.RangeYear: RbRangeYear.IsChecked = true; break;
                case AppSettings.RangeCustom: RbRangeCustom.IsChecked = true; break;
                case AppSettings.RangeAll: RbRangeAll.IsChecked = true; break;
                default: RbRangeWeek.IsChecked = true; break;
            }
            UpdateRangeHint();

            // 字体下拉：默认字体 + 当前配置中出现的字体 + 系统已安装字体
            _fontOptions = BuildFontOptions(FontFamilyValue, TitleFontFamilyValue, ContentFontFamilyValue);
            CbFontFamily.ItemsSource = _fontOptions;
            CbTitleFont.ItemsSource = _fontOptions;
            CbContentFont.ItemsSource = _fontOptions;
            SelectFont(CbFontFamily, FontFamilyValue);
            SelectFont(CbTitleFont, TitleFontFamilyValue);
            SelectFont(CbContentFont, ContentFontFamilyValue);

            SldFontSize.Value = ClampSize(SldFontSize, ContentFontSizeValue);
            SldContentSize.Value = ClampSize(SldContentSize, ContentFontSizeValue);
            SldTitleSize.Value = ClampSize(SldTitleSize, TitleFontSizeValue);
            ChkTitleBold.IsChecked = TitleBoldValue;
            ChkSplitTypography.IsChecked = SplitTypographyValue;
            ChkStrictPomodoro.IsChecked = StrictPomodoroValue;
            UpdateTypographyPanels();
            _ready = true;
        }

        private static List<FontOption> BuildFontOptions(params string[] extras)
        {
            var list = new List<FontOption>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Add(string name, string label)
            {
                var n = (name ?? "").Trim();
                if (n.Length == 0 || !seen.Add(n)) return;
                list.Add(new FontOption { Name = n, Label = string.IsNullOrEmpty(label) ? n : label });
            }
            Add(AppSettings.DefaultFontFamily, "默认：Microsoft YaHei UI / Segoe UI");
            foreach (var ex in extras) Add(ex, $"{ex}（当前）");
            try
            {
                foreach (var f in Fonts.SystemFontFamilies.OrderBy(x => x.Source, StringComparer.CurrentCultureIgnoreCase))
                    Add(f.Source, f.Source);
            }
            catch { /* 字体枚举失败不影响其它配置 */ }
            return list;
        }

        private static void SelectFont(ComboBox cb, string name)
        {
            var target = (name ?? "").Trim();
            foreach (var item in cb.Items)
            {
                if (item is FontOption o && string.Equals(o.Name, target, StringComparison.OrdinalIgnoreCase))
                {
                    cb.SelectedItem = item;
                    return;
                }
            }
            if (cb.Items.Count > 0) cb.SelectedIndex = 0;
        }

        private static string SelectedFont(ComboBox cb)
        {
            return (cb.SelectedItem as FontOption)?.Name ?? AppSettings.DefaultFontFamily;
        }

        private static double ClampSize(Slider s, double v)
        {
            v = Math.Max(s.Minimum, Math.Min(s.Maximum, v));
            return Math.Round(v * 2) / 2;
        }

        private string SelectedTheme()
        {
            if (RbThemeLight.IsChecked == true) return AppSettings.ThemeLight;
            if (RbThemeDark.IsChecked == true) return AppSettings.ThemeDark;
            return AppSettings.ThemeSystem;
        }

        private void UpdateThemeHint()
        {
            if (ThemeHint == null) return;
            var mode = SelectedTheme();
            if (mode == AppSettings.ThemeSystem)
            {
                var sys = ThemeManager.ResolveTheme(AppSettings.ThemeSystem, ThemeManager.SystemPrefersLight());
                ThemeHint.Text = $"跟随 Windows 的「应用使用浅色模式」开关自动切换（当前系统为{(sys == ThemeKind.Light ? "浅色" : "深色")}）。";
            }
            else
            {
                ThemeHint.Text = "固定使用所选明暗风格，不随系统切换。";
            }
        }

        private void Theme_Changed(object sender, RoutedEventArgs e)
        {
            if (!_ready) return;
            UpdateThemeHint();
        }

        private string SelectedRange()
        {
            if (RbRangeDay.IsChecked == true) return AppSettings.RangeDay;
            if (RbRangeMonth.IsChecked == true) return AppSettings.RangeMonth;
            if (RbRangeYear.IsChecked == true) return AppSettings.RangeYear;
            if (RbRangeCustom.IsChecked == true) return AppSettings.RangeCustom;
            if (RbRangeAll.IsChecked == true) return AppSettings.RangeAll;
            return AppSettings.RangeWeek;
        }

        private void UpdateRangeHint()
        {
            if (RangeHint == null) return;
            if (TbRangeDays != null)
                TbRangeDays.IsEnabled = SelectedRange() == AppSettings.RangeCustom;
            switch (SelectedRange())
            {
                case AppSettings.RangeCustom:
                    RangeHint.Text = "按自定义天数展示到期或已逾期任务（1–3650 天）。"; break;
                case AppSettings.RangeDay:
                    RangeHint.Text = "展示 1 天内（24 小时）到期或已逾期的任务。"; break;
                case AppSettings.RangeMonth:
                    RangeHint.Text = "展示 30 天内到期或已逾期的任务。"; break;
                case AppSettings.RangeYear:
                    RangeHint.Text = "展示 365 天内到期或已逾期的任务。"; break;
                case AppSettings.RangeAll:
                    RangeHint.Text = "完全展示所有任务（不限制到期时间）。"; break;
                default:
                    RangeHint.Text = "展示 7 天内到期或已逾期的任务（默认）。"; break;
            }
        }

        private void Range_Changed(object sender, RoutedEventArgs e)
        {
            if (TbRangeDays != null)
                TbRangeDays.IsEnabled = SelectedRange() == AppSettings.RangeCustom;
            if (!_ready) return;
            UpdateRangeHint();
        }

        private void Opacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (OpacityLabel == null) return;
            OpacityLabel.Text = $"{Math.Round(e.NewValue):0}%";
        }

        // ------------------------------------------------------------ 字体与字号

        private void Split_Changed(object sender, RoutedEventArgs e)
        {
            if (!_ready) return;
            bool split = ChkSplitTypography.IsChecked == true;
            if (split)
            {
                // 从统一设置切入分开设置：标题字号 = 内容字号 + 2.5，字体先沿用统一字体
                double content = Math.Round(SldFontSize.Value * 2) / 2;
                SldContentSize.Value = ClampSize(SldContentSize, content);
                SldTitleSize.Value = ClampSize(SldTitleSize, Math.Min(AppSettings.MaxTitleFontSize, content + AppSettings.TitleSizeOffset));
                var unifiedFont = CbFontFamily.SelectedItem;
                if (unifiedFont != null)
                {
                    CbTitleFont.SelectedItem = unifiedFont;
                    CbContentFont.SelectedItem = unifiedFont;
                }
            }
            else
            {
                // 回到统一设置：统一字号取内容字号
                SldFontSize.Value = ClampSize(SldFontSize, Math.Round(SldContentSize.Value * 2) / 2);
            }
            UpdateTypographyPanels();
        }

        private void UnifiedSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (FontSizeLabel == null) return;
            UpdateTypographyLabels();
        }

        private void SplitSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TitleSizeLabel == null) return;
            UpdateTypographyLabels();
        }

        private void UpdateTypographyPanels()
        {
            if (UnifiedPanel == null || SplitPanel == null) return;
            bool split = ChkSplitTypography.IsChecked == true;
            UnifiedPanel.Visibility = split ? Visibility.Collapsed : Visibility.Visible;
            SplitPanel.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
            TypographyHint.Text = split
                ? "标题与内容分别使用各自的字体和字号；「待办标题加粗」只改变字重，不影响字号。"
                : "统一设置时，标题字号自动比内容字号大 2.5（默认 12 / 14.5），保持主次层次；勾选上方选项后可分别设置。";
            UpdateTypographyLabels();
        }

        private void UpdateTypographyLabels()
        {
            if (FontSizeLabel == null || TitleSizeLabel == null || ContentSizeLabel == null) return;
            double unified = Math.Round(SldFontSize.Value * 2) / 2;
            double title = Math.Round(SldTitleSize.Value * 2) / 2;
            double content = Math.Round(SldContentSize.Value * 2) / 2;
            FontSizeLabel.Text = $"{unified:0.#} pt（标题 {Math.Min(AppSettings.MaxTitleFontSize, unified + AppSettings.TitleSizeOffset):0.#} pt）";
            TitleSizeLabel.Text = $"{title:0.#} pt";
            ContentSizeLabel.Text = $"{content:0.#} pt";
        }

        private void BtnBrowseDb_Click(object sender, RoutedEventArgs e) => Browse(TbDbDir, "选择数据库工作目录");

        private void BtnBrowseLog_Click(object sender, RoutedEventArgs e) => Browse(TbLogDir, "选择日志目录");

        private void Browse(System.Windows.Controls.TextBox box, string title)
        {
            try
            {
                var dlg = new OpenFolderDialog { Title = title };
                var cur = (box.Text ?? "").Trim();
                if (cur.Length > 0 && Directory.Exists(cur)) dlg.InitialDirectory = cur;
                if (dlg.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
                    box.Text = dlg.FolderName;
            }
            catch (Exception ex)
            {
                ShowError("无法打开目录选择框：" + ex.Message);
            }
        }

        private void BtnDefault_Click(object sender, RoutedEventArgs e)
        {
            TbDbDir.Text = AppSettings.DefaultDbDir;
            TbLogDir.Text = AppSettings.DefaultLogDir;
            SldOpacity.Value = AppSettings.DefaultOpacityPercent;
            RbThemeSystem.IsChecked = true;
            UpdateThemeHint();
            RbRangeWeek.IsChecked = true;
            TbRangeDays.Text = AppSettings.DefaultCustomDays.ToString();
            UpdateRangeHint();

            ChkSplitTypography.IsChecked = false;
            SelectFont(CbFontFamily, AppSettings.DefaultFontFamily);
            SelectFont(CbTitleFont, AppSettings.DefaultFontFamily);
            SelectFont(CbContentFont, AppSettings.DefaultFontFamily);
            SldFontSize.Value = ClampSize(SldFontSize, AppSettings.DefaultContentFontSize);
            SldContentSize.Value = ClampSize(SldContentSize, AppSettings.DefaultContentFontSize);
            SldTitleSize.Value = ClampSize(SldTitleSize, AppSettings.DefaultContentFontSize + AppSettings.TitleSizeOffset);
            ChkTitleBold.IsChecked = true;
            ChkStrictPomodoro.IsChecked = false;
            UpdateTypographyPanels();

            ErrText.Visibility = Visibility.Collapsed;
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            var db = (TbDbDir.Text ?? "").Trim();
            var log = (TbLogDir.Text ?? "").Trim();
            if (db.Length == 0) db = AppSettings.DefaultDbDir;
            if (log.Length == 0) log = AppSettings.DefaultLogDir;
            if (!ValidateDir(db, "数据库工作目录") || !ValidateDir(log, "日志目录")) return;
            DbDirValue = db;
            LogDirValue = log;
            ThemeValue = SelectedTheme();
            OpacityPercentValue = AppSettings.NormalizeOpacity(SldOpacity.Value);
            TimelineRangeValue = SelectedRange();
            if (TimelineRangeValue == AppSettings.RangeCustom)
            {
                if (!int.TryParse((TbRangeDays.Text ?? "").Trim(), out var days)
                    || days < AppSettings.MinCustomDays || days > AppSettings.MaxCustomDays)
                {
                    ShowError($"自定义天数需为 {AppSettings.MinCustomDays}–{AppSettings.MaxCustomDays} 之间的整数。");
                    return;
                }
                TimelineCustomDaysValue = days;
            }
            else
            {
                int.TryParse((TbRangeDays.Text ?? "").Trim(), out var d);
                TimelineCustomDaysValue = AppSettings.NormalizeCustomDays(d > 0 ? d : (int?)null);
            }

            SplitTypographyValue = ChkSplitTypography.IsChecked == true;
            FontFamilyValue = SelectedFont(CbFontFamily);
            TitleBoldValue = ChkTitleBold.IsChecked == true;
            StrictPomodoroValue = ChkStrictPomodoro.IsChecked == true;
            if (SplitTypographyValue)
            {
                TitleFontFamilyValue = SelectedFont(CbTitleFont);
                ContentFontFamilyValue = SelectedFont(CbContentFont);
                ContentFontSizeValue = AppSettings.NormalizeFontSize(SldContentSize.Value,
                    AppSettings.DefaultContentFontSize, AppSettings.MinContentFontSize, AppSettings.MaxContentFontSize);
                TitleFontSizeValue = AppSettings.NormalizeFontSize(SldTitleSize.Value,
                    ContentFontSizeValue + AppSettings.TitleSizeOffset, AppSettings.MinTitleFontSize, AppSettings.MaxTitleFontSize);
            }
            else
            {
                TitleFontFamilyValue = "";
                ContentFontFamilyValue = "";
                ContentFontSizeValue = AppSettings.NormalizeFontSize(SldFontSize.Value,
                    AppSettings.DefaultContentFontSize, AppSettings.MinContentFontSize, AppSettings.MaxContentFontSize);
                TitleFontSizeValue = Math.Min(AppSettings.MaxTitleFontSize, ContentFontSizeValue + AppSettings.TitleSizeOffset);
            }
            DialogResult = true;
        }

        /// <summary>目录必须为绝对路径，且可创建、可写入。</summary>
        private bool ValidateDir(string dir, string label)
        {
            try
            {
                if (!Path.IsPathRooted(dir))
                {
                    ShowError($"{label}需填写完整路径：{dir}");
                    return false;
                }
                Directory.CreateDirectory(dir);
                var probe = Path.Combine(dir, ".smart2to_write_test_" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch (Exception ex)
            {
                ShowError($"{label}不可用：{ex.Message}");
                return false;
            }
        }

        private void ShowError(string msg)
        {
            ErrText.Text = msg;
            ErrText.Visibility = Visibility.Visible;
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                e.Handled = true;
            }
        }
    }
}
