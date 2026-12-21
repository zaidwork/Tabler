using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using DoubleShoter.Helpers;
using DoubleShoter.Models;

namespace DoubleShoter.Services
{
    /// <summary>
    /// Full ROMA Club Loyalty & Customer Card Service backed by Supabase (roma-ops) + real Web Push Edge Function.
    /// </summary>
    public sealed class LoyaltyService
    {
        public static LoyaltyService Instance { get; } = new LoyaltyService();

        private readonly HttpClient _http;
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private static readonly Regex DigitsOnlyRegex = new(@"[^0-9]", RegexOptions.Compiled);
        private static readonly Regex ExplicitCardCodeRegex = new(
            @"(?:RM|قة|قـة|قل|ٌ’|ٌ'|ٌ‘|ٌ/|ٌة|ق’|ق'|ق/|R’|R'|Rة|قM|ٌM|لإ’|لإ'|لإ/|لإة)[-_\s]?(\d{6,10})(?!\d)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private LoyaltyService()
        {
            _http = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(12)
            };
        }

        public bool IsConfigured()
        {
            var url = SettingsHelper.Current.SupabaseUrl;
            var key = SettingsHelper.Current.SupabaseAnonKey;
            return !string.IsNullOrWhiteSpace(url) &&
                   !string.IsNullOrWhiteSpace(key) &&
                   !url.Contains("YOUR-PROJECT", StringComparison.OrdinalIgnoreCase);
        }

        // =========================================================================
        // PURE BUSINESS & NORMALIZATION HELPERS (100% Unit-Testable)
        // =========================================================================

        public static string NormalizePhone(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string digits = DigitsOnlyRegex.Replace(NumberParser.NormalizeDigits(raw.Trim()), string.Empty);

            if (digits.StartsWith("00970", StringComparison.Ordinal) || digits.StartsWith("00972", StringComparison.Ordinal))
            {
                digits = "0" + digits[5..];
            }
            else if (digits.StartsWith("970", StringComparison.Ordinal) || digits.StartsWith("972", StringComparison.Ordinal))
            {
                digits = "0" + digits[3..];
            }

            return digits;
        }

        /// <summary>
        /// Extracts an explicit ROMA Club card code (RM-XXXXXX) from raw scanner or text input,
        /// supporting English, Arabic 101/102 lowercase &amp; Shift-modified layouts (قة-, ٌ’-, ٌ/-, etc.),
        /// Arabic/Persian numerals, underscore/space separators, and Code 128 AIM ID prefixes (]C0, ]C1).
        /// Never matches bare digits or phone numbers (safe for automatic no-Enter scanner flush).
        /// </summary>
        public static string ExtractExplicitCardCode(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

            var sb = new StringBuilder(raw.Length);
            foreach (char ch in NumberParser.NormalizeDigits(raw))
            {
                if (char.IsControl(ch) || ch == '\u200E' || ch == '\u200F' || (ch >= '\u202A' && ch <= '\u202E'))
                    continue;
                sb.Append(ch);
            }

            string cleaned = sb.ToString().Trim();
            if (string.IsNullOrEmpty(cleaned)) return string.Empty;

            var match = ExplicitCardCodeRegex.Match(cleaned);
            if (match.Success)
            {
                return $"RM-{match.Groups[1].Value}";
            }

            return string.Empty;
        }

        /// <summary>
        /// Normalizes scanned/typed customer card codes (RM-482910, rm482910, Arabic layouts قة-/ٌ’-, AIM prefixes,
        /// or manually typed 6-8 digit short card numbers) into canonical uppercase RM-XXXXXX format.
        /// </summary>
        public static string NormalizeCardCode(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

            string explicitCode = ExtractExplicitCardCode(raw);
            if (!string.IsNullOrEmpty(explicitCode))
            {
                return explicitCode;
            }

            string cleaned = NumberParser.NormalizeDigits(raw.Trim())
                .Replace(" ", string.Empty, StringComparison.Ordinal);

            // Pure 6-8 digit short card number typed manually by cashier (exclude 05x mobile prefixes)
            if (cleaned.Length >= 6 && cleaned.Length <= 8 && cleaned.All(char.IsDigit) && !cleaned.StartsWith("05", StringComparison.Ordinal))
            {
                return $"RM-{cleaned}";
            }

            return string.Empty;
        }

        public static LoyaltyEarnCalculation CalculateEarnedLoyalty(LoyaltySettings settings, double orderTotal)
        {
            if (settings == null || !double.IsFinite(orderTotal) || orderTotal <= 0)
            {
                return new LoyaltyEarnCalculation(0, 0);
            }

            string mode = (settings.Mode ?? "Points").Trim();
            int points = 0;
            int stamps = 0;

            if ((mode.Equals("Points", StringComparison.OrdinalIgnoreCase) || mode.Equals("Both", StringComparison.OrdinalIgnoreCase))
                && settings.CurrencyUnit > 0 && settings.PointsPerCurrency > 0)
            {
                points = Math.Max(0, (int)Math.Floor((orderTotal / settings.CurrencyUnit) * settings.PointsPerCurrency));
            }

            if ((mode.Equals("Stamps", StringComparison.OrdinalIgnoreCase) || mode.Equals("Both", StringComparison.OrdinalIgnoreCase))
                && orderTotal >= Math.Max(0, settings.StampMinOrder))
            {
                stamps = 1;
            }

            return new LoyaltyEarnCalculation(points, stamps);
        }

