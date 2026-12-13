using System;
using System.Collections.Generic;
using System.Globalization;

namespace LittleTools.Shared
{
    /// <summary>
    /// Lightweight bilingual (zh-CN / en-US) UI localization helper.
    /// Zero external dependencies; defaults to system UI culture when preference is "auto".
    /// </summary>
    public static class UiLocalizer
    {
        private static string _preference = "auto";
        private static bool _isEnglish = ResolveIsEnglish("auto", CultureInfo.CurrentUICulture.Name);

        private static readonly Dictionary<string, string> KnownModeNamesEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "在家模式", "Home" },
            { "办公外出", "Office" },
            { "游戏模式", "Game" },
            { "长亮模式", "Always On" },
            { "省电模式", "Power Saver" },
            { "默认模式", "Default" }
        };

        private static readonly Dictionary<string, string> KnownModeSubtitlesEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "平衡性能 · 定时熄屏", "Balanced · Timed sleep" },
            { "便携省电 · 快速熄屏", "Efficient · Quick sleep" },
            { "高性能 · 防误触 · 免打扰", "High perf · DND · Guard" }
        };

        public static string Preference { get { return _preference; } }
        public static bool IsEnglish { get { return _isEnglish; } }

        public static string NormalizePreference(string pref)
        {
            if (string.Equals(pref, "en", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(pref, "en-US", StringComparison.OrdinalIgnoreCase))
            {
                return "en";
            }
            if (string.Equals(pref, "zh", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(pref, "zh-CN", StringComparison.OrdinalIgnoreCase))
            {
                return "zh";
            }
            return "auto";
        }

        public static bool ResolveIsEnglish(string pref, string cultureName)
        {
            string norm = NormalizePreference(pref);
            if (norm == "en") return true;
            if (norm == "zh") return false;
            if (string.IsNullOrEmpty(cultureName)) return false;
            return !cultureName.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        }

        public static void SetPreference(string pref)
        {
            _preference = NormalizePreference(pref);
            _isEnglish = ResolveIsEnglish(_preference, CultureInfo.CurrentUICulture.Name);
        }

        public static string T(string zh, string en)
        {
            return _isEnglish ? en : zh;
        }

        public static string TranslateModeName(string rawName, string modeId)
        {
            if (!_isEnglish) return rawName ?? "";
            if (!string.IsNullOrEmpty(rawName))
            {
                string mapped;
                if (KnownModeNamesEn.TryGetValue(rawName.Trim(), out mapped)) return mapped;
            }
            if (string.Equals(modeId, "home", StringComparison.OrdinalIgnoreCase)) return "Home";
            if (string.Equals(modeId, "office", StringComparison.OrdinalIgnoreCase)) return "Office";
            if (string.Equals(modeId, "gaming", StringComparison.OrdinalIgnoreCase)) return "Game";
            if (string.Equals(modeId, "always-on", StringComparison.OrdinalIgnoreCase)) return "Always On";
            return rawName ?? "";
        }

        public static string TranslateModeSubtitle(string rawSubtitle)
        {
            if (!_isEnglish || string.IsNullOrEmpty(rawSubtitle)) return rawSubtitle ?? "";
            string mapped;
            if (KnownModeSubtitlesEn.TryGetValue(rawSubtitle.Trim(), out mapped)) return mapped;
            return rawSubtitle
                .Replace("永不熄屏", "Never off")
                .Replace("不睡眠", "No sleep")
                .Replace("熄屏", " display")
                .Replace("睡眠", " sleep")
                .Replace("免打扰", "DND")
                .Replace("高性能", "High Perf")
                .Replace("卓越性能", "Ultimate")
                .Replace("平衡", "Balanced")
                .Replace("分钟", "m")
                .Replace("小时", "h");
        }
    }
}
