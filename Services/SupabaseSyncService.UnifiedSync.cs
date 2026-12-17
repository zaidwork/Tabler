using System;
using System.Collections.Generic;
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

namespace DoubleShoter.Services
{
    public enum CloudSyncAction
    {
        NoOp,
        Pull,
        Push,
        BootstrapPush,
        MergeAndPush
    }

    public partial class SupabaseSyncService
    {
        private readonly SemaphoreSlim _domainSyncLock = new(1, 1);
        private CancellationTokenSource? _debouncePushCts;
        private readonly object _debounceLock = new();

        public event Action<IReadOnlyCollection<string>>? CloudDomainsUpdated;

        /// <summary>
        /// Pure, deterministic sync state machine protecting cloud data from fresh/empty PCs
        /// while seamlessly bootstrapping the shop's main PC and merging offline conflicts.
        /// </summary>
        public static CloudSyncAction DetermineSyncAction(
            long localRev,
            bool isLocalDirty,
            bool hasLocalBusinessData,
            long cloudRev,
            string? cloudDeviceId,
            string myDeviceId)
        {
            bool isRemoteAdvance = cloudRev > localRev &&
                !string.Equals(cloudDeviceId?.Trim(), myDeviceId?.Trim(), StringComparison.OrdinalIgnoreCase);

            if (isRemoteAdvance)
            {
                return isLocalDirty ? CloudSyncAction.MergeAndPush : CloudSyncAction.Pull;
            }

            if (cloudRev == 0 && localRev == 0)
            {
                if (isLocalDirty || hasLocalBusinessData)
                {
                    return CloudSyncAction.BootstrapPush;
                }
                return CloudSyncAction.NoOp;
            }

            if (isLocalDirty)
            {
                return CloudSyncAction.Push;
            }

            return CloudSyncAction.NoOp;
        }