        public static double CalculateRewardDiscount(CustomerReward? reward, double orderSubtotal)
        {
            if (reward == null || !double.IsFinite(orderSubtotal) || orderSubtotal <= 0) return 0;
            double val = Math.Max(0, reward.RewardValue);

            return (reward.RewardType ?? string.Empty).Trim() switch
            {
                "PercentDiscount" => Math.Round(Math.Min(orderSubtotal, orderSubtotal * Math.Min(100.0, val) / 100.0), 2),
                "FixedDiscount" => Math.Round(Math.Min(orderSubtotal, val), 2),
                "FreeDrink" => Math.Round(Math.Min(orderSubtotal, val > 0 ? val : orderSubtotal), 2),
                "CustomGift" => Math.Round(Math.Min(orderSubtotal, val), 2),
                _ => 0
            };
        }

        /// <summary>
        /// Computes a customer's permanent VIP automatic discount (Percent or Fixed) safely capped at subtotal.
        /// </summary>
        public static double CalculateCustomerAutoDiscount(LoyaltyCustomer? customer, double orderSubtotal)
        {
            if (customer == null || !double.IsFinite(orderSubtotal) || orderSubtotal <= 0) return 0;
            double val = customer.AutoDiscountValue;
            if (!double.IsFinite(val) || val <= 0) return 0;

            return (customer.AutoDiscountType ?? "None").Trim() switch
            {
                "Percent" => Math.Round(Math.Min(orderSubtotal, orderSubtotal * Math.Min(100.0, val) / 100.0), 2),
                "Fixed" => Math.Round(Math.Min(orderSubtotal, val), 2),
                _ => 0
            };
        }

        /// <summary>
        /// Pure, deterministic order discount calculator:
        /// 1) Applies the single highest permanent VIP auto-discount among attached cards (never stacks two VIP auto-discounts on one bill!).
        /// 2) Applies each explicitly chosen one-time reward/gift sequentially against the remaining subtotal.
        /// 3) Preserves any cashier manual discount capped cleanly at what remains.
        /// Guarantees 0 &lt;= TotalDiscount &lt;= subtotal and NetTotal == subtotal - TotalDiscount.
        /// </summary>
        public static OrderDiscountBreakdown ComputeCombinedOrderDiscounts(
            double subtotal,
            double manualDiscount,
            IReadOnlyList<OrderLoyaltyAttachment>? attachments)
        {
            if (!double.IsFinite(subtotal) || subtotal <= 0)
            {
                return new OrderDiscountBreakdown(0, 0, 0, 0, 0, string.Empty);
            }

            double cleanSubtotal = Math.Round(subtotal, 2);
            double autoDiscount = 0;
            string autoCustomerName = string.Empty;

            if (attachments != null && attachments.Count > 0)
            {
                foreach (var att in attachments)
                {
                    double candidate = CalculateCustomerAutoDiscount(att.Customer, cleanSubtotal);
                    if (candidate > autoDiscount)
                    {
                        autoDiscount = candidate;
                        autoCustomerName = att.Customer.FullName;
                    }
                }
            }

            double remaining = Math.Max(0, Math.Round(cleanSubtotal - autoDiscount, 2));
            double rewardDiscount = 0;

            if (attachments != null && attachments.Count > 0 && remaining > 0)
            {
                foreach (var att in attachments)
                {
                    if (att.SelectedReward == null || remaining <= 0) continue;
                    double rDisc = CalculateRewardDiscount(att.SelectedReward, remaining);
                    if (rDisc > 0)
                    {
                        att.RewardDiscountAmount = rDisc;
                        rewardDiscount = Math.Round(rewardDiscount + rDisc, 2);
                        remaining = Math.Max(0, Math.Round(remaining - rDisc, 2));
                    }
                }
            }

            double cleanManual = double.IsFinite(manualDiscount) && manualDiscount > 0
                ? Math.Round(Math.Min(remaining, manualDiscount), 2)
                : 0;

            double totalDiscount = Math.Round(Math.Min(cleanSubtotal, autoDiscount + rewardDiscount + cleanManual), 2);
            double netTotal = Math.Round(Math.Max(0, cleanSubtotal - totalDiscount), 2);

            return new OrderDiscountBreakdown(cleanManual, autoDiscount, rewardDiscount, totalDiscount, netTotal, autoCustomerName);
        }

