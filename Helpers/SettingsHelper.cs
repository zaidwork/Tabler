using System;
using System.IO;
using System.Text.Json;

namespace DoubleShoter.Helpers
{
    public class AppSettings
    {
        // Printer & System Settings
        public string PrinterName { get; set; } = string.Empty;
        public string KitchenPrinterName { get; set; } = string.Empty;
        public string BarPrinterName { get; set; } = string.Empty;
        public bool UseDirectPrinting { get; set; } = true;
        public bool AutoPrintOnPayment { get; set; } = false;
        public string SelectedCity { get; set; } = "تحديد تلقائي";
        public bool EnableSounds { get; set; } = false;
        public bool EnableHardwareAcceleration { get; set; } = true;

        // Supabase Cloud Sync & Garson Settings
        public string SupabaseUrl { get; set; } = "https://vexzurqeefkesndgpvyz.supabase.co";
        public string SupabaseAnonKey { get; set; } = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6InZleHp1cnFlZWZrZXNuZGdwdnl6Iiwicm9sZSI6ImFub24iLCJpYXQiOjE3OTQ1MzMwMjMsImV4cCI6MjExMDEwOTAyM30.z1iy8uPrJsjNqD8gtEv30brj_xwCgh4Jo9lHsH8Zff4";
        public bool AutoCloudSync { get; set; } = true;

        // Receipt Branding & Texts
        public string ReceiptShopName { get; set; } = "ROMA Cafe";
        public string ReceiptSubtitle { get; set; } = "مقهى روما - قهوة ومشروبات مميزة";
        public string ReceiptPhone { get; set; } = "";
        public string ReceiptAddress { get; set; } = "";
        public string ReceiptTaxNumber { get; set; } = "";
        public string ReceiptFooterMsg { get; set; } = "شكراً لزيارتكم! أهلاً وسهلاً بكم دائماً";
        public string ReceiptFooterSub { get; set; } = "ROMA Cafe POS System";

        // Receipt Visuals & Logo
        public bool ShowReceiptLogo { get; set; } = true;
        public string ReceiptLogoPath { get; set; } = "";
        public int ReceiptLogoSize { get; set; } = 80; // 40 - 130 px

        // Receipt Dimensions & Fonts
        public int ReceiptPaperWidth { get; set; } = 520; // 550 for full 80mm, 500 for wide 80mm, 420 for standard, 260 for 58mm
        public string ReceiptFontScale { get; set; } = "Large"; // "Normal", "Large", "ExtraLarge"
        public string ReceiptFontFamily { get; set; } = "Cairo"; // "Cairo", "Segoe UI", "Tahoma", "Arial"
        public string ReceiptFontWeight { get; set; } = "ExtraBold"; // "Normal", "Medium", "SemiBold", "Bold", "ExtraBold", "Black"
        public string ReceiptPrintDarkness { get; set; } = "VeryDark"; // "Normal", "Dark", "VeryDark", "Maximum"
        public int ReceiptPrintDpi { get; set; } = 203; // 203 DPI standard thermal resolution
        public int ReceiptItemFontSize { get; set; } = 18; // 12 - 26 px
        public int ReceiptHeaderFontSize { get; set; } = 26; // 16 - 36 px
        public int ReceiptPriceFontSize { get; set; } = 22; // 13 - 32 px
        public double ReceiptDividerThickness { get; set; } = 2.0; // 0.5 - 4.0 px
        public int ReceiptPaperPadding { get; set; } = 10; // 0 - 30 px
        public string ReceiptDividerStyle { get; set; } = "Solid"; // "Solid", "Dashed", "Dotted"

