using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DoubleShoter.DataAccess;
using DoubleShoter.Models;
using DoubleShoter.Helpers;

namespace DoubleShoter.ViewModels
{
    public partial class POSViewModel : ObservableObject
    {
        private readonly MainViewModel _mainViewModel;
        private readonly System.Threading.SemaphoreSlim _posSemaphore = new(1, 1);

        [ObservableProperty]
        private ObservableCollection<Table> _tables = new();

        [ObservableProperty]
        private ObservableCollection<Category> _categories = new();

        [ObservableProperty]
        private ObservableCollection<Product> _allProducts = new();

        [ObservableProperty]
        private ObservableCollection<Product> _filteredProducts = new();

        [ObservableProperty]
        private Table? _selectedTable = null;

        [ObservableProperty]
        private Category? _selectedCategory = null;

        [ObservableProperty]
        private ObservableCollection<POSOrderItem> _activeOrderItems = new();

        [ObservableProperty]
        private double _activeOrderTotal = 0;

        [ObservableProperty]
        private Order? _activeOrder = null;

        [ObservableProperty]
        private bool _isOrderSidebarVisible = false;

        [ObservableProperty]
        private string _searchQuery = string.Empty;

        [ObservableProperty]
        private int _selectedPOSModeIndex = 0;

        [ObservableProperty]
        private ObservableCollection<Order> _recentOrders = new();

        [ObservableProperty]
        private ObservableCollection<Order> _filteredRecentOrders = new();

