using System;
using System.Globalization;
using System.Text;

namespace DoubleShoter.Helpers
{
    public static class NumberParser
    {
        /// <summary>
        /// Normalizes Arabic-Indic (٠-٩) and Persian (۰-۹) digits to standard ASCII digits (0-9).
        /// </summary>
        public static string NormalizeDigits(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;

            var sb = new StringBuilder(input.Length);
            foreach (char c in input)
            {
                if (c >= '٠' && c <= '٩')
                {
                    sb.Append((char)('0' + (c - '٠')));
                }
                else if (c >= '۰' && c <= '۹')
                {
                    sb.Append((char)('0' + (c - '۰')));
                }
                else if (c == '٫' || c == '،') // Arabic decimal/comma separators
                {
                    sb.Append('.');
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString().Trim();
        }

        /// <summary>
        /// Parses a string representing a double value safely, supporting both dot '.' and comma ',' decimal separators and Arabic numerals.
        /// </summary>
        public static bool TryParseDouble(string? input, out double value)
        {
            value = 0.0;
            if (string.IsNullOrWhiteSpace(input)) return false;

            string cleaned = NormalizeDigits(input);

            // Try InvariantCulture (e.g. "12.34")
            if (double.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out value))
            {
                return true;
            }

            // Try CurrentCulture (e.g. "12,34" in Arabic/German Windows settings)
            if (double.TryParse(cleaned, NumberStyles.Any, CultureInfo.CurrentCulture, out value))
            {
                return true;
            }

            // Fallback 1: Replace comma with dot and parse as InvariantCulture
            string normDot = cleaned.Replace(',', '.');
            if (double.TryParse(normDot, NumberStyles.Any, CultureInfo.InvariantCulture, out value))
            {
                return true;
            }

            // Fallback 2: Replace dot with comma and parse as CurrentCulture
            string normComma = cleaned.Replace('.', ',');
            if (double.TryParse(normComma, NumberStyles.Any, CultureInfo.CurrentCulture, out value))
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Parses a string representing an integer safely, supporting Arabic and Persian numerals.
        /// </summary>
        public static bool TryParseInt(string? input, out int value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(input)) return false;

            string cleaned = NormalizeDigits(input);

            if (int.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return true;
            }

            if (int.TryParse(cleaned, NumberStyles.Integer, CultureInfo.CurrentCulture, out value))
            {
                return true;
            }

            // If it contains a decimal point like "1.0", try parsing as double and casting
            if (TryParseDouble(cleaned, out double dVal))
            {
                value = (int)Math.Round(dVal);
                return true;
            }

            return false;
        }
    }
}

