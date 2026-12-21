using System;
using System.Text;
using System.Windows.Input;
using DoubleShoter.Services;

namespace DoubleShoter.Helpers
{
    /// <summary>
    /// Detects high-speed USB/Bluetooth 1D/2D barcode scanner input globally even when Windows
    /// keyboard layout is switched to Arabic (AR), distinguishing fast laser bursts from human typing.
    /// </summary>
    public sealed class BarcodeScannerBuffer
    {
        private readonly long _maxInterKeyMs;
        private readonly StringBuilder _buffer = new();
        private long _lastCharTimestampMs = -1;
        private int _fastCharCount = 0;

        public event Action<string>? BarcodeScanned;

        public BarcodeScannerBuffer(long maxInterKeyMs = 80)
        {
            _maxInterKeyMs = Math.Max(20, maxInterKeyMs);
        }

        public void Reset()
        {
            _buffer.Clear();
            _lastCharTimestampMs = -1;
            _fastCharCount = 0;
        }

        /// <summary>
        /// Feeds a character with a monotonic millisecond timestamp (testable without wall-clock flakiness).
        /// </summary>
        public bool FeedChar(char ch, long timestampMs)
        {
            if (char.IsControl(ch)) return false;

            if (_lastCharTimestampMs >= 0 && (timestampMs - _lastCharTimestampMs) > _maxInterKeyMs)
            {
                Reset();
            }

            if (_lastCharTimestampMs >= 0 && (timestampMs - _lastCharTimestampMs) <= _maxInterKeyMs)
            {
                _fastCharCount++;
            }

            _buffer.Append(ch);
            _lastCharTimestampMs = timestampMs;

            // Cap buffer length to prevent runaway memory if someone holds a key down
            if (_buffer.Length > 48)
            {
                Reset();
            }

            return true;
        }

        /// <summary>
        /// Completes a scan when Enter/Return is received within the scanner burst window.
        /// Returns true if a valid ROMA card barcode was detected and dispatched.
        /// </summary>
        public bool FeedEnter(long timestampMs)
        {
            if (_buffer.Length < 6 || _lastCharTimestampMs < 0 || (timestampMs - _lastCharTimestampMs) > (_maxInterKeyMs * 2))
            {
                Reset();
                return false;
            }

            // Require at least 4 rapid consecutive scanner keystrokes so slow manual typing never hijacks Enter
            if (_fastCharCount < 4)
            {
                Reset();
                return false;
            }

            string raw = _buffer.ToString();
            Reset();

            string normalized = LoyaltyService.NormalizeCardCode(raw);
            if (!string.IsNullOrEmpty(normalized))
            {
                BarcodeScanned?.Invoke(normalized);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Maps physical WPF virtual Key directly to ASCII barcode characters regardless of active
        /// Windows keyboard layout (fixes Arabic layout sending ق/ة instead of R/M on USB scanners!).
        /// </summary>
        public static char? MapPhysicalKeyToBarcodeChar(Key key)
        {
            if (key >= Key.A && key <= Key.Z)
            {
                return (char)('A' + (key - Key.A));
            }
            if (key >= Key.D0 && key <= Key.D9)
            {
                return (char)('0' + (key - Key.D0));
            }
            if (key >= Key.NumPad0 && key <= Key.NumPad9)
            {
                return (char)('0' + (key - Key.NumPad0));
            }
            if (key == Key.OemMinus || key == Key.Subtract)
            {
                return '-';
            }
            return null;
        }
    }
}