        [ObservableProperty]
        private string _historySearchQuery = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsDiscountApplied))]
        [NotifyPropertyChangedFor(nameof(ActiveOrderSubtotal))]
        private double _activeOrderDiscount = 0;

        [ObservableProperty]
        private string _activeOrderNotes = string.Empty;

        partial void OnActiveOrderNotesChanged(string value)
        {
            if (ActiveOrder != null && ActiveOrder.Notes != value)
            {
                _ = SaveActiveOrder();
            }
        }

        public bool IsDiscountApplied => ActiveOrderDiscount > 0.01;

        public double ActiveOrderSubtotal => ActiveOrderItems.Sum(item => item.Price);

        // Modifiers Modal State
        [ObservableProperty]
        private bool _isModifiersModalOpen = false;

        [ObservableProperty]
        private POSOrderItem? _itemBeingModified = null;

        [ObservableProperty]
        private ObservableCollection<string> _availableModifiers = new();

        [ObservableProperty]
        private ObservableCollection<string> _selectedModifiers = new();

        [ObservableProperty]
        private string _debtorSearchQuery = string.Empty;

        [ObservableProperty]
        private string _newDebtorName = string.Empty;

        [ObservableProperty]
        private string _newDebtorPhone = string.Empty;

        [ObservableProperty]
        private ObservableCollection<Debtor> _debtors = new();

        [ObservableProperty]
        private ObservableCollection<Debtor> _filteredDebtors = new();

        [ObservableProperty]
        private Debtor? _selectedDebtor = null;

        [ObservableProperty]
        private ObservableCollection<Debt> _selectedDebtorDebts = new();

        [ObservableProperty]
        private ObservableCollection<DebtPayment> _selectedDebtorPayments = new();

        public static POSViewModel? ActiveInstance { get; private set; }

        public POSViewModel(MainViewModel mainViewModel)
        {
            ActiveInstance = this;
            _mainViewModel = mainViewModel;
            LoadData();
        }

        public async void LoadData()
        {
            try
            {
                var tables = await Task.Run(() => DatabaseHelper.GetTables());
                var categories = await Task.Run(() => DatabaseHelper.GetCategories());
                var products = await Task.Run(() => DatabaseHelper.GetProducts(false));
                var debtors = await Task.Run(() => DatabaseHelper.GetDebtors());

                Tables = new ObservableCollection<Table>(tables);
                Categories = new ObservableCollection<Category>(categories);
                AllProducts = new ObservableCollection<Product>(products);

                // Preload all product images in background to disk cache
                DoubleShoter.Helpers.ImageCacheHelper.PreloadImages(products.Select(p => p.ImagePath));

                if (Categories.Count > 0)
                {
                    SelectCategory(Categories[0]);
                }

                // Restore table state if a table was selected before
                if (SelectedTable != null)
                {
                    var updatedTable = Tables.FirstOrDefault(t => t.Id == SelectedTable.Id);
                    if (updatedTable != null)
                    {
                        await SelectTable(updatedTable);
                    }
                }

                Debtors = new ObservableCollection<Debtor>(debtors);
                FilterDebtors();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء تحميل بيانات نقطة البيع: {ex.Message}");
            }
        }

        public static DateTime LastLocalCashierInteraction { get; set; } = DateTime.MinValue;

        public async System.Threading.Tasks.Task OnRemoteTableOrderReceivedAsync(int tableNumber, string waiterName, double totalAmount)
        {
            try
            {
                var tables = await System.Threading.Tasks.Task.Run(() => DatabaseHelper.GetTables());

                // Update Tables in-place to avoid breaking WPF selection and UI focus
                foreach (var freshTable in tables)
                {
                    var existing = Tables.FirstOrDefault(t => t.Id == freshTable.Id || t.Number == freshTable.Number);
                    if (existing != null)
                    {
                        existing.Status = freshTable.Status;
                        existing.CurrentOrderId = freshTable.CurrentOrderId;
                    }
                    else
                    {
                        Tables.Add(freshTable);
                    }
                }

                // If currently viewed table received remote updates (or tableNumber == 0 for general refresh)
                if (SelectedTable != null && (SelectedTable.Number == tableNumber || tableNumber == 0))
                {
                    // 🛡️ PROTECT LOCAL CASHIER: If Cashier actively added/modified items in the last 10 seconds, NEVER overwrite local UI!
                    if ((DateTime.UtcNow - LastLocalCashierInteraction).TotalSeconds < 10)
                    {
                        return;
                    }

                    int currentTableNum = SelectedTable.Number;
                    var targetTable = Tables.FirstOrDefault(t => t.Number == currentTableNum);
                    if (targetTable != null)
                    {
                        SelectedTable = targetTable;
                        if (targetTable.CurrentOrderId.HasValue)
                        {
                            var order = await System.Threading.Tasks.Task.Run(() => DatabaseHelper.GetOrder(targetTable.CurrentOrderId.Value));
                            if (order != null)
                            {
                                ActiveOrder = order;
                                ActiveOrderDiscount = order.Discount;
                                ActiveOrderNotes = order.Notes ?? string.Empty;
                                var items = JsonSerializer.Deserialize<List<OrderItem>>(order.ItemsJson) ?? new List<OrderItem>();
                                var posItems = items.Select(i => new POSOrderItem
                                {
                                    ProductId = i.ProductId,
                                    NameAr = i.NameAr,
                                    BasePrice = i.Price,
                                    Quantity = i.Quantity,
                                    Modifiers = i.Modifiers,
                                    SelectedSize = i.SelectedSize ?? string.Empty,
                                    Note = i.Note ?? string.Empty
                                });
                                ActiveOrderItems = new ObservableCollection<POSOrderItem>(posItems);
                                IsOrderSidebarVisible = true;
                                CalculateTotal();
                            }
                        }
                    }

                    OnPropertyChanged(nameof(SelectedTable));
                    OnPropertyChanged(nameof(ActiveOrder));
                    OnPropertyChanged(nameof(ActiveOrderNotes));
                    OnPropertyChanged(nameof(IsOrderSidebarVisible));
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error on remote order: {ex.Message}");
            }
        }

        [RelayCommand]
        private async System.Threading.Tasks.Task SelectTable(Table? table)
        {
            if (table == null)
            {
                SelectedTable = null;
                IsOrderSidebarVisible = false;
                ActiveOrder = null;
                ActiveOrderItems.Clear();
                ActiveOrderTotal = 0;
                return;
            }

            DoubleShoter.Helpers.SoundHelper.PlayClick();
            SelectedTable = table;
            IsOrderSidebarVisible = true;

            if (table.Status == "Occupied" && table.CurrentOrderId.HasValue)
            {
                var orderId = table.CurrentOrderId.Value;
                ActiveOrder = await System.Threading.Tasks.Task.Run(() => DatabaseHelper.GetOrder(orderId));
                if (ActiveOrder != null)
                {
                    ActiveOrderDiscount = ActiveOrder.Discount;
                    ActiveOrderNotes = ActiveOrder.Notes ?? string.Empty;
                    var items = JsonSerializer.Deserialize<List<OrderItem>>(ActiveOrder.ItemsJson) ?? new List<OrderItem>();
                    var posItems = items.Select(i => new POSOrderItem
                    {
                        ProductId = i.ProductId,
                        NameAr = i.NameAr,
                        BasePrice = i.Price,
                        Quantity = i.Quantity,
                        Modifiers = i.Modifiers,
                        SelectedSize = i.SelectedSize ?? string.Empty,
                        Note = i.Note ?? string.Empty
                    });
                    ActiveOrderItems = new ObservableCollection<POSOrderItem>(posItems);
                }
                else
                {
                    ActiveOrderItems.Clear();
                    ActiveOrderDiscount = 0;
                    ActiveOrderNotes = string.Empty;
                }
            }
            else
            {
                ActiveOrder = null;
                ActiveOrderItems.Clear();
                ActiveOrderDiscount = 0;
                ActiveOrderNotes = string.Empty;
            }

            CalculateTotal();
        }

        [RelayCommand]
        private async System.Threading.Tasks.Task OpenTable()
        {
            await _posSemaphore.WaitAsync();
            try
            {
                await OpenTableInternal();
            }
            finally
            {
                _posSemaphore.Release();
            }
        }

        private async System.Threading.Tasks.Task OpenTableInternal()
        {
            if (SelectedTable == null) return;
            if (SelectedTable.Status == "Occupied" && ActiveOrder != null) return;

            try
            {
                var tableId = SelectedTable.Id;
                var userId = _mainViewModel.CurrentUser?.Id ?? 1;
                var order = await System.Threading.Tasks.Task.Run(() => DatabaseHelper.OpenTable(tableId, userId));
                
                // Update table state in-memory instantly (Table is now ObservableObject)
                SelectedTable.Status = "Occupied";
                SelectedTable.CurrentOrderId = order.Id;
                ActiveOrder = order;
                ActiveOrderDiscount = order.Discount;
                ActiveOrderNotes = order.Notes ?? string.Empty;

                if (ActiveOrderItems.Count == 0 && !string.IsNullOrWhiteSpace(order.ItemsJson) && order.ItemsJson != "[]")
                {
                    var items = JsonSerializer.Deserialize<List<OrderItem>>(order.ItemsJson) ?? new List<OrderItem>();
                    var posItems = items.Select(i => new POSOrderItem
                    {
                        ProductId = i.ProductId,
                        NameAr = i.NameAr,
                        BasePrice = i.Price,
                        Quantity = i.Quantity,
                        Modifiers = i.Modifiers,
                        SelectedSize = i.SelectedSize ?? string.Empty,
                        Note = i.Note ?? string.Empty
                    });
                    ActiveOrderItems = new ObservableCollection<POSOrderItem>(posItems);
                }

                CalculateTotal();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء فتح الطاولة: {ex.Message}");
            }
        }

        [RelayCommand]
        private void SelectCategory(Category category)
        {
            DoubleShoter.Helpers.SoundHelper.PlayClick();
            SelectedCategory = category;
            SearchQuery = string.Empty;
            FilterProducts();
        }

        [RelayCommand]
        private void ClearSearch()
        {
            SearchQuery = string.Empty;
        }

        partial void OnSearchQueryChanged(string value)
        {
            FilterProducts();
        }

        private void FilterProducts()
        {
            if (string.IsNullOrWhiteSpace(SearchQuery))
            {
                if (SelectedCategory != null)
                {
                    var filtered = AllProducts.Where(p => p.CategoryId == SelectedCategory.Id);
                    FilteredProducts = new ObservableCollection<Product>(filtered);
                }
                else
                {
                    FilteredProducts = new ObservableCollection<Product>(AllProducts);
                }
            }
            else
            {
                string normalizedQuery = DoubleShoter.Helpers.ArabicSearchHelper.Normalize(SearchQuery);
                var tokens = normalizedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries);

                var filtered = AllProducts.Where(p => 
                    DoubleShoter.Helpers.ArabicSearchHelper.MatchesTokens(p.NormalizedSearchText, tokens) ||
                    p.NameAr.Contains(SearchQuery.Trim(), StringComparison.OrdinalIgnoreCase));

                FilteredProducts = new ObservableCollection<Product>(filtered);
            }
        }

        [RelayCommand]
        private async System.Threading.Tasks.Task AddProductToOrder(Product product)
        {
            await _posSemaphore.WaitAsync();
            try
            {
                DoubleShoter.Helpers.SoundHelper.PlayClick();
                if (SelectedTable == null)
                {
                    MessageBox.Show("الرجاء اختيار طاولة أولاً لفتح الطلب.");
                    return;
                }

                ProductSize? selectedSizeObj = null;
                if (product.HasSizes)
                {
                    if (product.Sizes.Count == 1)
                    {
                        selectedSizeObj = product.Sizes[0];
                    }
                    else
                    {
                        selectedSizeObj = DoubleShoter.Views.SelectSizeDialog.Show(
                            Application.Current.MainWindow,
                            product.NameAr,
                            product.Sizes
                        );
                        if (selectedSizeObj == null) return; // User cancelled size selection
                    }
                }

                // Auto-open table if free
                if (SelectedTable.Status == "Free")
                {
                    await OpenTableInternal();
                }

                if (ActiveOrder == null) return;

                string sizeName = selectedSizeObj?.Name ?? string.Empty;
                double itemPrice = selectedSizeObj != null ? selectedSizeObj.Price : product.Price;
                string displayName = string.IsNullOrEmpty(sizeName) ? product.NameAr : $"{product.NameAr} ({sizeName})";

                // Check if item already exists in the active order (with same size and no modifiers initially)
                var existingItem = ActiveOrderItems.FirstOrDefault(i => i.ProductId == product.Id && i.SelectedSize == sizeName && string.IsNullOrEmpty(i.Modifiers));
                if (existingItem != null)
                {
                    existingItem.Quantity++;
                }
                else
                {
                    ActiveOrderItems.Add(new POSOrderItem
                    {
                        ProductId = product.Id,
                        NameAr = displayName,
                        BasePrice = itemPrice,
                        Quantity = 1,
                        Modifiers = string.Empty,
                        SelectedSize = sizeName
                    });
                }

                CalculateTotal();
                await SaveActiveOrder();
            }
            finally
            {
                _posSemaphore.Release();
            }
        }

        [RelayCommand]
        private async System.Threading.Tasks.Task IncrementItem(POSOrderItem item)
        {
            await _posSemaphore.WaitAsync();
            try
            {
                item.Quantity++;
                CalculateTotal();
                await SaveActiveOrder();
            }
            finally
            {
                _posSemaphore.Release();
            }
        }

        [RelayCommand]
        private async System.Threading.Tasks.Task DecrementItem(POSOrderItem item)
        {
            await _posSemaphore.WaitAsync();
            try
            {
                if (item.Quantity > 1)
                {
                    item.Quantity--;
                }
                else
                {
                    ActiveOrderItems.Remove(item);
                }
                CalculateTotal();
                await SaveActiveOrder();
            }
            finally
            {
                _posSemaphore.Release();
            }
        }

        [RelayCommand]
        private async System.Threading.Tasks.Task RemoveItem(POSOrderItem item)
        {
            await _posSemaphore.WaitAsync();
            try
            {
                ActiveOrderItems.Remove(item);
                CalculateTotal();
                await SaveActiveOrder();
            }
            finally
            {
                _posSemaphore.Release();
            }
        }

        #region Modifiers Modal
        [RelayCommand]
        private void OpenModifiers(POSOrderItem item)
        {
            ItemBeingModified = item;
            
            // Fetch product modifiers definition
            var product = AllProducts.FirstOrDefault(p => p.Id == item.ProductId);
            if (product != null)
            {
                var mods = JsonSerializer.Deserialize<List<string>>(product.ModifiersJson) ?? new List<string>();
                AvailableModifiers = new ObservableCollection<string>(mods);
            }
            else
            {
                AvailableModifiers.Clear();
            }

            var currentMods = item.Modifiers.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries);
            SelectedModifiers = new ObservableCollection<string>(currentMods);
            IsModifiersModalOpen = true;
        }

        [RelayCommand]
        private void ToggleModifier(string modifier)
        {
            if (SelectedModifiers.Contains(modifier))
            {
                SelectedModifiers.Remove(modifier);
            }
            else
            {
                SelectedModifiers.Add(modifier);
            }
        }

        [RelayCommand]
        private async System.Threading.Tasks.Task SaveModifiers()
        {
            await _posSemaphore.WaitAsync();
            try
            {
                if (ItemBeingModified != null)
                {
                    ItemBeingModified.Modifiers = string.Join(", ", SelectedModifiers);
                    await SaveActiveOrder();
                }
                IsModifiersModalOpen = false;
            }
            finally
            {
                _posSemaphore.Release();
            }
        }

        [RelayCommand]
        private void CloseModifiers()
        {
            IsModifiersModalOpen = false;
        }
        #endregion

        [RelayCommand]
        private async System.Threading.Tasks.Task EditItemNote(POSOrderItem item)
        {
            if (item == null) return;
            var note = DoubleShoter.Views.InputDialog.Show(
                Application.Current.MainWindow,
                $"ملاحظة خاصة بالصنف ({item.NameAr}):",
                item.Note
            );

            if (note != null)
            {
                await _posSemaphore.WaitAsync();
                try
                {
                    item.Note = note.Trim();
                    await SaveActiveOrder();
                }
                finally
                {
                    _posSemaphore.Release();
                }
            }
        }

        [RelayCommand]
        private void PrintInvoice()
        {
            if (SelectedTable == null || ActiveOrder == null || ActiveOrderItems.Count == 0) return;

            // Open thermal print dialog/preview window
            var cashierName = _mainViewModel.CurrentUser?.Username ?? "كاشير";
            var printWin = new DoubleShoter.Views.PrintReceiptView(SelectedTable.Number, ActiveOrder.Id, cashierName, ActiveOrderItems.ToList(), ActiveOrderTotal, ActiveOrderNotes);
            printWin.Discount = ActiveOrderDiscount;
            printWin.Owner = Application.Current.MainWindow;
            printWin.ShowDialog();
        }

        [RelayCommand]
        private async System.Threading.Tasks.Task OpenSplitBillDialog()
        {
            if (SelectedTable == null || ActiveOrder == null || ActiveOrderItems.Count == 0) return;

            await _posSemaphore.WaitAsync();
            try
            {
                // Save active order first to make sure everything is in DB
                await SaveActiveOrder();

                // Load a fresh copy from database to avoid out-of-sync data
                var orderId = ActiveOrder.Id;
                var freshOrder = await System.Threading.Tasks.Task.Run(() => DatabaseHelper.GetOrder(orderId));
                if (freshOrder == null) return;

                var dialog = new DoubleShoter.Views.SplitBillDialog(SelectedTable, freshOrder, _mainViewModel.CurrentUser?.Id ?? 1);
                dialog.Owner = Application.Current.MainWindow;
                if (dialog.ShowDialog() == true)
                {
                    LastLocalCashierInteraction = DateTime.UtcNow;
                    var tableId = SelectedTable.Id;
                    var tables = await System.Threading.Tasks.Task.Run(() => DatabaseHelper.GetTables());
                    Tables = new ObservableCollection<Table>(tables);
                    var updatedTable = Tables.FirstOrDefault(t => t.Id == tableId);
                    if (updatedTable != null && updatedTable.Status == "Occupied")
                    {
                        await SelectTable(updatedTable);
                    }
                    else
                    {
                        await SelectTable(null);
                    }
                }
            }
            finally
            {
                _posSemaphore.Release();
            }
        }

        [RelayCommand]
        private async System.Threading.Tasks.Task PayAndClose(string paymentMethod)
        {
            if (SelectedTable == null) return;

            // Auto-resolve ActiveOrder if null
            if (ActiveOrder == null)
            {
                if (SelectedTable.CurrentOrderId.HasValue && SelectedTable.CurrentOrderId.Value > 0)
                {
                    ActiveOrder = await System.Threading.Tasks.Task.Run(() => DatabaseHelper.GetOrder(SelectedTable.CurrentOrderId.Value));
                }

                if (ActiveOrder == null)
                {
                    var dbTables = DatabaseHelper.GetTables();
                    var dbTable = dbTables.FirstOrDefault(t => t.Id == SelectedTable.Id || t.Number == SelectedTable.Number);
                    if (dbTable != null && dbTable.CurrentOrderId.HasValue && dbTable.CurrentOrderId.Value > 0)
                    {
                        SelectedTable.CurrentOrderId = dbTable.CurrentOrderId;
                        ActiveOrder = await System.Threading.Tasks.Task.Run(() => DatabaseHelper.GetOrder(dbTable.CurrentOrderId.Value));
                    }
                }

                if (ActiveOrder == null && ActiveOrderItems.Count > 0)
                {
                    var newOrder = await System.Threading.Tasks.Task.Run(() => DatabaseHelper.OpenTable(SelectedTable.Id, _mainViewModel.CurrentUser?.Id ?? 1));
                    var orderItems = ActiveOrderItems.Select(i => new OrderItem
                    {
                        ProductId = i.ProductId,
                        NameAr = i.NameAr,
                        Price = i.BasePrice,
                        Quantity = i.Quantity,
                        Modifiers = i.Modifiers,
                        SelectedSize = i.SelectedSize,
                        Note = i.Note
                    }).ToList();
                    await System.Threading.Tasks.Task.Run(() => DatabaseHelper.UpdateActiveOrderItems(newOrder.Id, orderItems, ActiveOrderTotal, ActiveOrderDiscount, ActiveOrderNotes));
                    ActiveOrder = newOrder;
                    SelectedTable.CurrentOrderId = newOrder.Id;
                    SelectedTable.Status = "Occupied";
                }
            }

            if (ActiveOrder == null || ActiveOrderItems.Count == 0)
            {
                MessageBox.Show("لا يمكن إغلاق طاولة فارغة. يمكنك إزالة الطاولة أو إضافة منتجات.");
                return;
            }

            int? debtorId = null;
            string? debtNotes = null;
            string debtorName = "";

            if (paymentMethod == "Debt")
            {
                var debtorDialog = new DoubleShoter.Views.SelectDebtorDialog();
                debtorDialog.Owner = Application.Current.MainWindow;
                if (debtorDialog.ShowDialog() == true && debtorDialog.SelectedDebtor != null)
                {
                    debtorId = debtorDialog.SelectedDebtor.Id;
                    debtNotes = debtorDialog.DebtNotes;
                    debtorName = debtorDialog.SelectedDebtor.Name;
                }
                else
                {
                    return; // Abort checkout
                }
            }

            // Confirm checkout
            string methodAr = paymentMethod == "Cash" ? "نقداً (كاش)" : (paymentMethod == "Card" ? "بطاقة" : $"دين على ذمة {debtorName}");
            var msg = $"هل أنت متأكد من دفع {ActiveOrderTotal:F2} ₪ باستخدام {methodAr} وإغلاق طاولة {SelectedTable.Number}؟";
            var result = MessageBox.Show(msg, "تأكيد الدفع وإنهاء الطاولة", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
            if (result != MessageBoxResult.Yes) return;

            await _posSemaphore.WaitAsync();
            try
            {
                // Cancel any pending debounced cloud sync for this table
                _saveOrderCts?.Cancel();
                _saveOrderCts = null;
                LastLocalCashierInteraction = DateTime.UtcNow;

                var tableId = SelectedTable.Id;
                var orderId = ActiveOrder.Id;
                var userId = _mainViewModel.CurrentUser?.Id ?? 1;
                var cashierUsername = _mainViewModel.CurrentUser?.Username ?? "كاشير";
                var total = ActiveOrderTotal;

                await System.Threading.Tasks.Task.Run(() => DatabaseHelper.CloseTableAndPay(tableId, orderId, paymentMethod, userId, debtorId, debtNotes));
                await System.Threading.Tasks.Task.Run(() => DatabaseHelper.LogAction(userId, cashierUsername, "دفع وإنهاء طاولة", $"دفع وإغلاق طاولة {SelectedTable.Number} بمبلغ {total:F2} ₪ باستخدام {methodAr}" + (paymentMethod == "Debt" ? $" (على حساب الزبون: {debtorName})" : "")));
                
                // Realtime Cloud Sync: Free Table on Waiters' phones
                _ = DoubleShoter.Services.SupabaseSyncService.Instance.FreeTableInCloudAsync(tableId, SelectedTable.Number, orderId, "Paid");
                
                // Auto-Print Receipt if enabled
                try
                {
                    SettingsHelper.Load();
                    if (SettingsHelper.Current.AutoPrintOnPayment && !string.IsNullOrEmpty(SettingsHelper.Current.PrinterName))
                    {
                        PrinterHelper.PrintReceiptDirect(
                            SelectedTable.Number,
                            orderId,
                            cashierUsername,
                            ActiveOrderItems.ToList(),
                            total,
                            ActiveOrderDiscount,
                            ActiveOrderNotes,
                            SettingsHelper.Current.ShowReceiptBadge ? (!string.IsNullOrWhiteSpace(SettingsHelper.Current.ReceiptCashierBadge) ? SettingsHelper.Current.ReceiptCashierBadge : "🧾 فاتورة حساب") : "",
                            SettingsHelper.Current.PrinterName);
                    }
                }
                catch (Exception exPrint)
                {
                    System.Diagnostics.Debug.WriteLine($"Auto-print failed: {exPrint.Message}");
                }

                // Update table state in-memory instantly
                var currentTable = SelectedTable;
                if (currentTable != null)
                {
                    currentTable.Status = "Free";
                    currentTable.CurrentOrderId = null;
                }

                // Clear state
                SelectedTable = null;
                ActiveOrder = null;
                ActiveOrderItems.Clear();
                ActiveOrderTotal = 0;
                IsOrderSidebarVisible = false;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء الدفع: {ex.Message}");
            }
            finally
            {
                _posSemaphore.Release();
            }
        }

        [RelayCommand]
        private async System.Threading.Tasks.Task CancelActiveOrder()
        {
            if (SelectedTable == null) return;

            string confirmMsg = SelectedTable.Status == "Occupied" && ActiveOrderItems.Count > 0
                ? $"هل أنت متأكد من إلغاء طلب طاولة {SelectedTable.Number} وإخلائها؟"
                : $"هل أنت متأكد من إخلاء طاولة {SelectedTable.Number}؟";

            var result = MessageBox.Show(confirmMsg, "تأكيد إلغاء وإخلاء الطاولة", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
            if (result != MessageBoxResult.Yes) return;

            await _posSemaphore.WaitAsync();
            try
            {
                // Cancel any pending debounced cloud sync for this table
                _saveOrderCts?.Cancel();
                _saveOrderCts = null;
                LastLocalCashierInteraction = DateTime.UtcNow;

                var tableId = SelectedTable.Id;
                var orderId = ActiveOrder?.Id;
                var userId = _mainViewModel.CurrentUser?.Id ?? 1;
                var cashierUsername = _mainViewModel.CurrentUser?.Username ?? "كاشير";

                await System.Threading.Tasks.Task.Run(() => DatabaseHelper.LogAction(userId, cashierUsername, "إخلاء طاولة وإلغاء طلب", $"إلغاء وإخلاء طاولة {SelectedTable.Number} وإلغاء الطلب النشط رقم {orderId}"));
                await System.Threading.Tasks.Task.Run(() => DatabaseHelper.CancelActiveOrderAndFreeTable(tableId, orderId));
                
                // Realtime Cloud Sync: Free Table on Waiters' phones
                _ = DoubleShoter.Services.SupabaseSyncService.Instance.FreeTableInCloudAsync(tableId, SelectedTable.Number, orderId, "Cancelled");

                // Play Sound
                DoubleShoter.Helpers.SoundHelper.PlayReject();

                // Update table state in-memory instantly
                var currentTable = SelectedTable;
                if (currentTable != null)
                {
                    currentTable.Status = "Free";
                    currentTable.CurrentOrderId = null;
                }

                // Clear state
                SelectedTable = null;
                ActiveOrder = null;
                ActiveOrderItems.Clear();
                ActiveOrderTotal = 0;
                IsOrderSidebarVisible = false;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء إلغاء الطلب: {ex.Message}");
            }
            finally
            {
                _posSemaphore.Release();
            }
        }

        private void CalculateTotal()
        {
            double subtotal = ActiveOrderItems.Sum(item => item.Price);
            ActiveOrderTotal = Math.Max(0, subtotal - ActiveOrderDiscount);
            OnPropertyChanged(nameof(ActiveOrderSubtotal));
            OnPropertyChanged(nameof(IsDiscountApplied));
        }

        private System.Threading.CancellationTokenSource? _saveOrderCts;

        private async System.Threading.Tasks.Task SaveActiveOrder()
        {
            if (ActiveOrder == null) return;
            LastLocalCashierInteraction = DateTime.UtcNow;

            var items = ActiveOrderItems.Select(i => new OrderItem
            {
                ProductId = i.ProductId,
                NameAr = i.NameAr,
                Price = i.BasePrice,
                Quantity = i.Quantity,
                Modifiers = i.Modifiers,
                SelectedSize = i.SelectedSize,
                Note = i.Note
            }).ToList();

            string json = JsonSerializer.Serialize(items);
            var orderId = ActiveOrder.Id;
            var total = ActiveOrderTotal;
            var discount = ActiveOrderDiscount;
            var notes = ActiveOrderNotes;
            var tableId = SelectedTable?.Id ?? 0;
            var tableNumber = SelectedTable?.Number ?? 0;
            var cashierUsername = _mainViewModel.CurrentUser?.Username ?? "كاشير";

            // 1. Sync in-memory ActiveOrder properties immediately (0ms UI latency)
            ActiveOrder.ItemsJson = json;
            ActiveOrder.Total = total;
            ActiveOrder.Discount = discount;
            ActiveOrder.Notes = notes;

            // 2. Direct fast SQLite write on background task immediately
            _ = System.Threading.Tasks.Task.Run(() => DatabaseHelper.UpdateActiveOrderItems(orderId, items, total, discount, notes));

            // 3. Debounce Cloud sync to Waiters' phones (400ms) for ultra-smooth cashier speed
            _saveOrderCts?.Cancel();
            _saveOrderCts = new System.Threading.CancellationTokenSource();
            var token = _saveOrderCts.Token;

            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                try
                {
                    await System.Threading.Tasks.Task.Delay(400, token);
                    if (token.IsCancellationRequested) return;

                    if (tableNumber > 0)
                    {
                        await DoubleShoter.Services.SupabaseSyncService.Instance.SyncOrderToCloudAsync(tableId, tableNumber, cashierUsername, items, total, discount, notes);
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error in SaveActiveOrder Cloud sync: {ex.Message}");
                }
            });
        }

        [RelayCommand]
        private async System.Threading.Tasks.Task OpenDiscountDialog()
        {
            if (SelectedTable == null || ActiveOrder == null || ActiveOrderItems.Count == 0)
            {
                MessageBox.Show("لا يمكن تطبيق خصم بدون وجود أصناف في الطلب.");
                return;
            }

            double subtotal = ActiveOrderItems.Sum(item => item.Price);
            var dialog = new DoubleShoter.Views.DiscountDialog(subtotal, ActiveOrderDiscount);
            dialog.Owner = Application.Current.MainWindow;
            if (dialog.ShowDialog() == true)
            {
                await _posSemaphore.WaitAsync();
                try
                {
                    ActiveOrderDiscount = dialog.DiscountAmount;
                    CalculateTotal();
                    await SaveActiveOrder();
                    
                    var userId = _mainViewModel.CurrentUser?.Id ?? 1;
                    var cashierUsername = _mainViewModel.CurrentUser?.Username ?? "كاشير";
                    var tableNumber = SelectedTable.Number;
                    var discount = ActiveOrderDiscount;
                    await System.Threading.Tasks.Task.Run(() => DatabaseHelper.LogAction(userId, cashierUsername, "تطبيق خصم", $"تطبيق خصم بقيمة {discount:F2} ₪ على طلب طاولة {tableNumber}"));
                }
                finally
                {
                    _posSemaphore.Release();
                }
            }
        }

        async partial void OnSelectedPOSModeIndexChanged(int value)
        {
            if (value == 1)
            {
                await LoadHistoryOrders();
            }
            else if (value == 2)
            {
                await LoadDebtorsList();
            }
        }

        public async System.Threading.Tasks.Task LoadHistoryOrders()
        {
            try
            {
                var orders = await System.Threading.Tasks.Task.Run(() => DatabaseHelper.GetRecentCompletedOrders(50));
                RecentOrders = new ObservableCollection<Order>(orders);
                FilterHistory();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء تحميل السجل: {ex.Message}");
            }
        }

        partial void OnHistorySearchQueryChanged(string value)
        {
            FilterHistory();
        }

        private void FilterHistory()
        {
            if (string.IsNullOrWhiteSpace(HistorySearchQuery))
            {
                FilteredRecentOrders = new ObservableCollection<Order>(RecentOrders);
            }
            else
            {
                var query = HistorySearchQuery.Trim();
                var filtered = RecentOrders.Where(o => 
                    o.Id.ToString().Contains(query) || 
                    o.TableId.ToString().Contains(query)
                );
                FilteredRecentOrders = new ObservableCollection<Order>(filtered);
            }
        }

        [RelayCommand]
        private void ReprintOrderReceipt(Order? order)
        {
            if (order == null) return;

            try
            {
                var items = JsonSerializer.Deserialize<List<OrderItem>>(order.ItemsJson) ?? new List<OrderItem>();
                var posItems = items.Select(i => new POSOrderItem
                {
                    ProductId = i.ProductId,
                    NameAr = i.NameAr,
                    BasePrice = i.Price,
                    Quantity = i.Quantity,
                    Modifiers = i.Modifiers,
                    SelectedSize = i.SelectedSize ?? string.Empty,
                    Note = i.Note ?? string.Empty
                }).ToList();

                var printWin = new DoubleShoter.Views.PrintReceiptView(order.TableId, order.Id, "إعادة طباعة", posItems, order.Total, order.Notes ?? string.Empty);
                printWin.Discount = order.Discount; // pass discount
                printWin.Owner = Application.Current.MainWindow;
                printWin.ShowDialog();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء تحضير الفاتورة للطباعة: {ex.Message}");
            }
        }

        #region Debts Management
        public async System.Threading.Tasks.Task LoadDebtorsList(int selectDebtorId = 0)
        {
            try
            {
                var list = await System.Threading.Tasks.Task.Run(() => DatabaseHelper.GetDebtors());
                Debtors = new ObservableCollection<Debtor>(list);
                FilterDebtors();

                if (selectDebtorId > 0)
                {
                    SelectedDebtor = Debtors.FirstOrDefault(d => d.Id == selectDebtorId);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء تحميل قائمة المدينين: {ex.Message}");
            }
        }

        private void FilterDebtors()
        {
            if (string.IsNullOrEmpty(DebtorSearchQuery))
            {
                FilteredDebtors = new ObservableCollection<Debtor>(Debtors);
            }
            else
            {
                var query = DebtorSearchQuery.Trim();
                var list = Debtors.Where(d => d.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || 
                                              (d.Phone != null && d.Phone.Contains(query))).ToList();
                FilteredDebtors = new ObservableCollection<Debtor>(list);
            }
        }

        partial void OnDebtorSearchQueryChanged(string value)
        {
            FilterDebtors();
        }

        async partial void OnSelectedDebtorChanged(Debtor? value)
        {
            await LoadSelectedDebtorDetails();
        }

        private async System.Threading.Tasks.Task LoadSelectedDebtorDetails()
        {
            if (SelectedDebtor == null)
            {
                SelectedDebtorDebts = new ObservableCollection<Debt>();
                SelectedDebtorPayments = new ObservableCollection<DebtPayment>();
                return;
            }

            try
            {
                var debtorId = SelectedDebtor.Id;
                var debts = await System.Threading.Tasks.Task.Run(() => DatabaseHelper.GetDebtsByDebtor(debtorId));
                var payments = await System.Threading.Tasks.Task.Run(() => DatabaseHelper.GetPaymentsByDebtor(debtorId));

                SelectedDebtorDebts = new ObservableCollection<Debt>(debts);
                SelectedDebtorPayments = new ObservableCollection<DebtPayment>(payments);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء تحميل كشف حساب المدين: {ex.Message}");
            }
        }

        [RelayCommand]
        private async System.Threading.Tasks.Task AddDebtor()
        {
            string name = NewDebtorName.Trim();
            string phone = NewDebtorPhone.Trim();

            if (string.IsNullOrEmpty(name))
            {
                MessageBox.Show("الرجاء إدخال اسم المدين.", "حقل مطلوب", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                var userId = _mainViewModel.CurrentUser?.Id ?? 1;
                var cashierUsername = _mainViewModel.CurrentUser?.Username ?? "كاشير";
                int newId = await System.Threading.Tasks.Task.Run(() => DatabaseHelper.AddDebtor(name, string.IsNullOrEmpty(phone) ? null : phone));
                await System.Threading.Tasks.Task.Run(() => DatabaseHelper.LogAction(userId, cashierUsername, "إضافة مدين جديد", $"إضافة حساب مدين جديد باسم '{name}' وهاتف '{phone}'"));
                
                // Clear fields
                NewDebtorName = string.Empty;
                NewDebtorPhone = string.Empty;

                // Reload and select
                await LoadDebtorsList(newId);

                MessageBox.Show($"تم تسجيل الزبون \"{name}\" بنجاح.", "تمت الإضافة", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء إضافة زبون جديد: {ex.Message}");
            }
        }

        [RelayCommand]
        private async System.Threading.Tasks.Task DeleteDebtor(Debtor debtor)
        {
            if (debtor == null) return;

            if (debtor.TotalOutstanding > 0.01)
            {
                MessageBox.Show("لا يمكن حذف مدين لديه ديون مستحقة غير مسددة.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var confirm = MessageBox.Show(
                $"هل أنت متأكد من حذف حساب المدين \"{debtor.Name}\" نهائياً؟",
                "تأكيد الحذف",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning
            );

            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                var userId = _mainViewModel.CurrentUser?.Id ?? 1;
                var cashierUsername = _mainViewModel.CurrentUser?.Username ?? "كاشير";
                var debtorId = debtor.Id;
                var debtorName = debtor.Name;

                await System.Threading.Tasks.Task.Run(() => DatabaseHelper.DeleteDebtor(debtorId));
                await System.Threading.Tasks.Task.Run(() => DatabaseHelper.LogAction(userId, cashierUsername, "حذف مدين", $"حذف حساب المدين '{debtorName}' نهائياً"));
                SelectedDebtor = null;
                await LoadDebtorsList();
                MessageBox.Show("تم حذف حساب المدين بنجاح.", "نجاح العملية", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء حذف حساب المدين: {ex.Message}");
            }
        }

        [RelayCommand]
        private async System.Threading.Tasks.Task RecordGeneralPayment()
        {
            if (SelectedDebtor == null) return;

            if (SelectedDebtor.TotalOutstanding <= 0.01)
            {
                MessageBox.Show("لا يوجد ديون مستحقة على هذا الزبون لسدادها.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // 1. Ask for amount
            string? amountStr = DoubleShoter.Views.InputDialog.Show(
                Application.Current.MainWindow,
                $"أدخل مبلغ السداد للزبون \"{SelectedDebtor.Name}\" (الحد الأقصى {SelectedDebtor.TotalOutstanding:F2} ₪):",
                SelectedDebtor.TotalOutstanding.ToString("F2")
            );

            if (string.IsNullOrEmpty(amountStr) || !DoubleShoter.Helpers.NumberParser.TryParseDouble(amountStr, out double amount) || amount <= 0)
            {
                if (amountStr != null)
                    MessageBox.Show("الرجاء إدخال مبلغ صحيح أكبر من الصفر.");
                return;
            }

            if (amount > SelectedDebtor.TotalOutstanding + 0.01)
            {
                MessageBox.Show("لا يمكن سداد مبلغ أكبر من الدين المستحق.");
                return;
            }

            // 2. Ask for notes
            string? notes = DoubleShoter.Views.InputDialog.Show(
                Application.Current.MainWindow,
                "أدخل ملاحظات حول هذه الدفعة (اختياري):",
                "سداد دفعة دين"
            );
            if (notes == null) return; // Cancelled

            // 3. Ask for payment method
            var methodResult = MessageBox.Show(
                "هل طريقة السداد نقداً (كاش)؟\n\nاضغط [نعم] للسداد نقداً (كاش)\nاضغط [لا] للسداد بواسطة بطاقة الدفع",
                "تحديد طريقة الدفع",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question
            );

            if (methodResult == MessageBoxResult.Cancel) return;

            string paymentMethod = methodResult == MessageBoxResult.Yes ? "Cash" : "Card";

            try
            {
                // Record the payment
                int? activeShiftId = _mainViewModel.ActiveShift?.Id;
                var debtorId = SelectedDebtor.Id;
                var debtorName = SelectedDebtor.Name;
                var userId = _mainViewModel.CurrentUser?.Id ?? 1;
                var cashierUsername = _mainViewModel.CurrentUser?.Username ?? "كاشير";

                await System.Threading.Tasks.Task.Run(() => DatabaseHelper.RecordDebtPayment(debtorId, null, amount, paymentMethod, notes, activeShiftId));
                await System.Threading.Tasks.Task.Run(() => DatabaseHelper.LogAction(userId, cashierUsername, "سداد دين عام", $"سداد مبلغ {amount:F2} ₪ كـ {paymentMethod} للحساب العام للمدين '{debtorName}'"));

                // Reload selected debtor details and debtor list
                await LoadDebtorsList(debtorId);
                
                MessageBox.Show("تم تسجيل الدفعة بنجاح وتحديث حساب الزبون.", "نجاح العملية", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء تسجيل الدفعة: {ex.Message}");
            }
        }

        [RelayCommand]
        private async System.Threading.Tasks.Task RecordDebtSpecificPayment(Debt debt)
        {
            if (debt == null || SelectedDebtor == null) return;

            if (debt.RemainingAmount <= 0.01)
            {
                MessageBox.Show("هذا الدين مسدد بالفعل.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // 1. Ask for amount
            string? amountStr = DoubleShoter.Views.InputDialog.Show(
                Application.Current.MainWindow,
                $"أدخل مبلغ السداد لهذا الدين المحدد (الحد الأقصى {debt.RemainingAmount:F2} ₪):",
                debt.RemainingAmount.ToString("F2")
            );

            if (string.IsNullOrEmpty(amountStr) || !DoubleShoter.Helpers.NumberParser.TryParseDouble(amountStr, out double amount) || amount <= 0)
            {
                if (amountStr != null)
                    MessageBox.Show("الرجاء إدخال مبلغ صحيح أكبر من الصفر.");
                return;
            }

            if (amount > debt.RemainingAmount + 0.01)
            {
                MessageBox.Show("لا يمكن سداد مبلغ أكبر من المتبقي للفاتورة.");
                return;
            }

            // 2. Ask for notes
            string? notes = DoubleShoter.Views.InputDialog.Show(
                Application.Current.MainWindow,
                "أدخل ملاحظات حول هذه الدفعة (اختياري):",
                $"سداد جزء من فاتورة طلب #{debt.OrderId}"
            );
            if (notes == null) return; // Cancelled

            // 3. Ask for payment method
            var methodResult = MessageBox.Show(
                "هل طريقة السداد نقداً (كاش)؟\n\nاضغط [نعم] للسداد نقداً (كاش)\nاضغط [لا] للسداد بواسطة بطاقة الدفع",
                "تحديد طريقة الدفع",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question
            );

            if (methodResult == MessageBoxResult.Cancel) return;

            string paymentMethod = methodResult == MessageBoxResult.Yes ? "Cash" : "Card";

            try
            {
                int? activeShiftId = _mainViewModel.ActiveShift?.Id;
                var debtorId = SelectedDebtor.Id;
                var debtorName = SelectedDebtor.Name;
                var debtId = debt.Id;
                var orderId = debt.OrderId;
                var userId = _mainViewModel.CurrentUser?.Id ?? 1;
                var cashierUsername = _mainViewModel.CurrentUser?.Username ?? "كاشير";

                await System.Threading.Tasks.Task.Run(() => DatabaseHelper.RecordDebtPayment(debtorId, debtId, amount, paymentMethod, notes, activeShiftId));
                await System.Threading.Tasks.Task.Run(() => DatabaseHelper.LogAction(userId, cashierUsername, "سداد دين محدد", $"سداد دين محدد للطلب #{orderId} بقيمة {amount:F2} ₪ كـ {paymentMethod} للمدين '{debtorName}'"));

                // Reload selected debtor details and debtor list
                await LoadDebtorsList(debtorId);

                MessageBox.Show("تم تسجيل دفعة الدين المحددة بنجاح.", "نجاح العملية", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء تسجيل الدفعة: {ex.Message}");
            }
        }

        [RelayCommand]
        private async System.Threading.Tasks.Task DeleteDebtPayment(DebtPayment payment)
        {
            if (payment == null || SelectedDebtor == null) return;

            var confirm = MessageBox.Show(
                $"هل أنت متأكد من التراجع عن دفعة السداد بقيمة {payment.AmountPaid:F2} ₪ وإعادتها كدين مستحق؟",
                "تأكيد التراجع عن الدفعة",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No,
                MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading
            );

            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                var paymentId = payment.Id;
                var amountPaid = payment.AmountPaid;
                var debtorId = SelectedDebtor.Id;
                var debtorName = SelectedDebtor.Name;
                var userId = _mainViewModel.CurrentUser?.Id ?? 1;
                var cashierUsername = _mainViewModel.CurrentUser?.Username ?? "كاشير";

                await System.Threading.Tasks.Task.Run(() => DatabaseHelper.DeleteDebtPayment(paymentId));
                await System.Threading.Tasks.Task.Run(() => DatabaseHelper.LogAction(userId, cashierUsername, "تراجع عن سداد دين", $"التراجع عن سداد دفعة دين بقيمة {amountPaid:F2} ₪ للمدين '{debtorName}'"));

                // Reload selected debtor details and debtor list
                await LoadDebtorsList(debtorId);

                MessageBox.Show("تم التراجع عن الدفعة بنجاح وإعادتها كدين مستحق على الزبون.", "نجاح العملية", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء التراجع عن الدفعة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        #endregion
    }

    public partial class POSOrderItem : ObservableObject
    {
        public int ProductId { get; set; }
        public string NameAr { get; set; } = string.Empty;
        public double BasePrice { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Price))]
        private int _quantity;

        [ObservableProperty]
        private string _modifiers = string.Empty;

        [ObservableProperty]
        private string _selectedSize = string.Empty;

        [ObservableProperty]
        private string _note = string.Empty;

        public double Price => BasePrice * Quantity;
    }
}
