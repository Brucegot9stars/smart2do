using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace DesktopMemo
{
    /// <summary>
    /// 应用级配置（数据库工作目录 / 日志目录 / 窗口透明度 / 明暗风格）。
    /// 配置文件固定保存在 %USERPROFILE%\.smart2do\settings.json，避免“改了目录后找不到配置”。
    /// 目录留空表示使用默认值；主题缺省跟随系统；透明度缺省 100%。
    /// </summary>
    public class AppSettings
    {
        public const double MinOpacityPercent = 40;
        public const double DefaultOpacityPercent = 100;
        public const string ThemeSystem = "system";
        public const string ThemeLight = "light";
        public const string ThemeDark = "dark";

        // 时间轴到期范围：日 / 周 / 月 / 年 / 自定义天数 / 全部（默认 周）
        public const string RangeDay = "day";
        public const string RangeWeek = "week";
        public const string RangeMonth = "month";
        public const string RangeYear = "year";
        public const string RangeCustom = "custom";
        public const string RangeAll = "all";
        public const int DefaultCustomDays = 14;
        public const int MinCustomDays = 1;
        public const int MaxCustomDays = 3650;

        // 字体 / 字号默认值：内容 12、标题比内容大 2.5（14.5），标题默认加粗
        public const string DefaultFontFamily = "Microsoft YaHei UI, Segoe UI";
        public const double DefaultContentFontSize = 12;
        public const double MinContentFontSize = 7;
        public const double MaxContentFontSize = 20;
        public const double MinTitleFontSize = 8;
        public const double MaxTitleFontSize = 32;
        public const double TitleSizeOffset = 2.5;

        public string DbDir { get; set; }
        public string LogDir { get; set; }

        /// <summary>窗口不透明度百分比（40–100，默认 100）；数值越小越透明。</summary>
        public double? OpacityPercent { get; set; }

        /// <summary>明暗风格：system（跟随系统）/ light / dark；默认 system。</summary>
        public string Theme { get; set; }

        /// <summary>统一字体（未设置回退 DefaultFontFamily）。</summary>
        public string FontFamily { get; set; }

        /// <summary>分开设置时的标题字体；空表示跟随统一字体。</summary>
        public string TitleFontFamily { get; set; }

        /// <summary>分开设置时的内容字体；空表示跟随统一字体。</summary>
        public string ContentFontFamily { get; set; }

        /// <summary>内容字号（也是统一字号的基准），缺省 12。</summary>
        public double? ContentFontSize { get; set; }

        /// <summary>分开设置时的标题字号；统一模式下标题 = 内容字号 + 2.5。</summary>
        public double? TitleFontSize { get; set; }

        /// <summary>是否标题与内容分开设置字体和字号；默认 false（统一设置）。</summary>
        public bool? SplitTypography { get; set; }

        /// <summary>待办标题是否加粗；默认 true。</summary>
        public bool? TitleBold { get; set; }

        /// <summary>时间轴到期范围：day / week / month / year / custom / all；默认 week（一周内到期或已逾期）。</summary>
        public string TimelineRange { get; set; }

        /// <summary>自定义时间轴范围的天数（1–3650，默认 14）；仅 TimelineRange 为 custom 时生效。</summary>
        public int? TimelineCustomDays { get; set; }

        /// <summary>
        /// 番茄计数严厉模式；默认 false（关闭，缺省按有效工时每 25min 折算）。
        /// 开启后：计时段未满 25min 被中断（暂停 / 切换任务 / 重置 / 取消）不记录番茄数；
        /// 未满 25min 但任务被完成（停止 / 标记已完成）仍按实际有效工时记录。
        /// </summary>
        public bool? StrictPomodoro { get; set; }

        /// <summary>
        /// 任务编辑页面「空项不展示」；默认 false（展示全部项）。
        /// 开启后仅展示必填项（事项 / 截止）与当前有内容的可选项；在任务编辑对话框底部勾选后记住。
        /// </summary>
        public bool? HideEmptyTaskFields { get; set; }

        /// <summary>设置与窗口状态固定存放的目录（%USERPROFILE%\.smart2do）。</summary>
        public static string SettingsDir => TaskBoard.RuntimeDataDir();

        public static string SettingsPath => Path.Combine(SettingsDir, "settings.json");

        /// <summary>数据库默认工作目录：%USERPROFILE%\.smart2do</summary>
        public static string DefaultDbDir => SqliteStore.DefaultWorkingDir();

        /// <summary>日志默认目录：%USERPROFILE%\.smart2do</summary>
        public static string DefaultLogDir => TaskBoard.RuntimeDataDir();

        private static AppSettings _current = new AppSettings();

        /// <summary>当前生效的数据库工作目录。</summary>
        public static string CurrentDbDir => ResolveDir(_current.DbDir, DefaultDbDir);

        /// <summary>当前生效的日志目录。</summary>
        public static string CurrentLogDir => ResolveDir(_current.LogDir, DefaultLogDir);

        /// <summary>当前数据库文件完整路径。</summary>
        public static string CurrentDbPath => Path.Combine(CurrentDbDir, SqliteStore.DefaultDbFileName);

        /// <summary>当前生效的窗口不透明度百分比（40–100）。</summary>
        public static double CurrentOpacityPercent => NormalizeOpacity(_current.OpacityPercent);

        /// <summary>当前生效的窗口不透明度系数（0.40–1.0）。</summary>
        public static double CurrentOpacityFactor => OpacityFactor(CurrentOpacityPercent);

        /// <summary>当前生效的明暗风格设置项（system / light / dark）。</summary>
        public static string CurrentTheme => NormalizeTheme(_current.Theme);

        /// <summary>是否标题与内容分开设置字体 / 字号。</summary>
        public static bool CurrentSplitTypography => _current.SplitTypography ?? false;

        /// <summary>待办标题是否加粗（默认 true）。</summary>
        public static bool CurrentTitleBold => _current.TitleBold ?? true;

        /// <summary>当前生效的时间轴到期范围（day / week / month / year / all，默认 week）。</summary>
        public static string CurrentTimelineRange => NormalizeTimelineRange(_current.TimelineRange);

        /// <summary>当前生效的自定义天数（1–3650，默认 14）。</summary>
        public static int CurrentTimelineCustomDays => NormalizeCustomDays(_current.TimelineCustomDays);

        /// <summary>番茄计数严厉模式（默认关闭）。</summary>
        public static bool CurrentStrictPomodoro => _current.StrictPomodoro ?? false;

        /// <summary>任务编辑页面「空项不展示」（默认 false，即默认展示全部项）。</summary>
        public static bool CurrentHideEmptyTaskFields => _current.HideEmptyTaskFields ?? false;

        /// <summary>时间轴范围对应的显示窗口；all 返回 null 表示不限制（全部展示）；custom 按自定义天数。</summary>
        public static TimeSpan? TimelineRangeWindow(string range, int? customDays = null)
        {
            switch (NormalizeTimelineRange(range))
            {
                case RangeDay: return TimeSpan.FromDays(1);
                case RangeMonth: return TimeSpan.FromDays(30);
                case RangeYear: return TimeSpan.FromDays(365);
                case RangeCustom: return TimeSpan.FromDays(NormalizeCustomDays(customDays));
                case RangeAll: return null;
                default: return TimeSpan.FromDays(7);
            }
        }

        /// <summary>时间轴范围规范化：仅接受 day / week / month / year / custom / all，其余回退 week（默认）。</summary>
        public static string NormalizeTimelineRange(string range)
        {
            var r = (range ?? "").Trim().ToLowerInvariant();
            return r == RangeDay || r == RangeMonth || r == RangeYear || r == RangeCustom || r == RangeAll ? r : RangeWeek;
        }

        /// <summary>自定义天数规范化：夹在 1–3650，非法值回退默认 14。</summary>
        public static int NormalizeCustomDays(int? days)
        {
            if (!days.HasValue) return DefaultCustomDays;
            return Math.Max(MinCustomDays, Math.Min(MaxCustomDays, days.Value));
        }

        /// <summary>统一字体（空值回退默认字体）。</summary>
        public static string CurrentFontFamily => NormalizeFontFamily(_current.FontFamily);

        /// <summary>当前生效的标题字体：分开设置且填了标题字体则用之，否则跟随统一字体。</summary>
        public static string CurrentTitleFontFamily
        {
            get
            {
                var split = NormalizeFontName(_current.TitleFontFamily);
                return CurrentSplitTypography && split.Length > 0 ? split : CurrentFontFamily;
            }
        }

        /// <summary>当前生效的内容字体：分开设置且填了内容字体则用之，否则跟随统一字体。</summary>
        public static string CurrentContentFontFamily
        {
            get
            {
                var split = NormalizeFontName(_current.ContentFontFamily);
                return CurrentSplitTypography && split.Length > 0 ? split : CurrentFontFamily;
            }
        }

        /// <summary>当前生效的内容字号（7–20，0.5 步进，默认 12）。</summary>
        public static double CurrentContentFontSize =>
            NormalizeFontSize(_current.ContentFontSize, DefaultContentFontSize, MinContentFontSize, MaxContentFontSize);

        /// <summary>当前生效的标题字号：分开设置取标题字号，统一模式为内容字号 + 2.5。</summary>
        public static double CurrentTitleFontSize
        {
            get
            {
                double content = CurrentContentFontSize;
                if (!CurrentSplitTypography)
                    return Math.Min(MaxTitleFontSize, content + TitleSizeOffset);
                return NormalizeFontSize(_current.TitleFontSize,
                    Math.Min(MaxTitleFontSize, content + TitleSizeOffset), MinTitleFontSize, MaxTitleFontSize);
            }
        }

        /// <summary>读取固定位置的配置文件；不存在或格式错误时回退默认值。首次运行会迁移旧目录中的配置。</summary>
        public static void Load()
        {
            var oldDir = TaskBoard.LegacyRuntimeDataDir();
            if (!string.IsNullOrEmpty(oldDir))
                MigrateSettingsFile(Path.Combine(oldDir, "settings.json"), SettingsPath, oldDir);
            _current = ReadFile(SettingsPath);
        }

        /// <summary>
        /// 把旧版 settings.json 迁移到新位置：目标已存在则不覆盖；
        /// 旧配置里的日志目录若仍是旧默认目录则清空（null），使其跟随新的默认日志目录。
        /// </summary>
        public static bool MigrateSettingsFile(string oldPath, string newPath, string legacyLogDir)
        {
            try
            {
                if (string.IsNullOrEmpty(oldPath) || string.IsNullOrEmpty(newPath)) return false;
                if (File.Exists(newPath) || !File.Exists(oldPath)) return false;
                var legacy = ReadFile(oldPath);
                if (!string.IsNullOrWhiteSpace(legacy.LogDir) && !string.IsNullOrWhiteSpace(legacyLogDir)
                    && string.Equals(legacy.LogDir.Trim().TrimEnd('\\', '/'),
                        legacyLogDir.Trim().TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                {
                    legacy.LogDir = null;
                }
                var dir = Path.GetDirectoryName(newPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(newPath, JsonSerializer.Serialize(legacy, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>保存配置（空目录表示使用默认目录；主题/透明度/字体字号缺省按默认值；严厉模式默认关闭）。</summary>
        public static void Save(string dbDir, string logDir, double? opacityPercent = null, string theme = null,
            string fontFamily = null, string titleFontFamily = null, string contentFontFamily = null,
            double? contentFontSize = null, double? titleFontSize = null, bool? splitTypography = null, bool? titleBold = null,
            string timelineRange = null, int? timelineCustomDays = null, bool? strictPomodoro = null, bool? hideEmptyTaskFields = null)
        {
            WriteFile(SettingsPath, dbDir, logDir, opacityPercent, theme,
                fontFamily, titleFontFamily, contentFontFamily, contentFontSize, titleFontSize, splitTypography, titleBold,
                timelineRange, timelineCustomDays, strictPomodoro, hideEmptyTaskFields);
            _current = ReadFile(SettingsPath);
        }

        /// <summary>仅更新任务编辑页面的「空项不展示」并保存（保留其余配置）。</summary>
        public static void SaveHideEmptyTaskFields(bool hideEmpty)
        {
            WriteFile(SettingsPath, _current.DbDir, _current.LogDir, _current.OpacityPercent ?? DefaultOpacityPercent,
                NormalizeTheme(_current.Theme),
                _current.FontFamily, _current.TitleFontFamily, _current.ContentFontFamily,
                _current.ContentFontSize, _current.TitleFontSize, _current.SplitTypography, _current.TitleBold,
                _current.TimelineRange, _current.TimelineCustomDays, _current.StrictPomodoro, hideEmpty);
            _current = ReadFile(SettingsPath);
        }

        /// <summary>仅更新明暗风格并保存（保留目录、透明度、字体字号等其余配置），用于标题栏快捷开关。</summary>
        public static void SaveTheme(string theme)
        {
            var normalized = NormalizeTheme(theme);
            WriteFile(SettingsPath, _current.DbDir, _current.LogDir, _current.OpacityPercent ?? DefaultOpacityPercent, normalized,
                _current.FontFamily, _current.TitleFontFamily, _current.ContentFontFamily,
                _current.ContentFontSize, _current.TitleFontSize, _current.SplitTypography, _current.TitleBold,
                _current.TimelineRange, _current.TimelineCustomDays, _current.StrictPomodoro,
                _current.HideEmptyTaskFields);
            _current = ReadFile(SettingsPath);
        }

        /// <summary>目录留空时回退到默认目录；去掉首尾空白。</summary>
        public static string ResolveDir(string configured, string fallback)
        {
            return string.IsNullOrWhiteSpace(configured) ? fallback : configured.Trim();
        }

        /// <summary>给定数据库工作目录，返回数据库文件路径（空值按默认目录）。</summary>
        public static string DbPathFor(string dbDir)
        {
            return Path.Combine(ResolveDir(dbDir, DefaultDbDir), SqliteStore.DefaultDbFileName);
        }

        /// <summary>透明度百分比规范化并夹到 40–100；非法值回退 100。</summary>
        public static double NormalizeOpacity(double? percent)
        {
            if (!percent.HasValue || double.IsNaN(percent.Value) || double.IsInfinity(percent.Value)) return DefaultOpacityPercent;
            return Math.Max(MinOpacityPercent, Math.Min(DefaultOpacityPercent, percent.Value));
        }

        /// <summary>透明度百分比换算为 WPF 不透明度系数（0.40–1.0）。</summary>
        public static double OpacityFactor(double percent)
        {
            return NormalizeOpacity(percent) / 100.0;
        }

        /// <summary>明暗风格规范化：仅接受 system / light / dark，其余回退 system（跟随系统）。</summary>
        public static string NormalizeTheme(string theme)
        {
            var t = (theme ?? "").Trim().ToLowerInvariant();
            return t == ThemeLight || t == ThemeDark ? t : ThemeSystem;
        }

        /// <summary>统一字体规范化：留空回退默认字体（Microsoft YaHei UI / Segoe UI）。</summary>
        public static string NormalizeFontFamily(string family)
        {
            var s = (family ?? "").Trim();
            return s.Length == 0 ? DefaultFontFamily : s;
        }

        /// <summary>分开设置时的字体名规范化：仅去空白，空串表示跟随统一字体。</summary>
        public static string NormalizeFontName(string family)
        {
            return (family ?? "").Trim();
        }

        /// <summary>字号规范化：非法值回退 fallback，夹在 [min, max]，按 0.5 步进取整。</summary>
        public static double NormalizeFontSize(double? size, double fallback, double min, double max)
        {
            double v = size.HasValue && !double.IsNaN(size.Value) && !double.IsInfinity(size.Value) ? size.Value : fallback;
            v = Math.Max(min, Math.Min(max, v));
            return Math.Round(v * 2) / 2;
        }

        /// <summary>从指定文件读取配置；失败返回空配置（即全部使用默认值）。</summary>
        public static AppSettings ReadFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    var s = JsonSerializer.Deserialize<AppSettings>(
                        File.ReadAllText(path, Encoding.UTF8),
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (s != null) return s;
                }
            }
            catch { /* 配置损坏不影响启动，回退默认 */ }
            return new AppSettings();
        }

        /// <summary>把配置写入指定文件（空白目录存为 null，即使用默认值）。</summary>
        public static void WriteFile(string path, string dbDir, string logDir, double? opacityPercent = null, string theme = null,
            string fontFamily = null, string titleFontFamily = null, string contentFontFamily = null,
            double? contentFontSize = null, double? titleFontSize = null, bool? splitTypography = null, bool? titleBold = null,
            string timelineRange = null, int? timelineCustomDays = null, bool? strictPomodoro = null, bool? hideEmptyTaskFields = null)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            double contentSize = NormalizeFontSize(contentFontSize, DefaultContentFontSize, MinContentFontSize, MaxContentFontSize);
            double titleSize = NormalizeFontSize(titleFontSize,
                Math.Min(MaxTitleFontSize, contentSize + TitleSizeOffset), MinTitleFontSize, MaxTitleFontSize);
            var data = new AppSettings
            {
                DbDir = string.IsNullOrWhiteSpace(dbDir) ? null : dbDir.Trim(),
                LogDir = string.IsNullOrWhiteSpace(logDir) ? null : logDir.Trim(),
                OpacityPercent = NormalizeOpacity(opacityPercent),
                Theme = NormalizeTheme(theme),
                FontFamily = NormalizeFontFamily(fontFamily),
                TitleFontFamily = NullIfBlank(NormalizeFontName(titleFontFamily)),
                ContentFontFamily = NullIfBlank(NormalizeFontName(contentFontFamily)),
                ContentFontSize = contentSize,
                TitleFontSize = titleSize,
                SplitTypography = splitTypography ?? false,
                TitleBold = titleBold ?? true,
                TimelineRange = NormalizeTimelineRange(timelineRange),
                TimelineCustomDays = NormalizeCustomDays(timelineCustomDays),
                StrictPomodoro = strictPomodoro ?? false,
                HideEmptyTaskFields = hideEmptyTaskFields ?? false,
            };
            File.WriteAllText(path, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        }

        private static string NullIfBlank(string s)
        {
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }
    }
}
