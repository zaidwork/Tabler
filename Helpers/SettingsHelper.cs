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
        public string SupabaseUrl { get; set; } = "https://YOUR-PROJECT.supabase.co";
        public string SupabaseAnonKey { get; set; } = "YOUR_SUPABASE_ANON_KEY";
        public bool AutoCloudSync { get; set; } = false;

        // Receipt Branding & Texts
        public string ReceiptShopName { get; set; } = "OMERTA Cafe";
        public string ReceiptSubtitle { get; set; } = "مقهى أوميرتا - قهوة ومشروبات مميزة";
        public string ReceiptPhone { get; set; } = "";
        public string ReceiptAddress { get; set; } = "";
        public string ReceiptTaxNumber { get; set; } = "";
        public string ReceiptFooterMsg { get; set; } = "شكراً لزيارتكم! أهلاً وسهلاً بكم دائماً";
        public string ReceiptFooterSub { get; set; } = "OMERTA Cafe POS System";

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
        private static readonly string SettingsPath = AppPaths.SettingsPath;
        private static AppSettings _current = new();

        public static AppSettings Current
        {
            get => _current;
            set => _current = value;
        }

        static SettingsHelper()
        {
            Load();
        }

        public static void Load()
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
            }
            catch
            {
                _current = new AppSettings();
            }
        }

        public static void Save()
        {
            try
            {
                string json = JsonSerializer.Serialize(_current, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(SettingsPath, json);
            }
            catch
            {
                // Ignore errors to prevent crash
            }
        }
    }
}
