using System;

namespace TeklaDrawer
{
    /// <summary>
    /// GOST 2.304 fonts used by the Tekla Russia environment, plus diameter-sign helpers.
    /// </summary>
    public static class DrawingFonts
    {
        public const string GostTypeA = "GOST type A";
        public const string GostTypeB = "GOST type B";
        public const string Gost2304TypeA = "GOST 2.304 type A";
        public const string Gost2304TypeB = "GOST 2.304-81 type A";
        public const string IsoCpeur = "ISOCPEUR";
        public const double DefaultMarkHeightMm = 3.5;
        public const char DiameterSign = '\u00D8';
        public const string DiameterSignText = "\u00D8";

        public static string Resolve(string inheritedFontName)
        {
            if (IsGostFont(inheritedFontName))
                return inheritedFontName.Trim();
            return GostTypeA;
        }

        public static bool IsGostFont(string fontName)
        {
            if (string.IsNullOrWhiteSpace(fontName))
                return false;

            string name = fontName.Trim();
            if (string.Equals(name, "Arial", StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.Equals(name, "Segoe UI", StringComparison.OrdinalIgnoreCase))
                return false;

            return name.IndexOf("GOST", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("GOST 2.304", StringComparison.OrdinalIgnoreCase) >= 0
                || string.Equals(name, IsoCpeur, StringComparison.OrdinalIgnoreCase)
                || name.IndexOf("ISOCPEUR", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static string FormatHoleMark(int count, double diameter)
        {
            return count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " отв. "
                + DiameterSignText
                + FormatDiameter(diameter);
        }

        public static string FormatDiameter(double diameter)
        {
            if (Math.Abs(diameter - Math.Round(diameter)) < 1e-6)
                return ((int)Math.Round(diameter)).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return diameter.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        }

        public static bool ContainsDiameterSign(string text)
        {
            return !string.IsNullOrEmpty(text) && text.IndexOf(DiameterSign) >= 0;
        }
    }
}
