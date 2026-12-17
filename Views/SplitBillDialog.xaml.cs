using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DoubleShoter.DataAccess;
using DoubleShoter.Models;
using DoubleShoter.ViewModels;
using DoubleShoter.Helpers;

namespace DoubleShoter.Views
{
    public partial class SplitBillDialog : Window
    {
        private readonly Table _table;
        private readonly Order _order;
        private readonly int _cashierId;
        private readonly string _cashierName;
        private readonly double _originalTotal;

        private List<SplitBillItem> _splitItems = new();

        public SplitBillDialog(Table table, Order order, int cashierId)
        {
            InitializeComponent();
            _table = table;
            _order = order;
            _cashierId = cashierId;
            _originalTotal = order.Total;

            // Fetch cashier username
            var user = DatabaseHelper.GetUsers().FirstOrDefault(u => u.Id == cashierId);
            _cashierName = user?.Username ?? "كاشير";

            HeaderTextBlock.Text = _table.IsTakeaway
                ? $"تقسيم الفاتورة - طلب سفري #{_order.Id}"
                : $"تقسيم الفاتورة - طاولة {_table.Number}";
            OrderTotalTextBlock.Text = $"{_originalTotal:F2} ₪";

            LoadItems();
        }

        private void LoadItems()
        {
            try
            {
                var items = JsonSerializer.Deserialize<List<OrderItem>>(_order.ItemsJson) ?? new List<OrderItem>();
                // Filter out previous virtual/partial payment items (where ProductId <= 0) from selection list
                _splitItems = items.Where(item => item.ProductId > 0).Select(item => new SplitBillItem(item, UpdateTotals)).ToList();
                ItemsListView.ItemsSource = _splitItems;
                UpdateTotals();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء تحميل عناصر الفاتورة: {ex.Message}");
            }
        }

        private void UpdateTotals()
        {
            if (SplitTabControl == null) return;

            double selectedTotal = 0;
            if (SplitTabControl.SelectedIndex == 0)
            {
                // Mode 0: Split by Items (apply proportional discount if parent order has a discount)
                double rawSelected = _splitItems.Where(i => i.IsSelected).Sum(i => i.TotalPrice);
                double rawAll = _splitItems.Sum(i => i.Price * i.MaxQuantity);
                double propDiscount = (_order.Discount > 0 && rawAll > 0)
                    ? Math.Round(_order.Discount * (rawSelected / rawAll), 2)
                    : 0;
                selectedTotal = Math.Min(_originalTotal, Math.Max(0, Math.Round(rawSelected - propDiscount, 2)));
            }
            else if (SplitTabControl.SelectedIndex == 1)
            {
                // Mode 1: Split by Custom Amount
                if (CustomAmountTextBox != null && DoubleShoter.Helpers.NumberParser.TryParseDouble(CustomAmountTextBox.Text, out double customVal))
                {
                    selectedTotal = Math.Min(customVal, _originalTotal);
                }
            }

            double remainingTotal = Math.Max(0, _originalTotal - selectedTotal);

            SelectedTotalTextBlock.Text = $"{selectedTotal:F2} ₪";
            RemainingTotalTextBlock.Text = $"{remainingTotal:F2} ₪";
        }

