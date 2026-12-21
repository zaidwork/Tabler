using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DoubleShoter.DataAccess;
using DoubleShoter.Helpers;

namespace DoubleShoter.Services
{
    /// <summary>
    /// Zero-Trust Unified Multi-PC Cloud Sync Engine (via authenticated roma-pos-api Edge Function).
    /// Synchronizes all POS business domains across multiple PCs in real time while
    /// keeping local POS user PINs 100% isolated per device and locking down Supabase RLS from public browsers.
    /// </summary>
    public partial class SupabaseSyncService
    {
        private static SupabaseSyncService? _instance;
        public static SupabaseSyncService Instance => _instance ??= new SupabaseSyncService();

        private readonly HttpClient _http;
        private CancellationTokenSource? _cts;
        private volatile bool _isRunning = false;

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

        private SupabaseSyncService()
        {
            var handler = new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
                EnableMultipleHttp2Connections = true
            };
            _http = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(12)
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

        private async Task BackgroundSyncLoop(CancellationToken ct)
        {
            try
            {
                await Task.Delay(800, ct).ConfigureAwait(false);

                // Pull-first unified multi-PC cloud sync + warm up 0ms ROMA Club laser-scan cache!
                if (IsConfigured())
                {
                    IsConnected = await SyncAllDomainsCycleAsync(ct).ConfigureAwait(false);

                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await LoyaltyService.Instance.WarmCacheAsync(ct).ConfigureAwait(false);
                            await LoyaltyService.Instance.RunAutomatedRemindersAsync(sendInactivityReminders: false, ct).ConfigureAwait(false);
                        }
                        catch { }
                    }, ct);
                }

                while (!ct.IsCancellationRequested && _isRunning)
                {
                    try
                    {
                        if (IsConfigured())
                        {
                            IsConnected = await SyncAllDomainsCycleAsync(ct).ConfigureAwait(false);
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

                    await Task.Delay(3000, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown
            }
        }

        private bool IsConfigured()
        {
            var url = SettingsHelper.Current.SupabaseUrl;
            var key = SettingsHelper.Current.SupabaseAnonKey;
            return SettingsHelper.Current.AutoCloudSync &&
                   !string.IsNullOrWhiteSpace(url) &&
                   !string.IsNullOrWhiteSpace(key) &&
                   !url.Contains("YOUR-PROJECT", StringComparison.OrdinalIgnoreCase) &&
                   SettingsHelper.HasPosApiSecret();
        }

        private HttpRequestMessage CreatePosGatewayRequest(object body)
        {
            var url = SettingsHelper.Current.SupabaseUrl.TrimEnd('/') + "/functions/v1/roma-pos-api";
            var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.Add("apikey", SettingsHelper.Current.SupabaseAnonKey);
            req.Headers.Add("Authorization", "Bearer " + SettingsHelper.Current.SupabaseAnonKey);
            req.Headers.Add("x-roma-pos-secret", SettingsHelper.GetPosApiSecret());

            string json = JsonSerializer.Serialize(body);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            return req;
        }
    }
}