        /// <summary>
        /// Builds the Garson cloud waiters_json payload by syncing ONLY Waiter-role accounts,
        /// strictly preserving existing cloud Admin entries so changing an Admin's local POS password
        /// on PC #2 NEVER leaks to PC #1 or overwrites the cafe's existing Garson Admin hash!
        /// </summary>
        public static string BuildMergedGarsonWaitersJson(string? existingCloudWaitersJson, IEnumerable<User> localUsers)
        {
            var merged = new List<Dictionary<string, object?>>();

            // 1. Preserve existing Admin entries already in cloud waiters_json (never clobber from another PC!)
            if (!string.IsNullOrWhiteSpace(existingCloudWaitersJson))
            {
                try
                {
                    using var doc = JsonDocument.Parse(existingCloudWaitersJson);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var elem in doc.RootElement.EnumerateArray())
                        {
                            if (elem.ValueKind != JsonValueKind.Object) continue;
                            string role = elem.TryGetProperty("role", out var rProp) ? (rProp.GetString() ?? "") : "";
                            if (ViewModels.MainViewModel.IsAdminRole(role))
                            {
                                var entry = new Dictionary<string, object?>();
                                if (elem.TryGetProperty("id", out var idProp) && idProp.TryGetInt32(out int idVal)) entry["id"] = idVal;
                                if (elem.TryGetProperty("name", out var nProp)) entry["name"] = nProp.GetString() ?? "";
                                if (elem.TryGetProperty("pinHash", out var phProp)) entry["pinHash"] = phProp.GetString() ?? "";
                                entry["role"] = role;
                                if (entry.ContainsKey("pinHash") && !string.IsNullOrWhiteSpace(entry["pinHash"]?.ToString()))
                                {
                                    merged.Add(entry);
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            // 2. Append strictly Waiter-role accounts (hashed PINs only, never Cashiers, never local Admin PINs)
            foreach (var u in localUsers ?? Array.Empty<User>())
            {
                if (string.IsNullOrWhiteSpace(u.Pin)) continue;
                if (!IsWaiterOnlyRole(u.Role)) continue;

                merged.Add(new Dictionary<string, object?>
                {
                    ["id"] = u.Id,
                    ["name"] = u.Username,
                    ["pinHash"] = ComputeWaiterPinHash(u.Pin),
                    ["role"] = u.Role
                });
            }

            return JsonSerializer.Serialize(merged);
        }

        public static bool IsWaiterOnlyRole(string? role)
        {
            if (string.IsNullOrWhiteSpace(role)) return false;
            string r = role.Trim();
            return r.Equals("Waiter", StringComparison.OrdinalIgnoreCase) ||
                   r == "جارسون" ||
                   r == "جرسون";
        }

        /// <summary>
        /// Explicitly syncs ONLY Waiter-role PIN hashes to Garson (omerta_menu.waiters_json),
        /// never syncing or overwriting local POS Admin/Cashier passwords across PCs.
        /// </summary>
        public async Task SyncWaitersToGarsonCloudAsync()
        {
            if (!IsConfigured()) return;
            try
            {
                string existingWaitersJson = "[]";
                using (var getReq = CreateRequest(HttpMethod.Get, "omerta_menu?id=eq.1&select=waiters_json"))
                using (var getRes = await _http.SendAsync(getReq).ConfigureAwait(false))
                {
                    if (getRes.IsSuccessStatusCode)
                    {
                        string body = await getRes.Content.ReadAsStringAsync().ConfigureAwait(false);
                        using var doc = JsonDocument.Parse(body);
                        if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0 &&
                            doc.RootElement[0].TryGetProperty("waiters_json", out var wProp))
                        {
                            existingWaitersJson = wProp.GetRawText();
                        }
                    }
                }

                var localUsers = DatabaseHelper.GetUsers();
                string mergedWaitersRaw = BuildMergedGarsonWaitersJson(existingWaitersJson, localUsers);
                using var parsedWaiters = JsonDocument.Parse(mergedWaitersRaw);

                var payload = new
                {
                    waiters_json = parsedWaiters.RootElement,
                    updated_at = DateTime.UtcNow
                };

                using var patchReq = CreateRequest(HttpMethod.Patch, "omerta_menu?id=eq.1", payload, preferMinimal: true);
                using var patchRes = await _http.SendAsync(patchReq).ConfigureAwait(false);
                if (!patchRes.IsSuccessStatusCode)
                {
                    System.Diagnostics.Debug.WriteLine($"SyncWaitersToGarsonCloudAsync HTTP {(int)patchRes.StatusCode}");
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"SyncWaitersToGarsonCloudAsync failed: {ex.Message}");
            }
        }

        private void OnLocalDomainMutated(string domain)
        {
            if (!_isRunning || !IsConfigured()) return;

            CancellationToken token;
            lock (_debounceLock)
            {
                try { _debouncePushCts?.Cancel(); } catch { }
                _debouncePushCts?.Dispose();
                _debouncePushCts = new CancellationTokenSource();
                token = _debouncePushCts.Token;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(450, token).ConfigureAwait(false);
                    if (!token.IsCancellationRequested && _isRunning)
                    {
                        await SyncAllDomainsCycleAsync(token).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Debounced cloud push failed: {ex.Message}");
                }
            });
        }

        public Task<bool> SyncAllDomainsNowAsync(CancellationToken ct = default) =>
            SyncAllDomainsCycleAsync(ct);

        /// <summary>
        /// Performs one complete, pull-first bidirectional sync cycle across all 8 business domains
        /// (strictly excluding local users/PINs) with optimistic locking and offline conflict merge.
        /// </summary>
        private async Task<bool> SyncAllDomainsCycleAsync(CancellationToken ct)
        {
            if (!IsConfigured()) return false;

            if (!await _domainSyncLock.WaitAsync(0, ct).ConfigureAwait(false))
            {
                return true; // Another sync cycle is already running
            }

            try
            {
                string myDeviceId = DatabaseHelper.GetOrCreateSyncDeviceId();
                bool hasLocalBusinessData = DatabaseHelper.HasLocalBusinessData();

                // 1. Lightweight metadata poll (~400 bytes total across all 8 domains!)
                using var metaReq = CreateRequest(HttpMethod.Get, "roma_sync_domains?select=domain,revision,updated_by_device");
                using var metaRes = await _http.SendAsync(metaReq, ct).ConfigureAwait(false);
                if (!metaRes.IsSuccessStatusCode)
                {
                    return false;
                }

                string metaJson = await metaRes.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                var cloudMeta = new Dictionary<string, (long Rev, string DeviceId)>(StringComparer.OrdinalIgnoreCase);

                using (var doc = JsonDocument.Parse(metaJson))
                {
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var row in doc.RootElement.EnumerateArray())
                        {
                            string dom = row.TryGetProperty("domain", out var dp) ? (dp.GetString() ?? "") : "";
                            long rev = row.TryGetProperty("revision", out var rp) && rp.TryGetInt64(out long rv) ? rv : 0;
                            string dev = row.TryGetProperty("updated_by_device", out var dvp) ? (dvp.GetString() ?? "") : "";
                            if (!string.IsNullOrWhiteSpace(dom))
                            {
                                cloudMeta[dom] = (rev, dev);
                            }
                        }
                    }
                }

                var pulledDomains = new List<string>();
                bool pushedMenu = false;
                bool pushedTables = false;

                foreach (var domain in DatabaseHelper.SyncDomainNames)
                {
                    ct.ThrowIfCancellationRequested();

                    cloudMeta.TryGetValue(domain, out var meta);
                    long cloudRev = meta.Rev;
                    string cloudDevice = meta.DeviceId ?? string.Empty;
                    long localRev = DatabaseHelper.GetCloudDomainRevision(domain);
                    bool isDirty = DatabaseHelper.IsCloudDomainDirty(domain);

                    var action = DetermineSyncAction(localRev, isDirty, hasLocalBusinessData, cloudRev, cloudDevice, myDeviceId);

                    switch (action)
                    {
                        case CloudSyncAction.Pull:
                            {
                                var fetched = await FetchSingleDomainPayloadAsync(domain, ct).ConfigureAwait(false);
                                if (fetched.HasValue && DatabaseHelper.ApplyCloudDomainJson(domain, fetched.Value.PayloadJson, fetched.Value.Revision))
                                {
                                    pulledDomains.Add(domain);
                                }
                                break;
                            }

                        case CloudSyncAction.BootstrapPush:
                        case CloudSyncAction.Push:
                            {
                                bool pushed = await PushDomainWithConflictRetryAsync(domain, cloudRev, myDeviceId, ct).ConfigureAwait(false);
                                if (pushed)
                                {
                                    if (domain == "menu") pushedMenu = true;
                                    if (domain == "tables") pushedTables = true;
                                }
                                break;
                            }

                        case CloudSyncAction.MergeAndPush:
                            {
                                var fetched = await FetchSingleDomainPayloadAsync(domain, ct).ConfigureAwait(false);
                                if (fetched.HasValue && DatabaseHelper.MergeCloudDomainJson(domain, fetched.Value.PayloadJson, fetched.Value.Revision))
                                {
                                    pulledDomains.Add(domain);
                                    bool pushed = await PushDomainWithConflictRetryAsync(domain, fetched.Value.Revision, myDeviceId, ct).ConfigureAwait(false);
                                    if (pushed)
                                    {
                                        if (domain == "menu") pushedMenu = true;
                                        if (domain == "tables") pushedTables = true;
                                    }
                                }
                                break;
                            }
                    }
                }

                // Keep Garson projection tables updated whenever menu or tables were pushed
                if (pushedMenu)
                {
                    await PushMenuToCloudAsync().ConfigureAwait(false);
                }
                if (pushedTables)
                {
                    await SyncTablesToCloudAsync().ConfigureAwait(false);
                }

                if (pulledDomains.Count > 0)
                {
                    var snapshot = pulledDomains.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        CloudDomainsUpdated?.Invoke(snapshot);
                    }));
                }

