using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using Quick_Sab.Models;
using Quick_Sab.Services;

namespace Quick_Sab.Converters
{
    /// <summary>ActionType -> SolidColorBrush using the colours from the configuration.</summary>
    public class ActionTypeToBrushConverter : IValueConverter
    {
        // One frozen brush per action type, rebuilt only when the configuration changes.
        // The converter runs for every suggestion row (twice) and every chip, so parsing the
        // hex string each time was a measurable part of the list refresh cost.
        private static readonly Dictionary<ActionType, Brush> Cache = new Dictionary<ActionType, Brush>();
        private static readonly object CacheLock = new object();

        static ActionTypeToBrushConverter()
        {
            ConfigService.ConfigChanged += InvalidateCache;
        }

        public static void InvalidateCache()
        {
            lock (CacheLock) Cache.Clear();
        }

        public static Brush GetBrush(ActionType type)
        {
            lock (CacheLock)
            {
                if (Cache.TryGetValue(type, out var cached)) return cached;

                var colors = ConfigService.Current?.Colors;
                string hex = null;
                if (colors != null) colors.TryGetValue(type.ToString(), out hex);
                var brush = BrushFromHex(hex, Colors.Gray);
                Cache[type] = brush;
                return brush;
            }
        }

        public static Brush BrushFromHex(string hex, Color fallback)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(hex))
                {
                    var c = (Color)ColorConverter.ConvertFromString(hex.Trim());
                    var b = new SolidColorBrush(c);
                    b.Freeze();
                    return b;
                }
            }
            catch { /* invalid colour -> fallback */ }

            var fb = new SolidColorBrush(fallback);
            fb.Freeze();
            return fb;
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is ActionType t) return GetBrush(t);
            if (value is string s && Enum.TryParse<ActionType>(s, true, out var t2)) return GetBrush(t2);
            return Brushes.Gray;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>Hex string -> Brush (preview in the configuration window).</summary>
    public class HexToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => ActionTypeToBrushConverter.BrushFromHex(value as string, Colors.Transparent);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}
