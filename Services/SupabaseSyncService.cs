using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using DoubleShoter.DataAccess;
using DoubleShoter.Helpers;
using DoubleShoter.Models;
using DoubleShoter.ViewModels;

namespace DoubleShoter.Services
{
    public partial class SupabaseSyncService
    {
        private static SupabaseSyncService? _instance;
        public static SupabaseSyncService Instance => _instance ??= new SupabaseSyncService();

        private readonly HttpClient _http;
        private CancellationTokenSource? _cts;
        private volatile bool _isRunning = false;
        private readonly SemaphoreSlim _pushMenuLock = new(1, 1);

        private readonly ConcurrentDictionary<int, DateTime> _localCashierEditTimes = new();
        private readonly ConcurrentDictionary<int, DateTime> _freedTableCooldowns = new();
        private readonly ConcurrentDictionary<int, string> _syncedOrderFingerprints = new();
        private readonly ConcurrentDictionary<long, int> _printJobFailures = new();
        private readonly ConcurrentDictionary<long, DateTime> _printedJobIds = new();

        private bool _isConnected = false;
        public bool IsConnected
        {
            get => _isConnected;
            private set
            {
                if (_isConnected != value)
                {
                    _isConnected = value;
                    ConnectionStatusChanged?.Invoke(_isConnected);
                }
            }
        }

        public event Action<bool>? ConnectionStatusChanged;
        public event Action<string, int, string>? OnWaiterOrderNotification;

        private SupabaseSyncService()
        {
            _http = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(8)
            };
        }

        public void Start()
        {
            if (_isRunning) return;
            _isRunning = true;
            _cts = new CancellationTokenSource();
            DatabaseHelper.LocalDomainMutated -= OnLocalDomainMutated;
            DatabaseHelper.LocalDomainMutated += OnLocalDomainMutated;
            _ = Task.Run(() => BackgroundSyncLoop(_cts.Token));
        }

        public void Stop()
        {
            _isRunning = false;
            DatabaseHelper.LocalDomainMutated -= OnLocalDomainMutated;
            try { _cts?.Cancel(); } catch { }
            lock (_debounceLock)
            {
                try { _debouncePushCts?.Cancel(); } catch { }
            }
        }