                return true;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"SyncAllDomainsCycleAsync error: {ex.Message}");
                return false;
            }
            finally
            {
                _domainSyncLock.Release();
            }
        }

        private async Task<(long Revision, string PayloadJson)?> FetchSingleDomainPayloadAsync(string domain, CancellationToken ct)
        {
            using var req = CreateRequest(HttpMethod.Get, $"roma_sync_domains?domain=eq.{Uri.EscapeDataString(domain)}&select=revision,payload");
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return null;

            string body = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            {
                return null;
            }

            var row = doc.RootElement[0];
            long rev = row.TryGetProperty("revision", out var rp) && rp.TryGetInt64(out long r) ? r : 0;
            string payloadJson = row.TryGetProperty("payload", out var pp) ? pp.GetRawText() : "{}";
            return (rev, payloadJson);
        }

        private async Task<bool> PushDomainWithConflictRetryAsync(string domain, long expectedRev, string myDeviceId, CancellationToken ct)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                string exportedJson = DatabaseHelper.ExportCloudDomainJson(domain);
                using var payloadDoc = JsonDocument.Parse(exportedJson);

                var rpcBody = new
                {
                    p_domain = domain,
                    p_expected_rev = expectedRev,
                    p_device_id = myDeviceId,
                    p_payload = payloadDoc.RootElement
                };

                using var req = CreateRequest(HttpMethod.Post, "rpc/push_pos_domain", rpcBody);
                using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (!res.IsSuccessStatusCode) return false;

                string respJson = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var respDoc = JsonDocument.Parse(respJson);
                var root = respDoc.RootElement;

                bool ok = root.TryGetProperty("ok", out var okProp) && okProp.ValueKind == JsonValueKind.True;
                if (ok)
                {
                    long newRev = root.TryGetProperty("revision", out var revProp) && revProp.TryGetInt64(out long nr) ? nr : expectedRev + 1;
                    DatabaseHelper.SetCloudDomainRevision(domain, newRev);
                    DatabaseHelper.ClearDomainDirty(domain);
                    return true;
                }

                bool conflict = root.TryGetProperty("conflict", out var confProp) && confProp.ValueKind == JsonValueKind.True;
                if (conflict && attempt == 0)
                {
                    var latest = await FetchSingleDomainPayloadAsync(domain, ct).ConfigureAwait(false);
                    if (latest.HasValue && DatabaseHelper.MergeCloudDomainJson(domain, latest.Value.PayloadJson, latest.Value.Revision))
                    {
                        expectedRev = latest.Value.Revision;
                        continue;
                    }
                }

                return false;
            }

            return false;
        }
    }
}