        private void Decrement_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is SplitBillItem item)
            {
                item.SelectedQuantity--;
            }
        }

        private void Increment_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is SplitBillItem item)
            {
                item.SelectedQuantity++;
            }
        }

        private void PayCash_Click(object sender, RoutedEventArgs e)
        {
            ProcessCheckout("Cash");
        }

        private void PayCard_Click(object sender, RoutedEventArgs e)
        {
            ProcessCheckout("Card");
        }

        private void PayDebt_Click(object sender, RoutedEventArgs e)
        {
            ProcessCheckout("Debt");
        }

        private void ProcessCheckout(string paymentMethod)
        {
            double paidTotal = 0;
            double paidDiscount = 0;
            double remainingDiscount = _order.Discount;
            var paidItemsList = new List<OrderItem>();
            var remainingItemsList = new List<OrderItem>();
            double remainingTotal = 0;

            if (SplitTabControl.SelectedIndex == 0)
            {
                // Mode 0: Split by Items (preserve SelectedSize & Note)
                paidItemsList = _splitItems
                    .Where(i => i.IsSelected && i.SelectedQuantity > 0)
                    .Select(i => new OrderItem
                    {
                        ProductId = i.OriginalItem.ProductId,
                        NameAr = i.OriginalItem.NameAr,
                        Quantity = i.SelectedQuantity,
                        Price = i.OriginalItem.Price,
                        Modifiers = i.OriginalItem.Modifiers,
                        SelectedSize = i.OriginalItem.SelectedSize ?? string.Empty,
                        Note = i.OriginalItem.Note ?? string.Empty
                    })
                    .ToList();

                if (paidItemsList.Count == 0)
                {
                    MessageBox.Show("الرجاء اختيار عنصر واحد على الأقل ودفع كمية أكبر من الصفر.");
                    return;
                }

                double rawPaid = paidItemsList.Sum(i => i.Quantity * i.Price);
                double rawAll = _splitItems.Sum(i => i.Price * i.MaxQuantity);
                if (_order.Discount > 0 && rawAll > 0)
                {
                    paidDiscount = Math.Round(_order.Discount * (rawPaid / rawAll), 2);
                    if (paidDiscount > _order.Discount) paidDiscount = _order.Discount;
                }

                paidTotal = Math.Min(_originalTotal, Math.Max(0, Math.Round(rawPaid - paidDiscount, 2)));
                remainingDiscount = Math.Max(0, Math.Round(_order.Discount - paidDiscount, 2));
                remainingTotal = Math.Max(0, Math.Round(_originalTotal - paidTotal, 2));

                foreach (var item in _splitItems)
                {
                    int remQty = item.MaxQuantity - item.SelectedQuantity;
                    if (remQty > 0)
                    {
                        remainingItemsList.Add(new OrderItem
                        {
                            ProductId = item.OriginalItem.ProductId,
                            NameAr = item.OriginalItem.NameAr,
                            Quantity = remQty,
                            Price = item.OriginalItem.Price,
                            Modifiers = item.OriginalItem.Modifiers,
                            SelectedSize = item.OriginalItem.SelectedSize ?? string.Empty,
                            Note = item.OriginalItem.Note ?? string.Empty
                        });
                    }
                }

                // Add original negative/discount items back to remainingItemsList to preserve them
                var originalItems = JsonSerializer.Deserialize<List<OrderItem>>(_order.ItemsJson) ?? new List<OrderItem>();
                foreach (var originalItem in originalItems)
                {
                    if (originalItem.ProductId <= 0)
                    {
                        remainingItemsList.Add(originalItem);
                    }
                }
            }
            else
            {
                // Mode 1: Split by Custom Amount
                if (CustomAmountTextBox == null || !DoubleShoter.Helpers.NumberParser.TryParseDouble(CustomAmountTextBox.Text, out paidTotal) || paidTotal <= 0)
                {
                    MessageBox.Show("الرجاء إدخال مبلغ صحيح أكبر من الصفر.");
                    return;
                }

                if (paidTotal > _originalTotal + 0.001)
                {
                    MessageBox.Show($"المبلغ المدخل ({paidTotal:F2} ₪) يتجاوز الحساب الكلي للطاولة ({_originalTotal:F2} ₪).");
                    return;
                }

                paidTotal = Math.Min(paidTotal, _originalTotal);
                remainingTotal = Math.Max(0, Math.Round(_originalTotal - paidTotal, 2));
                // Keep existing order discount attached until final payment or reconcile cleanly on final split
                if (remainingTotal <= 0.01)
                {
                    paidDiscount = _order.Discount;
                    remainingDiscount = 0;
                }

                // Create a virtual order item for the paid portion
                paidItemsList.Add(new OrderItem
                {
                    ProductId = 0,
                    NameAr = "دفع جزئي من الحساب",
                    Quantity = 1,
                    Price = paidTotal,
                    Modifiers = ""
                });

                // The remaining items are the original items, plus the new negative credit line
                remainingItemsList = JsonSerializer.Deserialize<List<OrderItem>>(_order.ItemsJson) ?? new List<OrderItem>();
                remainingItemsList.Add(new OrderItem
                {
                    ProductId = 0,
                    NameAr = "خصم دفعة جزئية سابقة",
                    Quantity = 1,
                    Price = -paidTotal,
                    Modifiers = ""
                });
            }

            // If remaining total is 0 (or close to it), clear the remaining list to mark order as fully completed
            if (remainingTotal <= 0.01)
            {
                remainingItemsList.Clear();
                remainingTotal = 0;
                remainingDiscount = 0;
            }

            string paidItemsJson = JsonSerializer.Serialize(paidItemsList);
            string remainingItemsJson = JsonSerializer.Serialize(remainingItemsList);

            // Handle Debt payment type by asking for debtor details
            int? debtorId = null;
            string? debtNotes = null;
            string debtorName = "";

            if (paymentMethod == "Debt")
            {
                var debtorDialog = new SelectDebtorDialog();
                debtorDialog.Owner = this;
                if (debtorDialog.ShowDialog() == true && debtorDialog.SelectedDebtor != null)
                {
                    debtorId = debtorDialog.SelectedDebtor.Id;
                    debtNotes = debtorDialog.DebtNotes;
                    debtorName = debtorDialog.SelectedDebtor.Name;
                }
                else
                {
                    return; // Abort payment
                }
            }

            // Confirmation message
            string methodAr = paymentMethod == "Cash" ? "نقداً (كاش)" : (paymentMethod == "Card" ? "بطاقة" : $"دين على ذمة {debtorName}");
            var confirmMsg = $"هل أنت متأكد من دفع مبلغ {paidTotal:F2} ₪ باستخدام {methodAr}؟";
            var result = MessageBox.Show(confirmMsg, "تأكيد الدفع الجزئي", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
            if (result != MessageBoxResult.Yes) return;

            try
            {
                int newOrderId = DatabaseHelper.ProcessPartialPayment(
                    _table.Id,
                    _order.Id,
                    _cashierId,
                    paidItemsJson,
                    paidTotal,
                    paymentMethod,
                    remainingItemsJson,
                    remainingTotal,
                    debtorId,
                    debtNotes,
                    paidDiscount,
                    remainingDiscount
                );

                int receiptOrderId = newOrderId > 0 ? newOrderId : _order.Id;

                // Print receipt for the paid portion (preserving SelectedSize & Note, opening drawer ONLY on Cash)
                try
                {
                    var posItems = paidItemsList.Select(i => new POSOrderItem
                    {
                        ProductId = i.ProductId,
                        NameAr = i.NameAr,
                        BasePrice = i.Price,
                        Quantity = i.Quantity,
                        Modifiers = i.Modifiers,
                        SelectedSize = i.SelectedSize ?? string.Empty,
                        Note = i.Note ?? string.Empty
                    }).ToList();

                    SettingsHelper.Load();
                    if (SettingsHelper.Current.AutoPrintOnPayment && !string.IsNullOrEmpty(SettingsHelper.Current.PrinterName))
                    {
                        PrinterHelper.PrintReceiptDirectWithOptions(
                            _table.Number,
                            receiptOrderId,
                            _cashierName,
                            posItems,
                            paidTotal,
                            paidDiscount,
                            _order.Notes ?? string.Empty,
                            "إيصال دفع جزئي (تقسيم الفاتورة)",
                            openCashDrawer: paymentMethod == "Cash",
                            requireAllPrinters: false,
                            SettingsHelper.Current.PrinterName);
                    }
                    else
                    {
                        var printWin = new PrintReceiptView(_table.Number, receiptOrderId, _cashierName, posItems, paidTotal, _order.Notes ?? string.Empty);
                        printWin.Discount = paidDiscount;
                        printWin.Owner = this.Owner ?? Application.Current.MainWindow;
                        printWin.ShowDialog();
                    }
                }
                catch (Exception printEx)
                {
                    MessageBox.Show($"خطأ أثناء محاولة طباعة الإيصال: {printEx.Message}");
                }

                if (remainingItemsList.Count == 0 || remainingTotal <= 0.01)
                {
                    if (!_table.IsTakeaway && _table.Number > 0)
                    {
                        _ = DoubleShoter.Services.SupabaseSyncService.Instance.FreeTableInCloudAsync(_table.Id, _table.Number, _order.Id, "Paid");
                    }
                    MessageBox.Show("تم سداد كامل الفاتورة بنجاح. تم تحرير الطاولة.", "اكتمل الدفع", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    if (!_table.IsTakeaway && _table.Number > 0)
                    {
                        _ = DoubleShoter.Services.SupabaseSyncService.Instance.SyncOrderToCloudAsync(_table.Id, _table.Number, _cashierName, remainingItemsList, remainingTotal, remainingDiscount, _order.Notes);
                    }
                    MessageBox.Show($"تم سداد جزء من الفاتورة بنجاح. المتبقي على الفاتورة: {remainingTotal:F2} ₪", "تم الدفع الجزئي", MessageBoxButton.OK, MessageBoxImage.Information);
                }

                this.DialogResult = true;
                this.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء معالجة الدفع الجزئي: {ex.Message}");
            }
        }

        private void SplitTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.Source is TabControl)
            {
                UpdateTotals();
            }
        }

        private void CustomAmountTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateTotals();
        }

        private void ClearCustomAmount_Click(object sender, RoutedEventArgs e)
        {
            if (CustomAmountTextBox != null)
            {
                CustomAmountTextBox.Text = string.Empty;
            }
        }

        private void QuickAmount_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag)
            {
                if (tag == "Full")
                {
                    CustomAmountTextBox.Text = _originalTotal.ToString("F2");
                }
                else if (DoubleShoter.Helpers.NumberParser.TryParseDouble(tag, out double amount))
                {
                    double finalAmount = Math.Min(amount, _originalTotal);
                    CustomAmountTextBox.Text = finalAmount.ToString("F2");
                }
            }
        }

        private void CustomAmountTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            var textBox = sender as TextBox;
            if (textBox == null) return;

            string normalizedInput = DoubleShoter.Helpers.NumberParser.NormalizeDigits(e.Text);
            string current = textBox.Text ?? string.Empty;
            int selStart = Math.Clamp(textBox.SelectionStart, 0, current.Length);
            int selLen = Math.Clamp(textBox.SelectionLength, 0, current.Length - selStart);
            string candidate = current.Remove(selStart, selLen).Insert(selStart, normalizedInput);
            candidate = DoubleShoter.Helpers.NumberParser.NormalizeDigits(candidate);
            bool isValid = System.Text.RegularExpressions.Regex.IsMatch(candidate, @"^\d*\.?\d{0,2}$");
            e.Handled = !isValid;
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            this.DialogResult = false;
            this.Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            this.DialogResult = false;
            this.Close();
        }

        private void Window_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                this.DragMove();
            }
        }
    }

    public class SplitBillItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? name = null) => 
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public OrderItem OriginalItem { get; }

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    OnPropertyChanged();
                    if (_isSelected && _selectedQuantity == 0)
                    {
                        _selectedQuantity = 1; // Start with 1 unit instead of MaxQuantity
                        OnPropertyChanged(nameof(SelectedQuantity));
                        OnPropertyChanged(nameof(TotalPrice));
                    }
                    else if (!_isSelected && _selectedQuantity > 0)
                    {
                        _selectedQuantity = 0;
                        OnPropertyChanged(nameof(SelectedQuantity));
                        OnPropertyChanged(nameof(TotalPrice));
                    }
                    _onChanged?.Invoke();
                }
            }
        }

        private int _selectedQuantity;
        public int SelectedQuantity
        {
            get => _selectedQuantity;
            set
            {
                int newVal = Math.Clamp(value, 0, MaxQuantity);
                if (_selectedQuantity != newVal)
                {
                    _selectedQuantity = newVal;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(TotalPrice));
                    
                    bool newSelected = _selectedQuantity > 0;
                    if (_isSelected != newSelected)
                    {
                        _isSelected = newSelected;
                        OnPropertyChanged(nameof(IsSelected));
                    }
                    _onChanged?.Invoke();
                }
            }
        }

        public int MaxQuantity => OriginalItem.Quantity;
        public double Price => OriginalItem.Price;
        public string NameAr => OriginalItem.NameAr;
        public string Modifiers => OriginalItem.Modifiers;
        public double TotalPrice => Price * SelectedQuantity;

        private readonly Action _onChanged;

        public SplitBillItem(OrderItem item, Action onChanged)
        {
            OriginalItem = item;
            _onChanged = onChanged;
            _isSelected = false;
            _selectedQuantity = 0;
        }
    }
}
