using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace DesktopMemo
{
    /// <summary>
    /// 单个任务的外观设置（本地显示用，保存在 widget_state.json，不写回 Markdown 看板）。
    /// 未设置时按原有规则：颜色随剩余时间变化、仅截止前 5 分钟呼吸高亮。
    /// </summary>
    public class TaskStyle
    {
        /// <summary>自定义强调色（#RRGGBB）；null/空 = 默认（按剩余时间自动配色）。</summary>
        public string Color { get; set; }

        /// <summary>高亮：null = 按时间自动（截止前 5 分钟）；true = 手动常亮；false = 关闭高亮。</summary>
        public bool? Highlight { get; set; }

        [JsonIgnore]
        public bool IsEmpty => TaskStylePalette.NormalizeColor(Color) == null && !Highlight.HasValue;
    }

    /// <summary>颜色与高亮的可选值与画刷工具（界面、大纲、自检共用）。</summary>
    public static class TaskStylePalette
    {
        public static readonly (string Name, string Hex)[] Colors =
        {
            ("红色", "#FF6161"),
            ("橙色", "#FFAB4A"),
            ("黄色", "#FFD666"),
            ("绿色", "#52D273"),
            ("青色", "#36CFC9"),
            ("蓝色", "#5AA9FF"),
            ("紫色", "#B37FEB"),
            ("粉色", "#FF85C0"),
            ("灰色", "#9AA4B2"),
        };

        /// <summary>颜色名称（调色板内按中文名，否则返回十六进制）。</summary>
        public static string NameOf(string hex)
        {
            var n = NormalizeColor(hex);
            if (n == null) return "默认";
            foreach (var c in Colors) if (c.Hex == n) return c.Name;
            return n;
        }

        /// <summary>规范化为 #RRGGBB；无法解析返回 null。支持 #RGB / #RRGGBB（带不带 # 均可）。</summary>
        public static string NormalizeColor(string hex)
        {
            var s = (hex ?? "").Trim();
            if (s.StartsWith("#")) s = s.Substring(1);
            if (s.Length == 3) s = new string(new[] { s[0], s[0], s[1], s[1], s[2], s[2] });
            if (s.Length != 6) return null;
            if (!int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return null;
            return "#" + v.ToString("X6");
        }

        public static Color? ParseColor(string hex)
        {
            var n = NormalizeColor(hex);
            if (n == null) return null;
            int v = int.Parse(n.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        }

        private static readonly Dictionary<int, Brush> BrushCache = new Dictionary<int, Brush>();
        private static readonly object Gate = new object();

        public static Brush BrushOf(string hex)
        {
            var c = ParseColor(hex);
            return c.HasValue ? BrushOf(c.Value) : null;
        }

        public static Brush BrushOf(Color c)
        {
            int key = (c.R << 16) | (c.G << 8) | c.B;
            lock (Gate)
            {
                if (BrushCache.TryGetValue(key, out var b)) return b;
                b = new SolidColorBrush(c);
                b.Freeze();
                BrushCache[key] = b;
                return b;
            }
        }

        /// <summary>按 amountA 的比例混合 a 与 b（0 = 全 b，1 = 全 a）。</summary>
        public static Color Blend(Color a, Color b, double amountA)
        {
            double t = Math.Max(0, Math.Min(1, amountA));
            return Color.FromRgb(
                (byte)Math.Round(a.R * t + b.R * (1 - t)),
                (byte)Math.Round(a.G * t + b.G * (1 - t)),
                (byte)Math.Round(a.B * t + b.B * (1 - t)));
        }
    }
}
