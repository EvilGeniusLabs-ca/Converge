using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia.Media;

namespace Converge.Services
{
    // The fixed-width fonts installed on this machine, for the terminal's font
    // (appearance.md: SSH) - a terminal needs every character the same width. A font
    // counts when a narrow and a wide letter take the same space. Worked out once,
    // the first time the editor asks.
    public static class FixedWidthFonts
    {
        private static readonly Lazy<IReadOnlyList<string>> List = new(Find);

        public static IReadOnlyList<string> Installed => List.Value;

        private static IReadOnlyList<string> Find()
        {
            var fonts = new List<string>();
            try
            {
                foreach (var family in FontManager.Current.SystemFonts)
                {
                    if (IsFixedWidth(family))
                        fonts.Add(family.Name);
                }
            }
            catch (Exception ex)
            {
                // No list rather than no editor: the default font still works
                Serilog.Log.Debug(ex, "Could not list the installed fonts");
            }
            return fonts.Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static bool IsFixedWidth(FontFamily family)
        {
            try
            {
                var typeface = new Typeface(family);
                // A family the system cannot load falls back to another font; that
                // one's width says nothing about this one
                if (!FontManager.Current.TryGetGlyphTypeface(typeface, out _))
                    return false;
                double Width(string text) =>
                    new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 20, null).WidthIncludingTrailingWhitespace;
                var narrow = Width("iiiiiiiiii");
                return narrow > 0 && Math.Abs(narrow - Width("WWWWWWWWWW")) < 0.5;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