        /// <summary>
        /// Builds a clean serialized snapshot + concise Arabic summary of purchased drinks/items for customer visit history.
        /// Excludes virtual partial-payment credit rows (ProductId &lt;= 0).
        /// </summary>
        public static (List<LoyaltyPurchasedItem> Items, string Summary) BuildOrderItemsSnapshot(IEnumerable<OrderItem>? items)
        {
            var result = new List<LoyaltyPurchasedItem>();
            if (items == null) return (result, string.Empty);

            foreach (var item in items)
            {
                if (item == null || item.ProductId <= 0 || item.Quantity <= 0 || string.IsNullOrWhiteSpace(item.NameAr))
                    continue;

                result.Add(new LoyaltyPurchasedItem
                {
                    Name = item.NameAr.Trim(),
                    Size = (item.SelectedSize ?? string.Empty).Trim(),
                    Quantity = item.Quantity,
                    UnitPrice = Math.Round(Math.Max(0, item.Price), 2)
                });
            }

            string summary = string.Join("، ", result.Select(i =>
                string.IsNullOrWhiteSpace(i.Size)
                    ? $"{i.Quantity}× {i.Name}"
                    : $"{i.Quantity}× {i.Name} ({i.Size})"));

            if (summary.Length > 480) summary = summary[..477] + "...";
            return (result, summary);
        }

        /// <summary>
        /// Computes favorite drinks/food items, peak attendance time-of-day, most frequent weekday,
        /// and average spend per visit from a customer's transaction ledger.
        /// </summary>
        public static CustomerConsumptionAnalytics AnalyzeCustomerProfile(IReadOnlyList<LoyaltyTransaction>? transactions)
        {
            if (transactions == null || transactions.Count == 0)
            {
                return new CustomerConsumptionAnalytics(
                    new List<CustomerFavoriteItem>(),
                    "غير محدد بعد",
                    "غير محدد بعد",
                    0,
                    "لا توجد زيارات بعد",
                    "لا توجد عمليات مسح بعد");
            }

            var visits = transactions.Where(t => string.Equals(t.TxType, "OrderEarn", StringComparison.OrdinalIgnoreCase)).ToList();
            var itemStats = new Dictionary<string, (int Qty, int Orders, double Spent)>(StringComparer.OrdinalIgnoreCase);
            var periodCounts = new Dictionary<string, int>();
            var dayCounts = new Dictionary<DayOfWeek, int>();
            double totalOrderSpend = 0;
            int spendVisitCount = 0;

            foreach (var tx in visits)
            {
                if (tx.OrderTotal > 0)
                {
                    totalOrderSpend += tx.OrderTotal;
                    spendVisitCount++;
                }

                var dt = tx.EffectiveAttendanceTime?.ToLocalTime();
                if (dt.HasValue)
                {
                    string period = dt.Value.Hour switch
                    {
                        >= 6 and < 12 => "صباحاً (6 ص - 12 ظ)",
                        >= 12 and < 17 => "بعد الظهر (12 ظ - 5 م)",
                        >= 17 and < 22 => "مساءً (5 م - 10 م)",
                        _ => "سهرة ليلية (10 م - 6 ص)"
                    };
                    periodCounts[period] = periodCounts.TryGetValue(period, out int pc) ? pc + 1 : 1;
                    dayCounts[dt.Value.DayOfWeek] = dayCounts.TryGetValue(dt.Value.DayOfWeek, out int dc) ? dc + 1 : 1;
                }

                try
                {
                    string rawJson = tx.ItemsJsonRaw;
                    if (!string.IsNullOrWhiteSpace(rawJson) && rawJson != "[]")
                    {
                        var purchased = JsonSerializer.Deserialize<List<LoyaltyPurchasedItem>>(rawJson, JsonOptions);
                        if (purchased != null)
                        {
                            var seenInThisVisit = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            foreach (var p in purchased)
                            {
                                if (string.IsNullOrWhiteSpace(p.Name)) continue;
                                string key = p.Name.Trim();
                                itemStats.TryGetValue(key, out var cur);
                                int nextOrders = cur.Orders + (seenInThisVisit.Add(key) ? 1 : 0);
                                itemStats[key] = (cur.Qty + Math.Max(1, p.Quantity), nextOrders, Math.Round(cur.Spent + p.LineTotal, 2));
                            }
                        }
                    }
                }
                catch { }
            }

            var topItems = itemStats
                .OrderByDescending(kv => kv.Value.Qty)
                .ThenByDescending(kv => kv.Value.Spent)
                .Take(6)
                .Select(kv => new CustomerFavoriteItem(kv.Key, kv.Value.Qty, kv.Value.Orders, kv.Value.Spent))
                .ToList();

            string peakPeriod = periodCounts.Count > 0
                ? periodCounts.OrderByDescending(kv => kv.Value).First().Key
                : "غير محدد بعد";

            string topDay = dayCounts.Count > 0
                ? FormatArabicDay(dayCounts.OrderByDescending(kv => kv.Value).First().Key)
                : "غير محدد بعد";

            double avgSpend = spendVisitCount > 0 ? Math.Round(totalOrderSpend / spendVisitCount, 2) : 0;

            var orderedDates = visits
                .Select(v => v.EffectiveAttendanceTime)
                .Where(d => d.HasValue)
                .Select(d => d!.Value.ToLocalTime())
                .OrderBy(d => d)
                .ToList();

            string firstVisit = orderedDates.Count > 0 ? orderedDates.First().ToString("yyyy-MM-dd HH:mm") : "لا توجد زيارات بعد";
            string lastScan = orderedDates.Count > 0 ? orderedDates.Last().ToString("yyyy-MM-dd HH:mm") : "لا توجد عمليات مسح بعد";

            return new CustomerConsumptionAnalytics(topItems, peakPeriod, topDay, avgSpend, firstVisit, lastScan);
        }

