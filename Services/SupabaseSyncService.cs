using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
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
    public class SupabaseSyncService
    {
        private static SupabaseSyncService? _instance;
        public static SupabaseSyncService Instance => _instance ??= new SupabaseSyncService();

        private readonly HttpClient _http;
        private CancellationTokenSource? _cts;
        private bool _isRunning = false;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<int, DateTime> _localCashierEditTimes = new();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<int, DateTime> _freedTableCooldowns = new();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<int, string> _syncedOrderFingerprints = new();

        public event Action<string, int, string>? OnWaiterOrderNotification;

        private SupabaseSyncService()
        {
            _http = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(5)
            };
        }

        public void Start()
        {
            if (_isRunning) return;
            _isRunning = true;
            _cts = new CancellationTokenSource();
            Task.Run(() => BackgroundSyncLoop(_cts.Token));
        }

        public void Stop()
        {
            _isRunning = false;
            _cts?.Cancel();
        }

        private async Task BackgroundSyncLoop(CancellationToken ct)
        {
            // Initial delay on startup
            await Task.Delay(2000, ct).ConfigureAwait(false);

            // Initial Menu Push
            await PushMenuToCloudAsync().ConfigureAwait(false);

            while (!ct.IsCancellationRequested && _isRunning)
            {
                try
                {
                    if (IsConfigured())
                    {
                        await PollNotificationsAsync().ConfigureAwait(false);
                        await PollActiveOrdersAsync().ConfigureAwait(false);
                        await PollPrintJobsAsync().ConfigureAwait(false);
                    }
                }
                catch
                {
                    // Network or timeout error: seamlessly ignore and continue local operations
                }

                // Poll interval: 3 seconds for near-instant responsiveness
                await Task.Delay(3000, ct).ConfigureAwait(false);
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

        private HttpRequestMessage CreateRequest(HttpMethod method, string endpoint, object? body = null)
        {
            var url = SettingsHelper.Current.SupabaseUrl.TrimEnd('/') + "/rest/v1/" + endpoint;
            var req = new HttpRequestMessage(method, url);
            req.Headers.Add("apikey", SettingsHelper.Current.SupabaseAnonKey);
            req.Headers.Add("Authorization", "Bearer " + SettingsHelper.Current.SupabaseAnonKey);
            req.Headers.Add("Prefer", "return=representation");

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
            try
            {
                var categories = DatabaseHelper.GetCategories();
                var products = DatabaseHelper.GetProducts(false); // only active products

                var categoryDtos = categories.Select(c => new
                {
                    id = c.Id,
                    nameAr = c.NameAr,
                    icon = c.Icon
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

                var users = DatabaseHelper.GetUsers();
                var waiterDtos = users
                    .Where(u => u.Role == "Waiter" || u.Role == "جارسون")
                    .Select(u => new
                    {
                        id = u.Id,
                        name = u.Username,
                        pin = u.Pin,
                        role = "Waiter"
                    }).ToList();

                var menuPayload = new
                {
                    categories_json = categoryDtos,
                    products_json = productDtos,
                    waiters_json = waiterDtos,
                    updated_at = DateTime.UtcNow
                };

                using var req = CreateRequest(new HttpMethod("PATCH"), "omerta_menu?id=eq.1", menuPayload);
                using var res = await _http.SendAsync(req).ConfigureAwait(false);
            }
            catch
            {
                // Ignore cloud sync error
            }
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

            // Local file on PC: convert to compact base64 if exists and <= 1.5MB
            try
            {
                string? fullPath = null;
                if (Path.IsPathRooted(imagePath) && File.Exists(imagePath))
                {
                    fullPath = imagePath;
                }
                else
                {
                    string p1 = Path.Combine(AppPaths.AppDataFolder, imagePath);
                    if (File.Exists(p1)) fullPath = p1;
                    else
                    {
                        string p2 = Path.Combine(AppPaths.ImagesPath, imagePath);
                        if (File.Exists(p2)) fullPath = p2;
                        else
                        {
                            string fn = Path.GetFileName(imagePath);
                            if (!string.IsNullOrEmpty(fn))
                            {
                                string p3 = Path.Combine(AppPaths.ImagesPath, fn);
                                if (File.Exists(p3)) fullPath = p3;
                            }
                        }
                    }
                }

                if (fullPath != null && File.Exists(fullPath))
                {
                    var fi = new FileInfo(fullPath);
                    if (fi.Length <= 1536 * 1024) // <= 1.5MB
                    {
                        byte[] bytes = File.ReadAllBytes(fullPath);
                        string ext = Path.GetExtension(fullPath).TrimStart('.').ToLowerInvariant();
                        string mime = ext == "png" ? "image/png" : (ext == "webp" ? "image/webp" : (ext == "gif" ? "image/gif" : "image/jpeg"));
                        return $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
                    }
                }
            }
            catch { }

            return null;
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
            if (!IsConfigured()) return;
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
                using var reqOrder = CreateRequest(new HttpMethod("PATCH"), $"omerta_orders?table_number=eq.{tableNumber}&status=eq.Active", orderUpdate);
                await _http.SendAsync(reqOrder).ConfigureAwait(false);

                // 2. Mark table as Available in Cloud
                var tableUpdate = new
                {
                    status = "Available",
                    current_order_id = (object?)null,
                    occupied_since = (object?)null,
                    updated_at = now
                };
                using var reqTable = CreateRequest(new HttpMethod("PATCH"), $"omerta_tables?number=eq.{tableNumber}", tableUpdate);
                await _http.SendAsync(reqTable).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error in FreeTableInCloudAsync: {ex.Message}");
            }
        }

        public async Task SyncOrderToCloudAsync(int tableId, int tableNumber, string cashierOrWaiterName, List<OrderItem> items, double total, double discount, string? notes)
        {
            if (!IsConfigured()) return;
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
                string jsonPayload = JsonSerializer.Serialize(itemsDto);
                string fingerprint = $"{tableNumber}_{total}_{jsonPayload}_{notes}";
                _syncedOrderFingerprints[tableNumber] = fingerprint;

                // 1. Check if active order exists for this table in Supabase
                using var checkReq = CreateRequest(HttpMethod.Get, $"omerta_orders?table_number=eq.{tableNumber}&status=eq.Active&select=id");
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

                if (existingCloudOrderId > 0)
                {
                    var updatePayload = new
                    {
                        items_json = itemsDto,
                        total_amount = total,
                        discount = discount,
                        notes = notes ?? "",
                        waiter_name = cashierOrWaiterName,
                        updated_at = DateTime.UtcNow
                    };
                    using var patchReq = CreateRequest(new HttpMethod("PATCH"), $"omerta_orders?id=eq.{existingCloudOrderId}", updatePayload);
                    await _http.SendAsync(patchReq).ConfigureAwait(false);
                }
                else
                {
                    var insertPayload = new
                    {
                        table_id = tableId,
                        table_number = tableNumber,
                        waiter_name = cashierOrWaiterName,
                        items_json = itemsDto,
                        total_amount = total,
                        discount = discount,
                        notes = notes ?? "",
                        status = "Active"
                    };
                    using var insertReq = CreateRequest(HttpMethod.Post, "omerta_orders", insertPayload);
                    await _http.SendAsync(insertReq).ConfigureAwait(false);
                }

                // 2. Mark table as Occupied in omerta_tables
                var tableUpdate = new
                {
                    status = "Occupied",
                    occupied_since = DateTime.UtcNow,
                    updated_at = DateTime.UtcNow
                };
                using var tableReq = CreateRequest(new HttpMethod("PATCH"), $"omerta_tables?number=eq.{tableNumber}", tableUpdate);
                await _http.SendAsync(tableReq).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error in SyncOrderToCloudAsync: {ex.Message}");
            }
        }

        public async Task OccupyTableInCloudAsync(int tableId, int tableNumber, int orderId, double total)
        {
            if (!IsConfigured()) return;
            try
            {
                var tableUpdate = new
                {
                    status = "Occupied",
                    current_order_id = orderId,
                    occupied_since = DateTime.UtcNow,
                    updated_at = DateTime.UtcNow
                };
                using var reqTable = CreateRequest(new HttpMethod("PATCH"), $"omerta_tables?number=eq.{tableNumber}", tableUpdate);
                await _http.SendAsync(reqTable).ConfigureAwait(false);
            }
            catch { }
        }

        private async Task PollNotificationsAsync()
        {
            try
            {
                using var req = CreateRequest(HttpMethod.Get, "omerta_notifications?is_read=eq.false&order=created_at.asc&limit=10");
                using var res = await _http.SendAsync(req).ConfigureAwait(false);
                if (!res.IsSuccessStatusCode) return;

                string json = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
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

                        // Mark as read in Supabase
                        using var markReq = CreateRequest(new HttpMethod("PATCH"), $"omerta_notifications?id=eq.{id}", new { is_read = true });
                        _ = _http.SendAsync(markReq);

                        // Trigger UI Notification & Sound on Main thread
                        Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            SoundHelper.PlayClick();
                            OnWaiterOrderNotification?.Invoke(waiterName, tableNumber, message);
                        }));
                    }
                }
            }
            catch
            {
                // Ignore
            }
        }


        private async Task PollActiveOrdersAsync()
        {
            try
            {
                // 1. Sync Active Orders
                using var req = CreateRequest(HttpMethod.Get, "omerta_orders?status=eq.Active&order=updated_at.desc&limit=20");
                using var res = await _http.SendAsync(req).ConfigureAwait(false);
                if (!res.IsSuccessStatusCode) return;

                string json = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                var tables = DatabaseHelper.GetTables();
                var activeTableNumbers = new HashSet<int>();

                if (root.ValueKind == JsonValueKind.Array)
                {
                    foreach (var elem in root.EnumerateArray())
                    {
                        int tableNumber = elem.GetProperty("table_number").GetInt32();
                        string waiterName = elem.TryGetProperty("waiter_name", out var wProp) ? (wProp.GetString() ?? "جارسون") : "جارسون";
                        string itemsJson = elem.GetProperty("items_json").GetRawText();
                        double total = elem.GetProperty("total_amount").GetDouble();
                        string orderNotes = elem.TryGetProperty("notes", out var nProp) ? (nProp.GetString() ?? "") : "";
                        string updatedAt = elem.TryGetProperty("updated_at", out var upProp) ? (upProp.GetString() ?? "") : "";

                        // 🛡️ 1. Check Freed Table Cooldown: NEVER re-open a table that was recently paid/freed!
                        if (_freedTableCooldowns.TryGetValue(tableNumber, out var freedTime))
                        {
                            bool isNewerOrder = false;
                            if (!string.IsNullOrEmpty(updatedAt) && DateTime.TryParse(updatedAt, null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var cloudTime))
                            {
                                if (cloudTime > freedTime.AddSeconds(2))
                                {
                                    isNewerOrder = true;
                                    _freedTableCooldowns.TryRemove(tableNumber, out _);
                                }
                            }

                            if (!isNewerOrder)
                            {
                                // Stale order echo from cloud: ignore and heal cloud state
                                using var fixReq = CreateRequest(new HttpMethod("PATCH"), $"omerta_orders?table_number=eq.{tableNumber}&status=eq.Active", new { status = "Paid", updated_at = DateTime.UtcNow });
                                _ = _http.SendAsync(fixReq);
                                continue;
                            }
                        }

                        // 🛡️ 2. If this table was modified locally by the Cashier within the last 15 seconds, skip cloud echo!
                        if (_localCashierEditTimes.TryGetValue(tableNumber, out var lastLocalEdit) && (DateTime.UtcNow - lastLocalEdit).TotalSeconds < 15)
                        {
                            continue;
                        }

                        activeTableNumbers.Add(tableNumber);

                        string currentFingerprint = $"{updatedAt}_{total}_{itemsJson}_{orderNotes}";
                        if (_syncedOrderFingerprints.TryGetValue(tableNumber, out var prevFingerprint) && prevFingerprint == currentFingerprint)
                        {
                            // Order is identical to last sync, skip to avoid repeating notifications and SQLite writes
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

                            var itemsList = new List<OrderItem>();
                            try
                            {
                                using var itemsDoc = JsonDocument.Parse(itemsJson);
                                if (itemsDoc.RootElement.ValueKind == JsonValueKind.Array)
                                {
                                    foreach (var itemElem in itemsDoc.RootElement.EnumerateArray())
                                    {
                                        itemsList.Add(new OrderItem
                                        {
                                            ProductId = itemElem.TryGetProperty("productId", out var pid) ? pid.GetInt32() : 0,
                                            NameAr = itemElem.TryGetProperty("nameAr", out var na) ? (na.GetString() ?? "") : "",
                                            Quantity = itemElem.TryGetProperty("quantity", out var q) ? q.GetInt32() : 1,
                                            Price = itemElem.TryGetProperty("unitPrice", out var up) ? up.GetDouble() : (itemElem.TryGetProperty("price", out var p) ? p.GetDouble() : 0),
                                            Modifiers = itemElem.TryGetProperty("modifiers", out var mods) && mods.ValueKind == JsonValueKind.Array ? string.Join(", ", mods.EnumerateArray().Select(m => m.GetString())) : "",
                                            SelectedSize = itemElem.TryGetProperty("sizeName", out var sn) ? (sn.GetString() ?? "") : "",
                                            Note = itemElem.TryGetProperty("note", out var nt) ? (nt.GetString() ?? "") : ""
                                        });
                                    }
                                }
                            }
                            catch { }

                            if (orderId > 0)
                            {
                                DatabaseHelper.UpdateActiveOrderItems(orderId, itemsList, total, 0, orderNotes);
                                DatabaseHelper.LogAction(1, waiterName, "طلب طاولة عن بُعد", $"تم استلام طلب طاولة {tableNumber} بمبلغ {total:F2} ₪ من تطبيق الجارسون ({waiterName})" + (!string.IsNullOrEmpty(orderNotes) ? $" (ملاحظة: {orderNotes})" : ""));

                                // Notify POS UI Dispatcher live!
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

                // 2. Sync Freed/Cancelled Tables from Cloud
                using var reqTables = CreateRequest(HttpMethod.Get, "omerta_tables?status=eq.Available&select=id,number");
                using var resTables = await _http.SendAsync(reqTables).ConfigureAwait(false);
                if (resTables.IsSuccessStatusCode)
                {
                    string jsonTables = await resTables.Content.ReadAsStringAsync().ConfigureAwait(false);
                    using var docTables = JsonDocument.Parse(jsonTables);
                    if (docTables.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        bool freedAny = false;
                        foreach (var tElem in docTables.RootElement.EnumerateArray())
                        {
                            int tNum = tElem.GetProperty("number").GetInt32();
                            _syncedOrderFingerprints.TryRemove(tNum, out _);
                            var localTable = tables.FirstOrDefault(t => t.Number == tNum);
                            // If table is occupied locally but available in cloud and not in active orders
                            if (localTable != null && localTable.Status == "Occupied" && !activeTableNumbers.Contains(tNum))
                            {
                                // Skip if the Cashier modified or opened this table locally in the last 10 seconds
                                if (_localCashierEditTimes.TryGetValue(tNum, out var lastEdit) && (DateTime.UtcNow - lastEdit).TotalSeconds < 10)
                                {
                                    continue;
                                }
                                DatabaseHelper.CancelActiveOrderAndFreeTable(localTable.Id, localTable.CurrentOrderId);
                                freedAny = true;
                            }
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
            }
            catch
            {
                // Ignore
            }
        }

        private async Task PollPrintJobsAsync()
        {
            try
            {
                using var req = CreateRequest(HttpMethod.Get, "omerta_print_jobs?status=eq.Pending&order=created_at.asc&limit=5");
                using var res = await _http.SendAsync(req).ConfigureAwait(false);
                if (!res.IsSuccessStatusCode) return;

                string json = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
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

                        // Dispatch to physical printer
                        DispatchPrintJobToPhysicalPrinter(targetPrinter, tableNumber, waiterName, itemsJson, orderNotes);

                        // Mark as printed
                        using var markReq = CreateRequest(new HttpMethod("PATCH"), $"omerta_print_jobs?id=eq.{jobId}", new { status = "Printed" });
                        _ = _http.SendAsync(markReq);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error polling print jobs: {ex.Message}");
            }
        }

        private void DispatchPrintJobToPhysicalPrinter(string targetPrinter, int tableNumber, string waiterName, string itemsJson, string orderNotes = "")
        {
            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    SettingsHelper.Load();

                    // Parse items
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
                            if (itemElem.TryGetProperty("note", out var noteProp))
                            {
                                note = noteProp.GetString() ?? "";
                            }
                            else if (itemElem.TryGetProperty("itemNote", out var inProp))
                            {
                                note = inProp.GetString() ?? "";
                            }

                            string sizeName = "";
                            if (itemElem.TryGetProperty("sizeName", out var snProp))
                            {
                                sizeName = snProp.GetString() ?? "";
                            }
                            else if (itemElem.TryGetProperty("selectedSize", out var ssProp))
                            {
                                sizeName = ssProp.GetString() ?? "";
                            }

                            items.Add(new POSOrderItem
                            {
                                ProductId = itemElem.TryGetProperty("productId", out var pid) ? pid.GetInt32() : 0,
                                NameAr = itemElem.TryGetProperty("nameAr", out var na) ? (na.GetString() ?? "") : (itemElem.TryGetProperty("name", out var n) ? (n.GetString() ?? "") : "صنف"),
                                Quantity = itemElem.TryGetProperty("quantity", out var q) ? q.GetInt32() : 1,
                                BasePrice = itemElem.TryGetProperty("unitPrice", out var up) ? up.GetDouble() : (itemElem.TryGetProperty("price", out var p) ? p.GetDouble() : 0),
                                Modifiers = mods,
                                SelectedSize = sizeName,
                                Note = note
                            });
                        }
                    }

                    if (items.Count == 0) return;

                    // Determine target printer(s) and badge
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
                    else // cashier or specific
                    {
                        string p = !string.IsNullOrWhiteSpace(SettingsHelper.Current.PrinterName) ? SettingsHelper.Current.PrinterName : SettingsHelper.Current.KitchenPrinterName;
                        if (!string.IsNullOrWhiteSpace(p)) targetPrinterNames.Add(p);
                        headerBadge = "🏪 طلب كاشير";
                    }

                    if (targetPrinterNames.Count == 0 && !string.IsNullOrWhiteSpace(SettingsHelper.Current.PrinterName))
                    {
                        targetPrinterNames.Add(SettingsHelper.Current.PrinterName);
                    }

                    if (targetPrinterNames.Count == 0) return;

                    double total = items.Sum(i => i.Price);
                    string combinedNotes = string.IsNullOrWhiteSpace(orderNotes) 
                        ? $"المرسل: {waiterName}" 
                        : $"{orderNotes} (المرسل: {waiterName})";

                    PrinterHelper.PrintReceiptDirect(
                        tableNumber,
                        0,
                        waiterName,
                        items,
                        total,
                        0,
                        combinedNotes,
                        headerBadge,
                        targetPrinterNames.ToArray());
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error printing remote job: {ex.Message}");
                }
            }));
        }
    }
}