        // Receipt Element Toggles & Styling
        public bool ShowReceiptBadge { get; set; } = true;
        public string ReceiptCashierBadge { get; set; } = "🧾 فاتورة حساب";
        public bool ShowCashierName { get; set; } = true;
        public bool ShowTableNumber { get; set; } = true;
        public bool ShowOrderNumber { get; set; } = true;
        public bool ShowDateTime { get; set; } = true;
        public bool ShowItemModifiers { get; set; } = true;
        public bool ShowItemNotes { get; set; } = true;
        public bool ShowOrderNotes { get; set; } = true;
        public bool ShowItemPriceMath { get; set; } = true;
        public bool ReceiptBoldPrices { get; set; } = true;
        public bool ReceiptShowHeaderBox { get; set; } = true;
        public bool ReceiptShowFooterBox { get; set; } = true;
    }

    public static class SettingsHelper
    {
        private static readonly object _settingsLock = new();
        private static string SettingsPath => AppPaths.SettingsPath;
        private static AppSettings _current = new();

        public static AppSettings Current
        {
            get { lock (_settingsLock) return _current; }
            set { lock (_settingsLock) _current = value ?? new AppSettings(); }
        }

        static SettingsHelper()
        {
            Load();
        }

        public static void Load()
        {
            lock (_settingsLock)
            {
                try
                {
                    if (File.Exists(SettingsPath))
                    {
                        string json = File.ReadAllText(SettingsPath);
                        _current = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                    }
                    else
                    {
                        _current = new AppSettings();
                    }

                    // Automatic branding migration to ROMA Cafe
                    bool updated = false;
                    if (string.IsNullOrWhiteSpace(_current.ReceiptShopName) ||
                        _current.ReceiptShopName.Contains("OMERTA", StringComparison.OrdinalIgnoreCase) ||
                        _current.ReceiptShopName.Contains("Double", StringComparison.OrdinalIgnoreCase))
                    {
                        _current.ReceiptShopName = "ROMA Cafe";
                        updated = true;
                    }
                    if (string.IsNullOrWhiteSpace(_current.ReceiptSubtitle) ||
                        _current.ReceiptSubtitle.Contains("أوميرتا") ||
                        _current.ReceiptSubtitle.Contains("Double", StringComparison.OrdinalIgnoreCase))
                    {
                        _current.ReceiptSubtitle = "مقهى روما - قهوة ومشروبات مميزة";
                        updated = true;
                    }
                    if (string.IsNullOrWhiteSpace(_current.ReceiptFooterSub) ||
                        _current.ReceiptFooterSub.Contains("OMERTA", StringComparison.OrdinalIgnoreCase) ||
                        _current.ReceiptFooterSub.Contains("Double", StringComparison.OrdinalIgnoreCase))
                    {
                        _current.ReceiptFooterSub = "ROMA Cafe POS System";
                        updated = true;
                    }
                    if (string.IsNullOrWhiteSpace(_current.SupabaseUrl) ||
                        _current.SupabaseUrl.Contains("rktvzeuhwasnxnsvhqtj", StringComparison.OrdinalIgnoreCase) ||
                        _current.SupabaseUrl.Contains("YOUR-PROJECT", StringComparison.OrdinalIgnoreCase))
                    {
                        _current.SupabaseUrl = "https://vexzurqeefkesndgpvyz.supabase.co";
                        _current.SupabaseAnonKey = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6InZleHp1cnFlZWZrZXNuZGdwdnl6Iiwicm9sZSI6ImFub24iLCJpYXQiOjE3OTQ1MzMwMjMsImV4cCI6MjExMDEwOTAyM30.z1iy8uPrJsjNqD8gtEv30brj_xwCgh4Jo9lHsH8Zff4";
                        _current.AutoCloudSync = true;
                        updated = true;
                    }
                    if (updated)
                    {
                        SaveInternal();
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"SettingsHelper.Load error (preserving previous in-memory settings): {ex.Message}");
                }
            }
        }

        public static void Save()
        {
            lock (_settingsLock)
            {
                SaveInternal();
            }
        }

        private static void SaveInternal()
        {
            try
            {
                string? dir = Path.GetDirectoryName(SettingsPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string json = JsonSerializer.Serialize(_current, new JsonSerializerOptions { WriteIndented = true });
                string tempPath = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, SettingsPath, true);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"SettingsHelper.Save error: {ex.Message}");
            }
        }
    }
}