        private static string FormatArabicDay(DayOfWeek day) => day switch
        {
            DayOfWeek.Saturday => "السبت",
            DayOfWeek.Sunday => "الأحد",
            DayOfWeek.Monday => "الإثنين",
            DayOfWeek.Tuesday => "الثلاثاء",
            DayOfWeek.Wednesday => "الأربعاء",
            DayOfWeek.Thursday => "الخميس",
            DayOfWeek.Friday => "الجمعة",
            _ => "غير محدد"
        };

        public static string CalculateTier(int totalVisits, double totalSpent)
        {
            if (totalSpent >= 1500 || totalVisits >= 40) return "VIP";
            if (totalSpent >= 600 || totalVisits >= 20) return "Gold";
            if (totalSpent >= 200 || totalVisits >= 8) return "Silver";
            return "Bronze";
        }

        // =========================================================================
        // HTTP HELPERS
        // =========================================================================

        private HttpRequestMessage CreateRestRequest(HttpMethod method, string endpoint, object? body = null, bool preferMinimal = false)
        {
            string url = SettingsHelper.Current.SupabaseUrl.TrimEnd('/') + "/rest/v1/" + endpoint;
            var req = new HttpRequestMessage(method, url);
            req.Headers.Add("apikey", SettingsHelper.Current.SupabaseAnonKey);
            req.Headers.Add("Authorization", "Bearer " + SettingsHelper.Current.SupabaseAnonKey);
            req.Headers.Add("Prefer", preferMinimal ? "return=minimal" : "return=representation");

            if (body != null)
            {
                string json = JsonSerializer.Serialize(body, JsonOptions);
                req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }
            return req;
        }

        private HttpRequestMessage CreateFunctionRequest(string functionSlug, object body)
        {
            string url = SettingsHelper.Current.SupabaseUrl.TrimEnd('/') + "/functions/v1/" + functionSlug;
            var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.Add("apikey", SettingsHelper.Current.SupabaseAnonKey);
            req.Headers.Add("Authorization", "Bearer " + SettingsHelper.Current.SupabaseAnonKey);
            req.Content = new StringContent(JsonSerializer.Serialize(body, JsonOptions), Encoding.UTF8, "application/json");
            return req;
        }

        // =========================================================================
        // ADMIN LOYALTY RULES SETTINGS
        // =========================================================================

        public async Task<LoyaltySettings> GetSettingsAsync(CancellationToken ct = default)
        {
            if (!IsConfigured()) return new LoyaltySettings();

            using var req = CreateRestRequest(HttpMethod.Get, "roma_loyalty_settings?id=eq.1");
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return new LoyaltySettings();

            string json = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var list = JsonSerializer.Deserialize<List<LoyaltySettings>>(json, JsonOptions);
            return list?.FirstOrDefault() ?? new LoyaltySettings();
        }

        public async Task<bool> SaveSettingsAsync(LoyaltySettings settings, CancellationToken ct = default)
        {
            if (!IsConfigured() || settings == null) return false;

            var payload = new
            {
                mode = settings.Mode,
                currency_unit = Math.Max(0.1, Math.Round(settings.CurrencyUnit, 2)),
                points_per_currency = Math.Max(0, Math.Round(settings.PointsPerCurrency, 4)),
                points_target = Math.Max(1, settings.PointsTarget),
                stamp_min_order = Math.Max(0, Math.Round(settings.StampMinOrder, 2)),
                stamps_target = Math.Max(1, settings.StampsTarget),
                auto_reward_type = settings.AutoRewardType,
                auto_reward_value = Math.Max(0, Math.Round(settings.AutoRewardValue, 2)),
                auto_reward_title = (settings.AutoRewardTitle ?? string.Empty).Trim(),
                birthday_reward_enabled = settings.BirthdayRewardEnabled,
                birthday_reward_type = settings.BirthdayRewardType,
                birthday_reward_value = Math.Max(0, Math.Round(settings.BirthdayRewardValue, 2)),
                birthday_reward_title = (settings.BirthdayRewardTitle ?? string.Empty).Trim(),
                inactivity_reminder_days = Math.Max(1, settings.InactivityReminderDays),
                inactivity_reminder_message = (settings.InactivityReminderMessage ?? string.Empty).Trim()
            };

            using var req = CreateRestRequest(HttpMethod.Patch, "roma_loyalty_settings?id=eq.1", payload, preferMinimal: true);
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            return res.IsSuccessStatusCode;
        }

        // =========================================================================
        // CUSTOMER LOOKUP, SCAN & CRM MANAGEMENT
        // =========================================================================

