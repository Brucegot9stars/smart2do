using System;
using System.Windows;
using System.Windows.Media;

namespace DesktopMemo
{
    /// <summary>
    /// 字体 / 字号配置到应用资源的桥梁：把用户设置换算为待办卡片使用的字体族、字号、行高与字重，
    /// 写入 Application.Resources，供 XAML 通过 DynamicResource 实时取用。
    /// </summary>
    public static class Typography
    {
        public const string KeyTitleFontFamily = "TaskTitleFontFamily";
        public const string KeyContentFontFamily = "TaskContentFontFamily";
        public const string KeyTitleFontSize = "TaskTitleFontSize";
        public const string KeyContentFontSize = "TaskContentFontSize";
        public const string KeyMetaFontSize = "TaskMetaFontSize";
        public const string KeyDateColumnWidth = "TaskDateColumnWidth";
        public const string KeyTimeFontSize = "TaskTimeFontSize";
        public const string KeyTitleLineHeight = "TaskTitleLineHeight";
        public const string KeyContentLineHeight = "TaskContentLineHeight";
        public const string KeyTitleFontWeight = "TaskTitleFontWeight";

        /// <summary>按当前配置刷新全部字体相关资源；配置保存或启动时调用。</summary>
        public static void Apply()
        {
            var res = Application.Current != null ? Application.Current.Resources : null;
            if (res == null) return;

            double content = AppSettings.CurrentContentFontSize;
            double title = AppSettings.CurrentTitleFontSize;

            res[KeyTitleFontFamily] = ToFontFamily(AppSettings.CurrentTitleFontFamily);
            res[KeyContentFontFamily] = ToFontFamily(AppSettings.CurrentContentFontFamily);
            double meta = HalfStep(content + 1.0);                          // 日期 / 元信息略大于正文（默认 13）
            res[KeyTitleFontSize] = title;
            res[KeyContentFontSize] = content;
            res[KeyMetaFontSize] = meta;
            // 时间线左侧日期列宽：容纳 yyyy-MM-dd（按字号推算，等宽/中文字体都留有余量）
            res[KeyDateColumnWidth] = Math.Ceiling(meta * 6.0) + 1;
            res[KeyTimeFontSize] = Math.Max(7.0, HalfStep(content - 0.5));  // 时间略小于正文（默认 9）
            res[KeyTitleLineHeight] = HalfStep(title * 1.5);                // 默认 14.5 → 21.5
            res[KeyContentLineHeight] = HalfStep(content * 1.5);            // 默认 12 → 18
            res[KeyTitleFontWeight] = AppSettings.CurrentTitleBold ? FontWeights.Bold : FontWeights.Normal;
        }

        /// <summary>把字体配置串转为 FontFamily；空值或非法时回退默认字体。</summary>
        public static FontFamily ToFontFamily(string spec)
        {
            try
            {
                return new FontFamily(string.IsNullOrWhiteSpace(spec) ? AppSettings.DefaultFontFamily : spec.Trim());
            }
            catch
            {
                return new FontFamily(AppSettings.DefaultFontFamily);
            }
        }

        private static double HalfStep(double v)
        {
            return Math.Round(v * 2) / 2;
        }
    }
}