        public static string ComputeWaiterPinHash(string pin)
        {
            string normalized = NumberParser.NormalizeDigits((pin ?? string.Empty).Trim());
            byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes("roma_pin_v1:" + normalized));
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }

        public static string ComputeOrderFingerprint(int tableNumber, double total, double discount, string? notes, string itemsJson)
        {
            string raw = string.Format(
                CultureInfo.InvariantCulture,
                "{0}|{1:F2}|{2:F2}|{3}|{4}",
                tableNumber,
                Math.Round(total, 2),
                Math.Round(discount, 2),
                notes ?? string.Empty,
                itemsJson ?? "[]");
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
            return Convert.ToHexString(hash);
        }

        private async Task BackgroundSyncLoop(CancellationToken ct)
        {
            try
            {
                // Short initial delay on startup so Login UI renders instantaneously
                await Task.Delay(1200, ct).ConfigureAwait(false);

                // Pull-first unified cloud sync BEFORE any push (protects shop data from fresh/empty PCs!)
                if (IsConfigured())
                {
                    await SyncAllDomainsCycleAsync(ct).ConfigureAwait(false);
                }

                while (!ct.IsCancellationRequested && _isRunning)
                {
                    try
                    {
                        if (IsConfigured())
                        {
                            bool okDomains = await SyncAllDomainsCycleAsync(ct).ConfigureAwait(false);
                            bool okNotif = await PollNotificationsAsync(ct).ConfigureAwait(false);
                            bool okOrders = await PollActiveOrdersAsync(ct).ConfigureAwait(false);
                            bool okPrint = await PollPrintJobsAsync(ct).ConfigureAwait(false);
                            IsConnected = okDomains && okNotif && okOrders && okPrint;
                        }
                        else
                        {
                            IsConnected = false;
                        }
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        IsConnected = false;
                        System.Diagnostics.Debug.WriteLine($"BackgroundSyncLoop cycle error: {ex.Message}");
                    }

                    // Prune old printed job cache entries (older than 2 hours)
                    PrunePrintedJobCache();

                    // Poll interval: 3 seconds for near-instant responsiveness
                    await Task.Delay(3000, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown
            }
        }

        private void PrunePrintedJobCache()
        {
            if (_printedJobIds.Count <= 100) return;
            var cutoff = DateTime.UtcNow.AddHours(-2);
            foreach (var kv in _printedJobIds)
            {
                if (kv.Value < cutoff)
                {
                    _printedJobIds.TryRemove(kv.Key, out _);
                }
            }
        }

        private bool IsConfigured()
        {
            var url = SettingsHelper.Current.SupabaseUrl;
            var key = SettingsHelper.Current.SupabaseAnonKey;
            return SettingsHelper.Current.AutoCloudSync &&
                   !string.IsNullOrWhiteSpace(url) &&
                   !string.IsNullOrWhiteSpace(key) &&
                   !url.Contains("YOUR-PROJECT", StringComparison.OrdinalIgnoreCase);
        }

        private HttpRequestMessage CreateRequest(HttpMethod method, string endpoint, object? body = null, bool preferMinimal = false)
        {
            var url = SettingsHelper.Current.SupabaseUrl.TrimEnd('/') + "/rest/v1/" + endpoint;
            var req = new HttpRequestMessage(method, url);
            req.Headers.Add("apikey", SettingsHelper.Current.SupabaseAnonKey);
            req.Headers.Add("Authorization", "Bearer " + SettingsHelper.Current.SupabaseAnonKey);
            req.Headers.Add("Prefer", preferMinimal ? "return=minimal" : "return=representation");

            if (body != null)
            {
                string json = JsonSerializer.Serialize(body);
                req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }
            return req;
        }

        public async Task PushMenuToCloudAsync()
        {
            if (!IsConfigured()) return;

            if (!await _pushMenuLock.WaitAsync(0).ConfigureAwait(false))
            {
                // Another push is already in flight; skip redundant burst
                return;
            }

            try
            {
                // NEVER force-overwrite or reset local menu here! Respect owner customizations & archives.
                var categories = DatabaseHelper.GetCategories();
                var products = DatabaseHelper.GetProducts(false); // only active products

                var categoryDtos = categories.Select(c => new
                {
                    id = c.Id,
                    nameAr = c.NameAr,
                    icon = c.Icon,
                    imagePath = ResolveCloudImage(c.ImagePath)
                }).ToList();

                var productDtos = products.Select(p => new
                {
                    id = p.Id,
                    nameAr = p.NameAr,
                    categoryId = p.CategoryId,
                    price = p.Price,
                    unit = p.Unit,
                    imagePath = ResolveCloudImage(p.ImagePath),
                    sizes = p.Sizes ?? new List<ProductSize>(),
                    modifiers = ParseModifiersList(p.ModifiersJson)
                }).ToList();

                // NEVER overwrite waiters_json during automatic menu sync so local per-PC Admin PINs never leak!
                var menuPayload = new
                {
                    categories_json = categoryDtos,
                    products_json = productDtos,
                    updated_at = DateTime.UtcNow
                };

                using var req = CreateRequest(HttpMethod.Patch, "omerta_menu?id=eq.1", menuPayload, preferMinimal: true);
                using var res = await _http.SendAsync(req).ConfigureAwait(false);
                if (!res.IsSuccessStatusCode)
                {
                    System.Diagnostics.Debug.WriteLine($"PushMenuToCloudAsync HTTP {(int)res.StatusCode}");
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"PushMenuToCloudAsync failed: {ex.Message}");
            }
            finally
            {
                _pushMenuLock.Release();
            }
        }

        public async Task SyncTablesToCloudAsync()
        {
            if (!IsConfigured()) return;
            try
            {
                var localTables = DatabaseHelper.GetTables();
                if (localTables.Count == 0) return;

                var now = DateTime.UtcNow;
                var tableRows = localTables.Select(t => new
                {
                    id = t.Number,
                    number = t.Number,
                    status = t.Status == "Occupied" ? "Occupied" : "Available",
                    updated_at = now
                }).ToList();

                using var upsertReq = CreateRequest(HttpMethod.Post, "omerta_tables?on_conflict=id", tableRows, preferMinimal: true);
                upsertReq.Headers.Remove("Prefer");
                upsertReq.Headers.Add("Prefer", "resolution=merge-duplicates,return=minimal");
                using var upsertRes = await _http.SendAsync(upsertReq).ConfigureAwait(false);
                if (!upsertRes.IsSuccessStatusCode)
                {
                    System.Diagnostics.Debug.WriteLine($"SyncTablesToCloudAsync upsert HTTP {(int)upsertRes.StatusCode}");
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"SyncTablesToCloudAsync failed: {ex.Message}");
            }
        }

        private static bool IsAllowedOnGarson(string? role)
        {
            if (string.IsNullOrWhiteSpace(role)) return false;
            string r = role.Trim();
            return r.Equals("Waiter", StringComparison.OrdinalIgnoreCase) ||
                   r == "جارسون" ||
                   r == "جرسون" ||
                   r.Equals("Admin", StringComparison.OrdinalIgnoreCase) ||
                   r == "مدير النظام";
        }

        private static string? ResolveCloudImage(string? imagePath)
        {
            if (string.IsNullOrWhiteSpace(imagePath)) return null;

            if (imagePath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                imagePath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return ImageCacheHelper.OptimizeUrl(imagePath, 200);
            }

            if (imagePath.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                return imagePath;
            }

            return Path.GetFileName(imagePath.Trim());
        }

        private static List<string> ParseModifiersList(string? jsonOrCsv)
        {
            if (string.IsNullOrWhiteSpace(jsonOrCsv)) return new List<string>();
            try
            {
                if (jsonOrCsv.TrimStart().StartsWith("["))
                {
                    return JsonSerializer.Deserialize<List<string>>(jsonOrCsv) ?? new List<string>();
                }
                return jsonOrCsv.Split(new[] { ',', '،' }, StringSplitOptions.RemoveEmptyEntries)
                               .Select(s => s.Trim())
                               .Where(s => !string.IsNullOrEmpty(s))
                               .ToList();
            }
            catch
            {
                return new List<string>();
            }
        }

        public async Task FreeTableInCloudAsync(int tableId, int tableNumber, int? orderId = null, string orderStatus = "Paid")
        {
            if (!IsConfigured() || tableNumber <= 0) return;
            try
            {
                var now = DateTime.UtcNow;
                _freedTableCooldowns[tableNumber] = now;
                _localCashierEditTimes[tableNumber] = now;
                _syncedOrderFingerprints[tableNumber] = $"FREED_{now.Ticks}";

                // 1. Mark active order(s) for this table as Paid/Cancelled in Cloud FIRST
                var orderUpdate = new
                {
                    status = orderStatus,
                    updated_at = now
                };
                using var reqOrder = CreateRequest(HttpMethod.Patch, $"omerta_orders?table_number=eq.{tableNumber}&status=eq.Active", orderUpdate, preferMinimal: true);
                using var resOrder = await _http.SendAsync(reqOrder).ConfigureAwait(false);

                // 2. Mark table as Available in Cloud
                var tableUpdate = new
                {
                    status = "Available",
                    current_order_id = (object?)null,
                    occupied_since = (object?)null,
                    updated_at = now
                };
                using var reqTable = CreateRequest(HttpMethod.Patch, $"omerta_tables?number=eq.{tableNumber}", tableUpdate, preferMinimal: true);
                using var resTable = await _http.SendAsync(reqTable).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error in FreeTableInCloudAsync: {ex.Message}");
            }
        }

        public async Task SyncOrderToCloudAsync(int tableId, int tableNumber, string cashierOrWaiterName, List<OrderItem> items, double total, double discount, string? notes)
        {
            // Never sync takeaway orders (tableNumber <= 0) to omerta_orders
            if (!IsConfigured() || tableNumber <= 0) return;
            try
            {
                var itemsDto = items.Select(i => new
                {
                    productId = i.ProductId,
                    nameAr = i.NameAr,
                    unitPrice = i.Price,
                    price = i.Price,
                    quantity = i.Quantity,
                    modifiers = ParseModifiersList(i.Modifiers),
                    sizeName = string.IsNullOrEmpty(i.SelectedSize) ? null : i.SelectedSize,
                    note = string.IsNullOrEmpty(i.Note) ? null : i.Note
                }).ToList();

                _localCashierEditTimes[tableNumber] = DateTime.UtcNow;
                string itemsSerialized = JsonSerializer.Serialize(itemsDto);
                _syncedOrderFingerprints[tableNumber] = ComputeOrderFingerprint(tableNumber, total, discount, notes, itemsSerialized);

                // 1. Check if active order exists for this table in Supabase
                using var checkReq = CreateRequest(HttpMethod.Get, $"omerta_orders?table_number=eq.{tableNumber}&status=eq.Active&select=id&order=updated_at.desc&limit=1");
                using var checkRes = await _http.SendAsync(checkReq).ConfigureAwait(false);
                long existingCloudOrderId = 0;
                if (checkRes.IsSuccessStatusCode)
                {
                    string checkJson = await checkRes.Content.ReadAsStringAsync().ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(checkJson);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                    {
                        existingCloudOrderId = doc.RootElement[0].GetProperty("id").GetInt64();
                    }
                }

                var now = DateTime.UtcNow;
                if (existingCloudOrderId > 0)
                {
                    var updatePayload = new
                    {
                        items_json = itemsDto,
                        total_amount = Math.Round(Math.Max(0, total), 2),
                        discount = Math.Round(Math.Max(0, discount), 2),
                        notes = notes ?? "",
                        waiter_name = cashierOrWaiterName,
                        updated_at = now
                    };
                    using var patchReq = CreateRequest(HttpMethod.Patch, $"omerta_orders?id=eq.{existingCloudOrderId}", updatePayload, preferMinimal: true);
                    using var patchRes = await _http.SendAsync(patchReq).ConfigureAwait(false);

                    // Update table status WITHOUT resetting occupied_since
                    var tableUpdate = new
                    {
                        status = "Occupied",
                        updated_at = now
                    };
                    using var tableReq = CreateRequest(HttpMethod.Patch, $"omerta_tables?number=eq.{tableNumber}", tableUpdate, preferMinimal: true);
                    using var tableRes = await _http.SendAsync(tableReq).ConfigureAwait(false);
                }
                else
                {
                    var insertPayload = new
                    {
                        table_id = tableNumber,
                        table_number = tableNumber,
                        waiter_name = cashierOrWaiterName,
                        items_json = itemsDto,
                        total_amount = Math.Round(Math.Max(0, total), 2),
                        discount = Math.Round(Math.Max(0, discount), 2),
                        notes = notes ?? "",
                        status = "Active"
                    };
                    using var insertReq = CreateRequest(HttpMethod.Post, "omerta_orders", insertPayload, preferMinimal: true);
                    using var insertRes = await _http.SendAsync(insertReq).ConfigureAwait(false);

                    // Newly occupied table: set occupied_since once
                    var tableUpdate = new
                    {
                        status = "Occupied",
                        occupied_since = now,
                        updated_at = now
                    };
                    using var tableReq = CreateRequest(HttpMethod.Patch, $"omerta_tables?number=eq.{tableNumber}", tableUpdate, preferMinimal: true);
                    using var tableRes = await _http.SendAsync(tableReq).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error in SyncOrderToCloudAsync: {ex.Message}");
            }
        }

        public async Task OccupyTableInCloudAsync(int tableId, int tableNumber, int orderId, double total)
        {
            if (!IsConfigured() || tableNumber <= 0) return;
            try
            {
                var tableUpdate = new
                {
                    status = "Occupied",
                    current_order_id = orderId,
                    occupied_since = DateTime.UtcNow,
                    updated_at = DateTime.UtcNow
                };
                using var reqTable = CreateRequest(HttpMethod.Patch, $"omerta_tables?number=eq.{tableNumber}", tableUpdate, preferMinimal: true);
                using var resTable = await _http.SendAsync(reqTable).ConfigureAwait(false);
            }
            catch { }
        }

        public async Task TransferTableInCloudAsync(int sourceTableId, int sourceTableNum, int targetTableId, int targetTableNum, int orderId, string cashierName)
        {
            if (!IsConfigured() || sourceTableNum <= 0 || targetTableNum <= 0) return;
            try
            {
                var now = DateTime.UtcNow;
                _freedTableCooldowns[sourceTableNum] = now;
                _localCashierEditTimes[sourceTableNum] = now;
                _localCashierEditTimes[targetTableNum] = now;

                // 1. Free source table in Cloud
                var sourceTableUpdate = new
                {
                    status = "Available",
                    current_order_id = (object?)null,
                    occupied_since = (object?)null,
                    updated_at = now
                };
                using var reqSrc = CreateRequest(HttpMethod.Patch, $"omerta_tables?number=eq.{sourceTableNum}", sourceTableUpdate, preferMinimal: true);
                using var resSrc = await _http.SendAsync(reqSrc).ConfigureAwait(false);

                // 2. Occupy target table in Cloud
                var targetTableUpdate = new
                {
                    status = "Occupied",
                    current_order_id = orderId,
                    occupied_since = now,
                    updated_at = now
                };
                using var reqTgt = CreateRequest(HttpMethod.Patch, $"omerta_tables?number=eq.{targetTableNum}", targetTableUpdate, preferMinimal: true);
                using var resTgt = await _http.SendAsync(reqTgt).ConfigureAwait(false);

                // 3. Move active order to target table_number in Cloud
                var orderUpdate = new
                {
                    table_id = targetTableNum,
                    table_number = targetTableNum,
                    updated_at = now
                };
                using var reqOrder = CreateRequest(HttpMethod.Patch, $"omerta_orders?table_number=eq.{sourceTableNum}&status=eq.Active", orderUpdate, preferMinimal: true);
                using var resOrder = await _http.SendAsync(reqOrder).ConfigureAwait(false);

                // 4. Log audit in Cloud
                var audit = new
                {
                    user_name = cashierName,
                    action = "نقل طاولة",
                    table_number = targetTableNum,
                    details = $"تم نقل الطلب من طاولة {sourceTableNum} إلى طاولة {targetTableNum}"
                };
                using var reqAudit = CreateRequest(HttpMethod.Post, "omerta_audit_logs", audit, preferMinimal: true);
                using var resAudit = await _http.SendAsync(reqAudit).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error in TransferTableInCloudAsync: {ex.Message}");
            }
        }

        public async Task MergeTablesInCloudAsync(
            int sourceTableId,
            int sourceTableNum,
            int targetTableId,
            int targetTableNum,
            int sourceOrderId,
            int targetOrderId,
            List<OrderItem> mergedItems,
            double newTotal,
            string cashierName,
            double newDiscount = 0,
            string? notes = null)
        {
            if (!IsConfigured() || sourceTableNum <= 0 || targetTableNum <= 0) return;
            try
            {
                var now = DateTime.UtcNow;
                _freedTableCooldowns[sourceTableNum] = now;
                _localCashierEditTimes[sourceTableNum] = now;
                _localCashierEditTimes[targetTableNum] = now;

                // 1. Free source table in Cloud
                var sourceTableUpdate = new
                {
                    status = "Available",
                    current_order_id = (object?)null,
                    occupied_since = (object?)null,
                    updated_at = now
                };
                using var reqSrc = CreateRequest(HttpMethod.Patch, $"omerta_tables?number=eq.{sourceTableNum}", sourceTableUpdate, preferMinimal: true);
                using var resSrc = await _http.SendAsync(reqSrc).ConfigureAwait(false);

                // 2. Mark source order as Merged in Cloud
                var srcOrderUpdate = new
                {
                    status = "Merged",
                    updated_at = now
                };
                using var reqSrcOrder = CreateRequest(HttpMethod.Patch, $"omerta_orders?table_number=eq.{sourceTableNum}&status=eq.Active", srcOrderUpdate, preferMinimal: true);
                using var resSrcOrder = await _http.SendAsync(reqSrcOrder).ConfigureAwait(false);

                // 3. Update target order with merged items, preserved discount, and merged notes
                var itemsDto = mergedItems.Select(i => new
                {
                    productId = i.ProductId,
                    nameAr = i.NameAr,
                    quantity = i.Quantity,
                    unitPrice = i.Price,
                    price = i.Price,
                    modifiers = ParseModifiersList(i.Modifiers),
                    sizeName = string.IsNullOrEmpty(i.SelectedSize) ? null : i.SelectedSize,
                    note = string.IsNullOrEmpty(i.Note) ? null : i.Note
                }).ToList();

                _syncedOrderFingerprints[targetTableNum] = ComputeOrderFingerprint(
                    targetTableNum, newTotal, newDiscount, notes, JsonSerializer.Serialize(itemsDto));

                var tgtOrderUpdate = new
                {
                    items_json = itemsDto,
                    total_amount = Math.Round(Math.Max(0, newTotal), 2),
                    discount = Math.Round(Math.Max(0, newDiscount), 2),
                    notes = notes ?? "",
                    updated_at = now
                };
                using var reqTgtOrder = CreateRequest(HttpMethod.Patch, $"omerta_orders?table_number=eq.{targetTableNum}&status=eq.Active", tgtOrderUpdate, preferMinimal: true);
                using var resTgtOrder = await _http.SendAsync(reqTgtOrder).ConfigureAwait(false);

                // 4. Log audit in Cloud
                var audit = new
                {
                    user_name = cashierName,
                    action = "دمج طاولات",
                    table_number = targetTableNum,
                    details = $"تم دمج طلب طاولة {sourceTableNum} مع طاولة {targetTableNum}"
                };
                using var reqAudit = CreateRequest(HttpMethod.Post, "omerta_audit_logs", audit, preferMinimal: true);
                using var resAudit = await _http.SendAsync(reqAudit).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error in MergeTablesInCloudAsync: {ex.Message}");
            }
        }

        private async Task<bool> PollNotificationsAsync(CancellationToken ct)
        {
            try
            {
                using var req = CreateRequest(HttpMethod.Get, "omerta_notifications?is_read=eq.false&order=created_at.asc&limit=20");
                using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (!res.IsSuccessStatusCode) return false;

                string json = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
                {
                    foreach (var elem in root.EnumerateArray())
                    {
                        long id = elem.GetProperty("id").GetInt64();
                        int tableNumber = elem.GetProperty("table_number").GetInt32();
                        string waiterName = elem.TryGetProperty("waiter_name", out var wProp) ? (wProp.GetString() ?? "جارسون") : "جارسون";
                        string message = elem.TryGetProperty("message", out var mProp) ? (mProp.GetString() ?? "") : "";

                        // AWAIT mark-as-read before disposing markReq!
                        using var markReq = CreateRequest(HttpMethod.Patch, $"omerta_notifications?id=eq.{id}", new { is_read = true }, preferMinimal: true);
                        using var markRes = await _http.SendAsync(markReq, ct).ConfigureAwait(false);

                        // Trigger UI Notification & Sound on Main thread
                        Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            SoundHelper.PlayClick();
                            OnWaiterOrderNotification?.Invoke(waiterName, tableNumber, message);
                        }));
                    }
                }
                return true;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"PollNotificationsAsync error: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> PollActiveOrdersAsync(CancellationToken ct)
        {
            try
            {
                // 1. Sync ALL Active Orders (limit=200 eliminates silent 20-order truncation)
                using var req = CreateRequest(HttpMethod.Get, "omerta_orders?status=eq.Active&order=updated_at.desc&limit=200");
                using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (!res.IsSuccessStatusCode) return false;

                string json = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                var tables = DatabaseHelper.GetTables();
                var activeTableNumbers = new HashSet<int>();
                var seenTablesThisPoll = new HashSet<int>();

                if (root.ValueKind == JsonValueKind.Array)
                {
                    foreach (var elem in root.EnumerateArray())
                    {
                        int tableNumber = elem.TryGetProperty("table_number", out var tnProp) ? tnProp.GetInt32() : 0;
                        if (tableNumber <= 0) continue; // Ignore any legacy table_number=0 takeaway leak

                        if (!seenTablesThisPoll.Add(tableNumber))
                        {
                            continue;
                        }

                        string waiterName = elem.TryGetProperty("waiter_name", out var wProp) ? (wProp.GetString() ?? "جارسون") : "جارسون";
                        string itemsJson = elem.TryGetProperty("items_json", out var ijProp) ? ijProp.GetRawText() : "[]";
                        double total = elem.TryGetProperty("total_amount", out var taProp) && taProp.ValueKind == JsonValueKind.Number ? taProp.GetDouble() : 0;
                        double discount = elem.TryGetProperty("discount", out var dProp) && dProp.ValueKind == JsonValueKind.Number ? dProp.GetDouble() : 0;
                        string orderNotes = elem.TryGetProperty("notes", out var nProp) ? (nProp.GetString() ?? "") : "";
                        string updatedAt = elem.TryGetProperty("updated_at", out var upProp) ? (upProp.GetString() ?? "") : "";

                        // 🛡️ 1. Check Freed Table Cooldown: NEVER re-open a table that was recently paid/freed locally!
                        if (_freedTableCooldowns.TryGetValue(tableNumber, out var freedTime))
                        {
                            bool isNewerOrder = false;
                            if (!string.IsNullOrEmpty(updatedAt) && DateTime.TryParse(updatedAt, null, DateTimeStyles.AdjustToUniversal, out var cloudTime))
                            {
                                if (cloudTime > freedTime.AddSeconds(2))
                                {
                                    isNewerOrder = true;
                                    _freedTableCooldowns.TryRemove(tableNumber, out _);
                                }
                            }

                            if (!isNewerOrder)
                            {
                                // Stale order echo from cloud: await PATCH to heal cloud state cleanly
                                using var fixReq = CreateRequest(HttpMethod.Patch, $"omerta_orders?table_number=eq.{tableNumber}&status=eq.Active", new { status = "Paid", updated_at = DateTime.UtcNow }, preferMinimal: true);
                                using var fixRes = await _http.SendAsync(fixReq, ct).ConfigureAwait(false);
                                continue;
                            }
                        }

                        // Record as active BEFORE checking local edit cooldown so Step 2 never mistakes it for freed!
                        activeTableNumbers.Add(tableNumber);

                        // 🛡️ 2. If this table was modified locally by the Cashier within the last 15 seconds, skip cloud echo!
                        if (_localCashierEditTimes.TryGetValue(tableNumber, out var lastLocalEdit) && (DateTime.UtcNow - lastLocalEdit).TotalSeconds < 15)
                        {
                            continue;
                        }

                        string currentFingerprint = ComputeOrderFingerprint(tableNumber, total, discount, orderNotes, itemsJson);
                        if (_syncedOrderFingerprints.TryGetValue(tableNumber, out var prevFingerprint) && prevFingerprint == currentFingerprint)
                        {
                            continue;
                        }

                        // Parse items strictly BEFORE updating SQLite — abort if JSON is malformed!
                        if (!TryParseCloudOrderItems(itemsJson, out var itemsList))
                        {
                            System.Diagnostics.Debug.WriteLine($"Skipping malformed items_json for table {tableNumber}");
                            continue;
                        }

                        _syncedOrderFingerprints[tableNumber] = currentFingerprint;
                        var table = tables.FirstOrDefault(t => t.Number == tableNumber);
                        if (table != null)
                        {
                            int orderId = 0;
                            if (table.Status != "Occupied" || !table.CurrentOrderId.HasValue)
                            {
                                var order = DatabaseHelper.OpenTable(table.Id, 1);
                                orderId = order.Id;
                            }
                            else
                            {
                                orderId = table.CurrentOrderId.Value;
                            }

                            if (orderId > 0)
                            {
                                DatabaseHelper.UpdateActiveOrderItems(orderId, itemsList, total, discount, orderNotes);
                                DatabaseHelper.LogAction(1, waiterName, "طلب طاولة عن بُعد", $"تم استلام طلب طاولة {tableNumber} بمبلغ {total:F2} ₪ من تطبيق الجارسون ({waiterName})" + (!string.IsNullOrEmpty(orderNotes) ? $" (ملاحظة: {orderNotes})" : ""));

                                Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                                {
                                    if (POSViewModel.ActiveInstance != null)
                                    {
                                        _ = POSViewModel.ActiveInstance.OnRemoteTableOrderReceivedAsync(tableNumber, waiterName, total);
                                    }
                                }));
                            }
                        }
                    }
                }

                // 2. Sync EXPLICIT Remote Table Closures (Cancelled, Paid, or Merged on another POS / Garson!):
                // NEVER wipe a local Occupied table just because cloud omerta_tables says Available (which happens when POS was offline!).
                // Only free a local Occupied table when cloud explicitly recorded a newer Cancelled/Paid/Merged order for it!
                using var reqCancelled = CreateRequest(HttpMethod.Get, "omerta_orders?status=in.(Cancelled,Paid,Merged)&order=updated_at.desc&limit=50&select=table_number,updated_at,status");
                using var resCancelled = await _http.SendAsync(reqCancelled, ct).ConfigureAwait(false);
                if (resCancelled.IsSuccessStatusCode)
                {
                    string jsonCancelled = await resCancelled.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    using var docCancelled = JsonDocument.Parse(jsonCancelled);
                    if (docCancelled.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        var latestClosureByTable = new Dictionary<int, (DateTime UpdatedUtc, string Status)>();
                        foreach (var cElem in docCancelled.RootElement.EnumerateArray())
                        {
                            int tNum = cElem.TryGetProperty("table_number", out var tn) ? tn.GetInt32() : 0;
                            string upStr = cElem.TryGetProperty("updated_at", out var up) ? (up.GetString() ?? "") : "";
                            string st = cElem.TryGetProperty("status", out var stProp) ? (stProp.GetString() ?? "Cancelled") : "Cancelled";
                            if (tNum > 0 && !latestClosureByTable.ContainsKey(tNum) &&
                                DateTime.TryParse(upStr, null, DateTimeStyles.AdjustToUniversal, out var closeUtc))
                            {
                                latestClosureByTable[tNum] = (closeUtc, st);
                            }
                        }

                        bool freedAny = false;
                        bool needsDomainRefresh = false;
                        foreach (var localTable in tables.Where(t => t.Status == "Occupied" && t.CurrentOrderId.HasValue))
                        {
                            int tNum = localTable.Number;
                            if (activeTableNumbers.Contains(tNum)) continue;
                            if (!latestClosureByTable.TryGetValue(tNum, out var closure)) continue;

                            // Protect tables recently edited by local cashier
                            if (_localCashierEditTimes.TryGetValue(tNum, out var lastEdit) && closure.UpdatedUtc <= lastEdit.AddSeconds(2))
                            {
                                continue;
                            }

                            var localOrder = DatabaseHelper.GetOrder(localTable.CurrentOrderId!.Value);
                            if (localOrder == null) continue;
                            DateTime localCreatedUtc = DateTime.SpecifyKind(localOrder.CreatedAt, DateTimeKind.Local).ToUniversalTime();

                            // Only reconcile if cloud closure happened strictly AFTER the local order was opened!
                            if (closure.UpdatedUtc > localCreatedUtc.AddSeconds(5))
                            {
                                _syncedOrderFingerprints.TryRemove(tNum, out _);
                                if (string.Equals(closure.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
                                {
                                    DatabaseHelper.CancelActiveOrderAndFreeTable(localTable.Id, localTable.CurrentOrderId);
                                    freedAny = true;
                                }
                                else
                                {
                                    // Paid or Merged on another POS: pull canonical Paid/Merged order + table state via roma_sync_domains
                                    needsDomainRefresh = true;
                                }
                            }
                        }

                        if (needsDomainRefresh)
                        {
                            await SyncAllDomainsCycleAsync(ct).ConfigureAwait(false);
                        }

                        if (freedAny)
                        {
                            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                            {
                                if (POSViewModel.ActiveInstance != null)
                                {
                                    _ = POSViewModel.ActiveInstance.OnRemoteTableOrderReceivedAsync(0, "تحديث", 0);
                                }
                            }));
                        }
                    }
                }

                return true;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"PollActiveOrdersAsync error: {ex.Message}");
                return false;
            }
        }

        private static bool TryParseCloudOrderItems(string itemsJson, out List<OrderItem> itemsList)
        {
            itemsList = new List<OrderItem>();
            try
            {
                using var itemsDoc = JsonDocument.Parse(itemsJson);
                if (itemsDoc.RootElement.ValueKind != JsonValueKind.Array) return false;

                foreach (var itemElem in itemsDoc.RootElement.EnumerateArray())
                {
                    string mods = "";
                    if (itemElem.TryGetProperty("modifiers", out var modsProp))
                    {
                        if (modsProp.ValueKind == JsonValueKind.Array)
                        {
                            mods = string.Join(", ", modsProp.EnumerateArray().Select(m => m.GetString()).Where(s => !string.IsNullOrWhiteSpace(s)));
                        }
                        else if (modsProp.ValueKind == JsonValueKind.String)
                        {
                            mods = modsProp.GetString() ?? "";
                        }
                    }

                    double price = 0;
                    if (itemElem.TryGetProperty("unitPrice", out var up) && up.ValueKind == JsonValueKind.Number)
                        price = up.GetDouble();
                    else if (itemElem.TryGetProperty("price", out var p) && p.ValueKind == JsonValueKind.Number)
                        price = p.GetDouble();

                    itemsList.Add(new OrderItem
                    {
                        ProductId = itemElem.TryGetProperty("productId", out var pid) && pid.ValueKind == JsonValueKind.Number ? pid.GetInt32() : 0,
                        NameAr = itemElem.TryGetProperty("nameAr", out var na) ? (na.GetString() ?? "") : "",
                        Quantity = itemElem.TryGetProperty("quantity", out var q) && q.ValueKind == JsonValueKind.Number ? Math.Max(1, q.GetInt32()) : 1,
                        Price = price,
                        Modifiers = mods,
                        SelectedSize = itemElem.TryGetProperty("sizeName", out var sn) && sn.ValueKind == JsonValueKind.String ? (sn.GetString() ?? "") : "",
                        Note = itemElem.TryGetProperty("note", out var nt) && nt.ValueKind == JsonValueKind.String ? (nt.GetString() ?? "") : ""
                    });
                }
                return true;
            }
            catch
            {
                itemsList.Clear();
                return false;
            }
        }

        private async Task<bool> PollPrintJobsAsync(CancellationToken ct)
        {
            try
            {
                using var req = CreateRequest(HttpMethod.Get, "omerta_print_jobs?status=eq.Pending&order=created_at.asc&limit=10");
                using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (!res.IsSuccessStatusCode) return false;

                string json = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
                {
                    foreach (var elem in root.EnumerateArray())
                    {
                        long jobId = elem.GetProperty("id").GetInt64();
                        string targetPrinter = elem.TryGetProperty("target_printer", out var tp) ? (tp.GetString() ?? "all") : "all";
                        int tableNumber = elem.TryGetProperty("table_number", out var tn) ? tn.GetInt32() : 0;
                        string waiterName = elem.TryGetProperty("waiter_name", out var wProp) ? (wProp.GetString() ?? "جارسون") : "جارسون";
                        string itemsJson = elem.TryGetProperty("items_json", out var ij) ? ij.GetRawText() : "[]";
                        string orderNotes = elem.TryGetProperty("notes", out var nProp) ? (nProp.GetString() ?? "") : (elem.TryGetProperty("order_notes", out var onProp) ? (onProp.GetString() ?? "") : "");

                        // Deduplicate: if we already printed this job locally and only the status PATCH failed earlier, re-PATCH without double-printing!
                        bool printed;
                        if (_printedJobIds.ContainsKey(jobId))
                        {
                            printed = true;
                        }
                        else
                        {
                            printed = await ExecutePrintJobOnDispatcherAsync(targetPrinter, tableNumber, waiterName, itemsJson, orderNotes, ct).ConfigureAwait(false);
                            if (printed)
                            {
                                _printedJobIds[jobId] = DateTime.UtcNow;
                            }
                        }

                        if (printed)
                        {
                            _printJobFailures.TryRemove(jobId, out _);
                            using var markReq = CreateRequest(HttpMethod.Patch, $"omerta_print_jobs?id=eq.{jobId}", new { status = "Printed" }, preferMinimal: true);
                            using var markRes = await _http.SendAsync(markReq, ct).ConfigureAwait(false);
                        }
                        else
                        {
                            int attempts = _printJobFailures.AddOrUpdate(jobId, 1, (_, count) => count + 1);
                            System.Diagnostics.Debug.WriteLine($"Remote print job #{jobId} failed to print on table {tableNumber}. Attempt {attempts}/5");

                            if (attempts == 1)
                            {
                                ToastManager.ShowError($"طابعة المطبخ/البار لا تستجيب لطلب طاولة {tableNumber}. سيتم إعادة المحاولة تلقائياً...", "تنبيه طابعة المطبخ");
                            }
                            else if (attempts >= 5)
                            {
                                ToastManager.ShowError($"تعذر طباعة طلب طاولة {tableNumber} في المطبخ بعد 5 محاولات. يرجى فحص تشغيل الطابعة والورق.", "خطأ في الطابعة");
                                using var markReq = CreateRequest(HttpMethod.Patch, $"omerta_print_jobs?id=eq.{jobId}", new { status = "Failed" }, preferMinimal: true);
                                using var markRes = await _http.SendAsync(markReq, ct).ConfigureAwait(false);
                                _printJobFailures.TryRemove(jobId, out _);
                            }
                        }
                    }
                }
                return true;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error polling print jobs: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> ExecutePrintJobOnDispatcherAsync(string targetPrinter, int tableNumber, string waiterName, string itemsJson, string orderNotes, CancellationToken ct)
        {
            var app = Application.Current;
            if (app == null || ct.IsCancellationRequested) return false;

            try
            {
                return await app.Dispatcher.InvokeAsync(() =>
                {
                    try
                    {
                        SettingsHelper.Load();

                        var items = new List<POSOrderItem>();
                        using var doc = JsonDocument.Parse(itemsJson);
                        if (doc.RootElement.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var itemElem in doc.RootElement.EnumerateArray())
                            {
                                string mods = "";
                                if (itemElem.TryGetProperty("modifiers", out var modsProp))
                                {
                                    if (modsProp.ValueKind == JsonValueKind.Array)
                                    {
                                        mods = string.Join(", ", modsProp.EnumerateArray().Select(m => m.GetString()).Where(s => !string.IsNullOrWhiteSpace(s)));
                                    }
                                    else if (modsProp.ValueKind == JsonValueKind.String)
                                    {
                                        mods = modsProp.GetString() ?? "";
                                    }
                                }

                                string note = "";
                                if (itemElem.TryGetProperty("note", out var noteProp) && noteProp.ValueKind == JsonValueKind.String)
                                {
                                    note = noteProp.GetString() ?? "";
                                }
                                else if (itemElem.TryGetProperty("itemNote", out var inProp) && inProp.ValueKind == JsonValueKind.String)
                                {
                                    note = inProp.GetString() ?? "";
                                }

                                string sizeName = "";
                                if (itemElem.TryGetProperty("sizeName", out var snProp) && snProp.ValueKind == JsonValueKind.String)
                                {
                                    sizeName = snProp.GetString() ?? "";
                                }
                                else if (itemElem.TryGetProperty("selectedSize", out var ssProp) && ssProp.ValueKind == JsonValueKind.String)
                                {
                                    sizeName = ssProp.GetString() ?? "";
                                }

                                double price = 0;
                                if (itemElem.TryGetProperty("unitPrice", out var up) && up.ValueKind == JsonValueKind.Number)
                                    price = up.GetDouble();
                                else if (itemElem.TryGetProperty("price", out var p) && p.ValueKind == JsonValueKind.Number)
                                    price = p.GetDouble();

                                items.Add(new POSOrderItem
                                {
                                    ProductId = itemElem.TryGetProperty("productId", out var pid) && pid.ValueKind == JsonValueKind.Number ? pid.GetInt32() : 0,
                                    NameAr = itemElem.TryGetProperty("nameAr", out var na) ? (na.GetString() ?? "") : (itemElem.TryGetProperty("name", out var n) ? (n.GetString() ?? "") : "صنف"),
                                    Quantity = itemElem.TryGetProperty("quantity", out var q) && q.ValueKind == JsonValueKind.Number ? Math.Max(1, q.GetInt32()) : 1,
                                    BasePrice = price,
                                    Modifiers = mods,
                                    SelectedSize = sizeName,
                                    Note = note
                                });
                            }
                        }

                        if (items.Count == 0) return true;

                        List<string> targetPrinterNames = new();
                        string headerBadge = "";

                        if (targetPrinter.Equals("kitchen", StringComparison.OrdinalIgnoreCase))
                        {
                            string p = !string.IsNullOrWhiteSpace(SettingsHelper.Current.KitchenPrinterName) ? SettingsHelper.Current.KitchenPrinterName : SettingsHelper.Current.PrinterName;
                            if (!string.IsNullOrWhiteSpace(p)) targetPrinterNames.Add(p);
                            headerBadge = "🍳 طلب مطبخ / معسل";
                        }
                        else if (targetPrinter.Equals("bar", StringComparison.OrdinalIgnoreCase))
                        {
                            string p = !string.IsNullOrWhiteSpace(SettingsHelper.Current.BarPrinterName) ? SettingsHelper.Current.BarPrinterName : SettingsHelper.Current.PrinterName;
                            if (!string.IsNullOrWhiteSpace(p)) targetPrinterNames.Add(p);
                            headerBadge = "☕ طلب بار ومشروبات";
                        }
                        else if (targetPrinter.Equals("all", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!string.IsNullOrWhiteSpace(SettingsHelper.Current.PrinterName)) targetPrinterNames.Add(SettingsHelper.Current.PrinterName);
                            if (!string.IsNullOrWhiteSpace(SettingsHelper.Current.KitchenPrinterName)) targetPrinterNames.Add(SettingsHelper.Current.KitchenPrinterName);
                            if (!string.IsNullOrWhiteSpace(SettingsHelper.Current.BarPrinterName)) targetPrinterNames.Add(SettingsHelper.Current.BarPrinterName);
                            headerBadge = "⚡ طلب جارسون (كافة الطابعات)";
                        }
                        else
                        {
                            string p = !string.IsNullOrWhiteSpace(SettingsHelper.Current.PrinterName) ? SettingsHelper.Current.PrinterName : SettingsHelper.Current.KitchenPrinterName;
                            if (!string.IsNullOrWhiteSpace(p)) targetPrinterNames.Add(p);
                            headerBadge = "🏪 طلب كاشير";
                        }

                        if (targetPrinterNames.Count == 0 && !string.IsNullOrWhiteSpace(SettingsHelper.Current.PrinterName))
                        {
                            targetPrinterNames.Add(SettingsHelper.Current.PrinterName);
                        }

                        if (targetPrinterNames.Count == 0) return false;

                        double total = items.Sum(i => i.Price);
                        string combinedNotes = string.IsNullOrWhiteSpace(orderNotes)
                            ? $"المرسل: {waiterName}"
                            : $"{orderNotes} (المرسل: {waiterName})";

                        // Remote kitchen/bar/waiter slips NEVER pop the cash drawer; require all configured target printers to succeed
                        return PrinterHelper.PrintReceiptDirectWithOptions(
                            tableNumber,
                            0,
                            waiterName,
                            items,
                            total,
                            0,
                            combinedNotes,
                            headerBadge,
                            openCashDrawer: false,
                            requireAllPrinters: true,
                            targetPrinterNames.ToArray());
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Error printing remote job: {ex.Message}");
                        return false;
                    }
                }, System.Windows.Threading.DispatcherPriority.Normal, ct).Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }
    }
}