        public async Task<List<LoyaltyCustomer>> GetAllCustomersAsync(string? search = null, CancellationToken ct = default)
        {
            if (!IsConfigured()) return new List<LoyaltyCustomer>();

            using var req = CreateRestRequest(HttpMethod.Get, "roma_customers?select=*&order=last_visit_at.desc.nullslast,created_at.desc&limit=500");
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return new List<LoyaltyCustomer>();

            string json = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var list = JsonSerializer.Deserialize<List<LoyaltyCustomer>>(json, JsonOptions) ?? new List<LoyaltyCustomer>();

            if (!string.IsNullOrWhiteSpace(search))
            {
                string q = search.Trim();
                string normPhone = NormalizePhone(q);
                string normCard = NormalizeCardCode(q);

                list = list.Where(c =>
                    (!string.IsNullOrEmpty(normCard) && c.CardCode.Equals(normCard, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(normPhone) && c.Phone.Contains(normPhone, StringComparison.OrdinalIgnoreCase)) ||
                    c.CardCode.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    c.Phone.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    c.FullName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    ArabicSearchHelper.IsMatch(c.FullName, q)).ToList();
            }

            return list;
        }

        public async Task<LoyaltyCustomerDetail?> LookupCustomerByScanOrQueryAsync(string rawQuery, CancellationToken ct = default)
        {
            if (!IsConfigured() || string.IsNullOrWhiteSpace(rawQuery)) return null;

            string cardCode = NormalizeCardCode(rawQuery);
            LoyaltyCustomer? customer = null;

            if (!string.IsNullOrEmpty(cardCode))
            {
                using var req = CreateRestRequest(HttpMethod.Get, $"roma_customers?card_code=eq.{Uri.EscapeDataString(cardCode)}&limit=1");
                using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (res.IsSuccessStatusCode)
                {
                    var rows = JsonSerializer.Deserialize<List<LoyaltyCustomer>>(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false), JsonOptions);
                    customer = rows?.FirstOrDefault();
                }
            }

            if (customer == null)
            {
                string phone = NormalizePhone(rawQuery);
                if (phone.Length >= 8)
                {
                    using var req = CreateRestRequest(HttpMethod.Get, $"roma_customers?phone=eq.{Uri.EscapeDataString(phone)}&limit=1");
                    using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
                    if (res.IsSuccessStatusCode)
                    {
                        var rows = JsonSerializer.Deserialize<List<LoyaltyCustomer>>(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false), JsonOptions);
                        customer = rows?.FirstOrDefault();
                    }
                }
            }

            if (customer == null)
            {
                var matches = await GetAllCustomersAsync(rawQuery, ct).ConfigureAwait(false);
                customer = matches.FirstOrDefault();
            }

            if (customer == null) return null;
            return await GetCustomerDetailAsync(customer.Id, ct).ConfigureAwait(false);
        }

        public async Task<LoyaltyCustomerDetail?> GetCustomerDetailAsync(long customerId, CancellationToken ct = default)
        {
            if (!IsConfigured() || customerId <= 0) return null;

            var custTask = FetchSingleCustomerAsync(customerId, ct);
            var settingsTask = GetSettingsAsync(ct);
            var rewardsTask = GetRewardsForCustomerAsync(customerId, ct);
            var txTask = GetTransactionsForCustomerAsync(customerId, ct);

            await Task.WhenAll(custTask, settingsTask, rewardsTask, txTask).ConfigureAwait(false);
            var customer = await custTask.ConfigureAwait(false);
            if (customer == null) return null;

            return new LoyaltyCustomerDetail(
                customer,
                await settingsTask.ConfigureAwait(false),
                await rewardsTask.ConfigureAwait(false),
                await txTask.ConfigureAwait(false));
        }

        private async Task<LoyaltyCustomer?> FetchSingleCustomerAsync(long customerId, CancellationToken ct)
        {
            using var req = CreateRestRequest(HttpMethod.Get, $"roma_customers?id=eq.{customerId}&limit=1");
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return null;
            var rows = JsonSerializer.Deserialize<List<LoyaltyCustomer>>(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false), JsonOptions);
            return rows?.FirstOrDefault();
        }

        public async Task<List<CustomerReward>> GetRewardsForCustomerAsync(long customerId, CancellationToken ct = default)
        {
            using var req = CreateRestRequest(HttpMethod.Get, $"roma_customer_rewards?customer_id=eq.{customerId}&order=created_at.desc&limit=50");
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return new List<CustomerReward>();
            return JsonSerializer.Deserialize<List<CustomerReward>>(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false), JsonOptions) ?? new List<CustomerReward>();
        }

        public async Task<List<LoyaltyTransaction>> GetTransactionsForCustomerAsync(long customerId, CancellationToken ct = default)
        {
            using var req = CreateRestRequest(HttpMethod.Get, $"roma_loyalty_transactions?customer_id=eq.{customerId}&order=created_at.desc&limit=50");
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return new List<LoyaltyTransaction>();
            return JsonSerializer.Deserialize<List<LoyaltyTransaction>>(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false), JsonOptions) ?? new List<LoyaltyTransaction>();
        }

        public async Task<List<LoyaltyNotification>> GetRecentNotificationsAsync(int limit = 40, CancellationToken ct = default)
        {
            if (!IsConfigured()) return new List<LoyaltyNotification>();
            using var req = CreateRestRequest(HttpMethod.Get, $"roma_loyalty_notifications?order=created_at.desc&limit={limit}");
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return new List<LoyaltyNotification>();
            return JsonSerializer.Deserialize<List<LoyaltyNotification>>(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false), JsonOptions) ?? new List<LoyaltyNotification>();
        }

        public async Task<bool> UpdateCustomerProfileAsync(
            long customerId,
            string fullName,
            string phone,
            string? birthDate,
            string? autoDiscountType = null,
            double? autoDiscountValue = null,
            CancellationToken ct = default)
        {
            if (!IsConfigured() || customerId <= 0) return false;
            string cleanType = string.IsNullOrWhiteSpace(autoDiscountType) ? "None" : autoDiscountType.Trim();
            if (cleanType != "None" && cleanType != "Percent" && cleanType != "Fixed") cleanType = "None";
            double cleanVal = cleanType == "None" ? 0 : Math.Max(0, Math.Round(autoDiscountValue ?? 0, 2));
            if (cleanType == "Percent" && cleanVal > 100) cleanVal = 100;

            object payload = autoDiscountType == null
                ? new
                {
                    full_name = fullName.Trim(),
                    phone = NormalizePhone(phone),
                    birth_date = string.IsNullOrWhiteSpace(birthDate) ? (object?)null : birthDate.Trim()
                }
                : new
                {
                    full_name = fullName.Trim(),
                    phone = NormalizePhone(phone),
                    birth_date = string.IsNullOrWhiteSpace(birthDate) ? (object?)null : birthDate.Trim(),
                    auto_discount_type = cleanType,
                    auto_discount_value = cleanVal
                };

            using var req = CreateRestRequest(HttpMethod.Patch, $"roma_customers?id=eq.{customerId}", payload, preferMinimal: true);
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            return res.IsSuccessStatusCode;
        }

        public async Task<bool> UpdateCustomerAutoDiscountAsync(long customerId, string discountType, double discountValue, CancellationToken ct = default)
        {
            if (!IsConfigured() || customerId <= 0) return false;
            string cleanType = (discountType ?? "None").Trim();
            if (cleanType != "None" && cleanType != "Percent" && cleanType != "Fixed") cleanType = "None";
            double cleanVal = cleanType == "None" ? 0 : Math.Max(0, Math.Round(discountValue, 2));
            if (cleanType == "Percent" && cleanVal > 100) cleanVal = 100;

            var payload = new
            {
                auto_discount_type = cleanType,
                auto_discount_value = cleanVal
            };

            using var req = CreateRestRequest(HttpMethod.Patch, $"roma_customers?id=eq.{customerId}", payload, preferMinimal: true);
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            return res.IsSuccessStatusCode;
        }

        public async Task<(bool Ok, string Message)> ResetCustomerPasswordAsync(long customerId, string newPassword, CancellationToken ct = default)
        {
            if (!IsConfigured()) return (false, "الربط السحابي غير مفعّل.");
            var body = new { p_customer_id = customerId, p_new_password = newPassword };
            using var req = CreateRestRequest(HttpMethod.Post, "rpc/reset_roma_customer_password", body);
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return (false, $"HTTP {(int)res.StatusCode}");

            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            bool ok = doc.RootElement.TryGetProperty("ok", out var p) && p.ValueKind == JsonValueKind.True;
            return ok ? (true, "تم تحديث كلمة مرور الزبون بنجاح.") : (false, "تعذر تحديث كلمة المرور.");
        }

        public async Task<bool> AdjustCustomerBalanceAsync(long customerId, int pointsDelta, int stampsDelta, string notes, string adminName, CancellationToken ct = default)
        {
            if (!IsConfigured()) return false;
            var body = new
            {
                p_customer_id = customerId,
                p_points_delta = pointsDelta,
                p_stamps_delta = stampsDelta,
                p_notes = string.IsNullOrWhiteSpace(notes) ? "تعديل يدوي من الإدارة" : notes.Trim(),
                p_admin_name = string.IsNullOrWhiteSpace(adminName) ? "مدير النظام" : adminName.Trim()
            };

            using var req = CreateRestRequest(HttpMethod.Post, "rpc/adjust_roma_customer_balance", body);
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return false;

            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            return doc.RootElement.TryGetProperty("ok", out var p) && p.ValueKind == JsonValueKind.True;
        }

        public async Task<bool> GrantManualRewardAsync(
            long customerId,
            string title,
            string rewardType,
            double rewardValue,
            DateTime? expiresAt,
            string notes,
            string adminName,
            bool sendPush = true,
            CancellationToken ct = default)
        {
            if (!IsConfigured() || customerId <= 0 || string.IsNullOrWhiteSpace(title)) return false;

            var payload = new
            {
                customer_id = customerId,
                title = title.Trim(),
                reward_type = rewardType,
                reward_value = Math.Max(0, Math.Round(rewardValue, 2)),
                source = "Manual",
                notes = (notes ?? string.Empty).Trim(),
                status = "Available",
                expires_at = expiresAt.HasValue ? expiresAt.Value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture) : null,
                created_by = string.IsNullOrWhiteSpace(adminName) ? "مدير النظام" : adminName.Trim()
            };

            using var req = CreateRestRequest(HttpMethod.Post, "roma_customer_rewards", payload, preferMinimal: true);
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return false;

            if (sendPush)
            {
                await SendNotificationAsync(
                    customerId,
                    "🎁 لديك هدية جديدة في ROMA Cafe!",
                    $"تم إضافة هدية خاصة على كرتك: {title.Trim()}. أبرز كرتك للكاشير للاستمتاع بها!",
                    "Reward",
                    ct).ConfigureAwait(false);
            }

            return true;
        }

        public async Task<bool> UpdateRewardStatusAsync(long rewardId, string newStatus, CancellationToken ct = default)
        {
            if (!IsConfigured() || rewardId <= 0) return false;
            using var req = CreateRestRequest(HttpMethod.Patch, $"roma_customer_rewards?id=eq.{rewardId}", new { status = newStatus }, preferMinimal: true);
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            return res.IsSuccessStatusCode;
        }

        public async Task<bool> DeleteRewardAsync(long rewardId, CancellationToken ct = default)
        {
            if (!IsConfigured() || rewardId <= 0) return false;
            using var req = CreateRestRequest(HttpMethod.Delete, $"roma_customer_rewards?id=eq.{rewardId}", preferMinimal: true);
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            return res.IsSuccessStatusCode;
        }

        // =========================================================================
        // ATOMIC ORDER AWARD + REAL WEB PUSH
        // =========================================================================

        public async Task<LoyaltyOrderAwardResult> AwardLoyaltyForOrderAsync(
            long customerId,
            double orderTotal,
            long orderId,
            int tableNumber,
            string cashierName,
            long? redeemedRewardId = null,
            IEnumerable<OrderItem>? purchasedItems = null,
            DateTimeOffset? scannedAt = null,
            string? visitNote = null,
            CancellationToken ct = default)
        {
            if (!IsConfigured())
            {
                return new LoyaltyOrderAwardResult(false, 0, 0, 0, 0, "Bronze", 0, null, null, null, null, "الربط السحابي غير مفعّل.");
            }

            var (itemsSnapshot, itemsSummary) = BuildOrderItemsSnapshot(purchasedItems);

            var rpcBody = new
            {
                p_customer_id = customerId,
                p_order_total = Math.Round(Math.Max(0, orderTotal), 2),
                p_order_id = orderId > 0 ? (long?)orderId : null,
                p_table_number = tableNumber,
                p_cashier_name = string.IsNullOrWhiteSpace(cashierName) ? "كاشير" : cashierName.Trim(),
                p_redeemed_reward_id = redeemedRewardId,
                p_items_json = itemsSnapshot,
                p_items_summary = itemsSummary,
                p_scanned_at = (scannedAt ?? DateTimeOffset.UtcNow).ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                p_visit_note = string.IsNullOrWhiteSpace(visitNote) ? null : visitNote.Trim()
            };

            using var req = CreateRestRequest(HttpMethod.Post, "rpc/award_loyalty_for_order", rpcBody);
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode)
            {
                return new LoyaltyOrderAwardResult(false, 0, 0, 0, 0, "Bronze", 0, null, null, null, null, $"HTTP {(int)res.StatusCode}");
            }

            string raw = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(raw);
            var r = doc.RootElement;
            bool ok = r.TryGetProperty("ok", out var okp) && okp.ValueKind == JsonValueKind.True;
            if (!ok)
            {
                string err = r.TryGetProperty("error", out var ep) ? (ep.GetString() ?? "ERROR") : "ERROR";
                return new LoyaltyOrderAwardResult(false, 0, 0, 0, 0, "Bronze", 0, null, null, null, null, err);
            }

            string notifTitle = r.TryGetProperty("notification_title", out var ntp) ? (ntp.GetString() ?? "ROMA Cafe ☕") : "ROMA Cafe ☕";
            string notifBody = r.TryGetProperty("notification_body", out var nbp) ? (nbp.GetString() ?? "") : "";

            // Fire real Web Push notification to customer's phone asynchronously
            if (!string.IsNullOrWhiteSpace(notifBody))
            {
                _ = SendWebPushDirectAsync(customerId, null, notifTitle, notifBody, "loyalty-earn");
            }

            return new LoyaltyOrderAwardResult(
                Ok: true,
                PointsEarned: r.TryGetProperty("points_earned", out var pe) ? pe.GetInt32() : 0,
                StampsEarned: r.TryGetProperty("stamps_earned", out var se) ? se.GetInt32() : 0,
                NewPoints: r.TryGetProperty("new_points", out var np) ? np.GetInt32() : 0,
                NewStamps: r.TryGetProperty("new_stamps", out var ns) ? ns.GetInt32() : 0,
                Tier: r.TryGetProperty("tier", out var tp) ? (tp.GetString() ?? "Bronze") : "Bronze",
                UnlockedCount: r.TryGetProperty("unlocked_count", out var uc) ? uc.GetInt32() : 0,
                UnlockedTitle: r.TryGetProperty("unlocked_title", out var ut) && ut.ValueKind == JsonValueKind.String ? ut.GetString() : null,
                RedeemedTitle: r.TryGetProperty("redeemed_title", out var rt) && rt.ValueKind == JsonValueKind.String ? rt.GetString() : null,
                NotificationTitle: notifTitle,
                NotificationBody: notifBody);
        }

        public async Task<(bool Ok, int PushSent, string Message)> SendNotificationAsync(
            long? customerId,
            string title,
            string body,
            string notifType = "Offer",
            CancellationToken ct = default)
        {
            if (!IsConfigured() || string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(body))
            {
                return (false, 0, "يرجى إدخال عنوان ونص الإشعار.");
            }

            // 1. Persist in customer in-app inbox (guaranteed delivery even if push disabled)
            var dbPayload = new
            {
                customer_id = customerId,
                title = title.Trim(),
                body = body.Trim(),
                notif_type = notifType
            };

            using var req = CreateRestRequest(HttpMethod.Post, "roma_loyalty_notifications", dbPayload, preferMinimal: true);
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode)
            {
                return (false, 0, $"تعذر حفظ الإشعار (HTTP {(int)res.StatusCode}).");
            }

            // 2. Deliver real Web Push via Supabase Edge Function
            int sent = await SendWebPushDirectAsync(customerId, null, title.Trim(), body.Trim(), notifType.ToLowerInvariant(), ct).ConfigureAwait(false);
            return (true, sent, sent > 0
                ? $"تم إرسال الإشعار بنجاح (وصل فوراً عبر Push إلى {sent} جهاز + صندوق التطبيق)!"
                : "تم إرسال الإشعار إلى صندوق تطبيق الزبائن بنجاح!");
        }

        public async Task<(int BirthdayCount, int InactiveRemindedCount)> RunAutomatedRemindersAsync(bool sendInactivityReminders, CancellationToken ct = default)
        {
            if (!IsConfigured()) return (0, 0);

            int birthdayCount = 0;
            int inactiveCount = 0;

            // 1. Auto-issue birthday rewards for today's birthdays (idempotent once/year)
            try
            {
                using var bReq = CreateRestRequest(HttpMethod.Post, "rpc/issue_birthday_rewards_today", new { });
                using var bRes = await _http.SendAsync(bReq, ct).ConfigureAwait(false);
                if (bRes.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(await bRes.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                    if (doc.RootElement.TryGetProperty("issued", out var issued) && issued.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in issued.EnumerateArray())
                        {
                            birthdayCount++;
                            long cid = item.GetProperty("customer_id").GetInt64();
                            string title = item.GetProperty("title").GetString() ?? "🎂 عيد ميلاد سعيد!";
                            string body = item.GetProperty("body").GetString() ?? "";
                            _ = SendWebPushDirectAsync(cid, null, title, body, "birthday");
                        }
                    }
                }
            }
            catch { }

            // 2. Optionally remind inactive customers who haven't visited for N days
            if (sendInactivityReminders)
            {
                try
                {
                    var settings = await GetSettingsAsync(ct).ConfigureAwait(false);
                    var customers = await GetAllCustomersAsync(null, ct).ConfigureAwait(false);
                    var cutoff = DateTimeOffset.UtcNow.AddDays(-Math.Max(1, settings.InactivityReminderDays));

                    var inactiveIds = customers
                        .Where(c => c.IsActive && ((c.LastVisitAt.HasValue && c.LastVisitAt.Value < cutoff) ||
                                                   (!c.LastVisitAt.HasValue && c.CreatedAt.HasValue && c.CreatedAt.Value < cutoff)))
                        .Select(c => c.Id)
                        .ToList();

                    if (inactiveIds.Count > 0)
                    {
                        string title = "☕ اشتقنالك في ROMA Cafe!";
                        string body = string.IsNullOrWhiteSpace(settings.InactivityReminderMessage)
                            ? "اشتقنالك في ROMA Cafe ☕ تفضل زورنا اليوم!"
                            : settings.InactivityReminderMessage;

                        foreach (var cid in inactiveIds)
                        {
                            var row = new { customer_id = cid, title, body, notif_type = "Reminder" };
                            using var nReq = CreateRestRequest(HttpMethod.Post, "roma_loyalty_notifications", row, preferMinimal: true);
                            using var nRes = await _http.SendAsync(nReq, ct).ConfigureAwait(false);
                        }

                        await SendWebPushDirectAsync(null, inactiveIds, title, body, "reminder", ct).ConfigureAwait(false);
                        inactiveCount = inactiveIds.Count;
                    }
                }
                catch { }
            }

            return (birthdayCount, inactiveCount);
        }

        private async Task<int> SendWebPushDirectAsync(long? customerId, List<long>? customerIds, string title, string body, string tag, CancellationToken ct = default)
        {
            try
            {
                var payload = new
                {
                    customer_id = customerId,
                    customer_ids = customerIds,
                    title,
                    body,
                    url = "/",
                    tag
                };

                using var req = CreateFunctionRequest("send-roma-push", payload);
                using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (!res.IsSuccessStatusCode) return 0;

                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                return doc.RootElement.TryGetProperty("sent", out var sp) && sp.TryGetInt32(out int sent) ? sent : 0;
            }
            catch
            {
                return 0;
            }
        }
    }
}
