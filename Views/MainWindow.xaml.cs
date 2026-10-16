using System.Windows;
using System.Windows.Controls;

namespace DoubleShoter.Views
{
    public partial class MainWindow : Window
    {
        // Consolidated Single-WebView Player Environment
        private Microsoft.Web.WebView2.Core.CoreWebView2Environment? _sharedEnvironment;

        // ── Preview WebView2 state (for display in the panel) ─────────────
        private bool _previewInitialized = false;
        private System.Windows.Threading.DispatcherTimer? _titleTimer;

        public MainWindow()
        {
            InitializeComponent();
            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;
        }

        // ══════════════════════════════════════════════════════════════════
        // STARTUP / SHUTDOWN
        // ══════════════════════════════════════════════════════════════════

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // 1. Start the title polling timer
            _titleTimer = new System.Windows.Threading.DispatcherTimer();
            _titleTimer.Interval = System.TimeSpan.FromSeconds(2);
            _titleTimer.Tick += TitleTimer_Tick;
            _titleTimer.Start();

            // 2. Register to VM property changed for lazy loading WebView2
            if (DataContext is ViewModels.MainViewModel vm)
            {
                vm.PropertyChanged += Vm_PropertyChanged;
            }
        }

        private async void Vm_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "IsYoutubeVisible" || e.PropertyName == "IsYoutubeMiniVisible")
            {
                if (DataContext is ViewModels.MainViewModel vm && (vm.IsYoutubeVisible || vm.IsYoutubeMiniVisible))
                {
                    await InitializePreviewAsync();
                }
            }
        }

        private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            // Clean shutdown
        }

        // ══════════════════════════════════════════════════════════════════
        // PREVIEW WEBVIEW2 (muted, display only)
        // ══════════════════════════════════════════════════════════════════

        private async System.Threading.Tasks.Task InitializePreviewAsync()
        {
            if (_previewInitialized) return;

            try
            {
                string cacheFolder = System.IO.Path.Combine(
                    System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),
                    "DoubleShoter", "WebView2Cache");
                System.IO.Directory.CreateDirectory(cacheFolder);

                // Performance optimizations for low-spec cashier environments
                var options = new Microsoft.Web.WebView2.Core.CoreWebView2EnvironmentOptions(
                    additionalBrowserArguments: "--autoplay-policy=no-user-gesture-required " +
                                                 "--disable-background-timer-throttling " +
                                                 "--disable-backgrounding-occluded-windows " +
                                                 "--disable-renderer-backgrounding " +
                                                 "--disable-features=CalculateWindowOcclusion " +
                                                 "--disable-gpu-program-cache " +
                                                 "--disable-gpu-shader-disk-cache " +
                                                 "--disable-smooth-scrolling");

                _sharedEnvironment = await Microsoft.Web.WebView2.Core.CoreWebView2Environment
                                        .CreateAsync(null, cacheFolder, options);

                await YoutubePreviewWebView.EnsureCoreWebView2Async(_sharedEnvironment);

                // Mobile UA
                YoutubePreviewWebView.CoreWebView2.Settings.UserAgent =
                    "Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 " +
                    "(KHTML, like Gecko) Chrome/114.0.0.0 Mobile Safari/537.36";
                YoutubePreviewWebView.CoreWebView2.Settings.IsPasswordAutosaveEnabled = false;
                YoutubePreviewWebView.CoreWebView2.Settings.IsGeneralAutofillEnabled  = false;

                // Inject script to override Page Visibility API on document creation to keep audio playing in background/minimized state
                await YoutubePreviewWebView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(@"
                    (function() {
                        try {
                            Object.defineProperty(document, 'hidden', { get: function() { return false; } });
                            Object.defineProperty(document, 'visibilityState', { get: function() { return 'visible'; } });
                            Object.defineProperty(document, 'webkitHidden', { get: function() { return false; } });
                            Object.defineProperty(document, 'webkitVisibilityState', { get: function() { return 'visible'; } });
                        } catch (e) {}

                        document.addEventListener('visibilitychange', function(e) {
                            e.stopImmediatePropagation();
                        }, true);
                        document.addEventListener('webkitvisibilitychange', function(e) {
                            e.stopImmediatePropagation();
                        }, true);
                    })();
                ");

                // After each page load: inject ad blocker and autoplay adjustments
                YoutubePreviewWebView.CoreWebView2.NavigationCompleted += async (s, ev) =>
                {
                    await InjectPreviewScriptAsync();
                };

                // Auto-recover only from critical rendering or browser process crashes, not temporary GPU/renderer unresponsive states
                YoutubePreviewWebView.CoreWebView2.ProcessFailed += (s, ev) =>
                {
                    System.Diagnostics.Debug.WriteLine($"WebView2 process failed: {ev.ProcessFailedKind}, reason: {ev.Reason}");
                    if (ev.ProcessFailedKind == Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.RenderProcessExited ||
                        ev.ProcessFailedKind == Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.BrowserProcessExited)
                    {
                        try
                        {
                            YoutubePreviewWebView.Reload();
                        }
                        catch { }
                    }
                };

                YoutubePreviewWebView.Source = new System.Uri("https://m.youtube.com");

                _previewInitialized = true;
                WebViewErrorCard.Visibility = Visibility.Collapsed;
            }
            catch (System.Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Preview init failed: {ex.Message}");
                WebViewErrorCard.Visibility = Visibility.Visible;
                TxtWebViewErrorDetails.Text       = $"تفاصيل: {ex.Message}";
                TxtWebViewErrorDetails.Visibility = Visibility.Visible;
            }
        }

        private async System.Threading.Tasks.Task InjectPreviewScriptAsync()
        {
            try
            {
                if (YoutubePreviewWebView.CoreWebView2 == null) return;
                await YoutubePreviewWebView.ExecuteScriptAsync(@"
                    (function() {
                        // ── Ad Blocker ──────────────────────────────────────────
                        var s = document.createElement('style');
                        s.innerHTML = `
                            .ad-container, #masthead-ad, .video-ads,
                            .ytp-ad-progress-list, .ytp-ad-overlay-container,
                            .ytp-ad-message-container, .player-ads,
                            ytd-promoted-sparkles-web-renderer,
                            ytd-display-ad-renderer,
                            .ad-showing, .ad-interrupting { display:none!important }
                        `;
                        document.head.appendChild(s);

                        // Unmute all videos (this is the single main audio source now)
                        function unmuteAll() {
                            document.querySelectorAll('video').forEach(function(v) {
                                v.muted = false;
                            });
                        }
                        unmuteAll();
                        new MutationObserver(unmuteAll).observe(document.body || document,
                            { childList: true, subtree: true });

                        // ── Skip ads ────────────────────────────────────────────
                        setInterval(function() {
                            var skip = document.querySelector(
                                '.ytp-ad-skip-button,.ytp-ad-skip-button-modern,.ytp-skip-ad-button');
                            if (skip) skip.click();
                        }, 500);
                    })();
                ");
            }
            catch { /* fail silently */ }
        }

        // Audio synchronization event handler removed (obsolete under single WebView design)

        // ══════════════════════════════════════════════════════════════════
        // PRESET BUTTONS
        // ══════════════════════════════════════════════════════════════════

        private void BtnPreset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string url)
            {
                try
                {
                    var uri = new System.Uri(url);
                    // Navigate directly on our single active player
                    if (_previewInitialized && YoutubePreviewWebView.CoreWebView2 != null)
                        YoutubePreviewWebView.Source = uri;
                }
                catch (System.Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Preset navigate failed: {ex.Message}");
                }
            }
        }

        // ══════════════════════════════════════════════════════════════════
        // ERROR BUTTONS
        // ══════════════════════════════════════════════════════════════════

        private async void BtnRetryWebView_Click(object sender, RoutedEventArgs e)
        {
            _previewInitialized                 = false;
            WebViewErrorCard.Visibility = Visibility.Collapsed;
            await InitializePreviewAsync();
        }

        private async void BtnInstallWebView_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn) { btn.IsEnabled = false; btn.Content = "جاري التحميل..."; }

            try
            {
                string tempPath = System.IO.Path.Combine(
                    System.IO.Path.GetTempPath(), "MicrosoftEdgeWebview2Setup.exe");

                using (var client = new System.Net.Http.HttpClient())
                {
                    var response = await client.GetAsync(
                        "https://go.microsoft.com/fwlink/p/?LinkId=2124703");
                    response.EnsureSuccessStatusCode();
                    using var fs = new System.IO.FileStream(
                        tempPath, System.IO.FileMode.Create,
                        System.IO.FileAccess.Write, System.IO.FileShare.None);
                    await response.Content.CopyToAsync(fs);
                }

                if (sender is Button b2) b2.Content = "جاري التثبيت...";

                int exitCode = -1;
                await System.Threading.Tasks.Task.Run(() =>
                {
                    using var proc = System.Diagnostics.Process.Start(
                        new System.Diagnostics.ProcessStartInfo
                        {
                            FileName        = tempPath,
                            UseShellExecute = true,
                            Verb            = "runas"
                        });
                    proc?.WaitForExit();
                    exitCode = proc?.ExitCode ?? -1;
                });

                if (exitCode == 0)
                {
                    if (sender is Button b3) b3.Content = "تم التثبيت بنجاح!";
                    await System.Threading.Tasks.Task.Delay(1200);
                    _previewInitialized                 = false;
                    WebViewErrorCard.Visibility = Visibility.Collapsed;
                    await InitializePreviewAsync();
                }
                else throw new System.Exception($"رمز الخطأ: {exitCode}");
            }
            catch (System.Exception ex)
            {
                System.Windows.MessageBox.Show(
                    $"فشل تثبيت WebView2:\n{ex.Message}\nيرجى المحاولة يدوياً.");
                if (sender is Button b4) { b4.IsEnabled = true; b4.Content = "تثبيت تلقائي لـ WebView2"; }
                TxtWebViewErrorDetails.Text       = $"فشل: {ex.Message}";
                TxtWebViewErrorDetails.Visibility = Visibility.Visible;
            }
        }

        // ══════════════════════════════════════════════════════════════════
        // WINDOW CHROME BUTTONS
        // ══════════════════════════════════════════════════════════════════

        private void BtnMinimize_Click(object sender, RoutedEventArgs e)
            => WindowState = WindowState.Minimized;

        private void BtnMaximize_Click(object sender, RoutedEventArgs e)
            => WindowState = WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;

        private void BtnClose_Click(object sender, RoutedEventArgs e)
            => Close();

        // ══════════════════════════════════════════════════════════════════
        // YOUTUBE MINI PLAYER CONTROLS & API
        // ══════════════════════════════════════════════════════════════════

        public async System.Threading.Tasks.Task<string> GetTitleAsync()
        {
            if (!_previewInitialized || YoutubePreviewWebView.CoreWebView2 == null) return "لا توجد أغنية";
            try
            {
                string rawTitle = await YoutubePreviewWebView.ExecuteScriptAsync("document.title");
                if (string.IsNullOrEmpty(rawTitle) || rawTitle == "null") return "لا توجد أغنية";
                
                string title = System.Text.Json.JsonSerializer.Deserialize<string>(rawTitle) ?? "";
                if (title.EndsWith(" - YouTube"))
                {
                    title = title.Substring(0, title.Length - 10);
                }
                return string.IsNullOrEmpty(title) || title == "YouTube" ? "لا توجد أغنية" : title;
            }
            catch
            {
                return "لا توجد أغنية";
            }
        }

        public async System.Threading.Tasks.Task TogglePlayPauseAsync()
        {
            if (!_previewInitialized || YoutubePreviewWebView.CoreWebView2 == null) return;
            try
            {
                await YoutubePreviewWebView.ExecuteScriptAsync(@"
                    (function() {
                        var v = document.querySelector('video');
                        if (v) {
                            if (v.paused) v.play(); else v.pause();
                        }
                    })();
                ");
            }
            catch (System.Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"PlayPause failed: {ex.Message}");
            }
        }

        public async System.Threading.Tasks.Task NextTrackAsync()
        {
            if (!_previewInitialized || YoutubePreviewWebView.CoreWebView2 == null) return;
            try
            {
                await YoutubePreviewWebView.ExecuteScriptAsync(@"
                    (function() {
                        var nextBtn = document.querySelector('.ytp-next-button') || document.querySelector('button[aria-label=""Next video""]') || document.querySelector('button[aria-label=""Next""]') || document.querySelector('.next-button');
                        if (nextBtn) {
                            nextBtn.click();
                        } else {
                            var firstNext = document.querySelector('a.compact-media-item-image') || document.querySelector('ytd-compact-video-renderer a');
                            if (firstNext) firstNext.click();
                        }
                    })();
                ");
            }
            catch (System.Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Next track failed: {ex.Message}");
            }
        }

        public async System.Threading.Tasks.Task PrevTrackAsync()
        {
            if (!_previewInitialized || YoutubePreviewWebView.CoreWebView2 == null) return;
            try
            {
                await YoutubePreviewWebView.ExecuteScriptAsync(@"
                    (function() {
                        var prevBtn = document.querySelector('.ytp-prev-button') || document.querySelector('button[aria-label=""Previous""]') || document.querySelector('.prev-button');
                        if (prevBtn) {
                            prevBtn.click();
                        } else {
                            window.history.back();
                        }
                    })();
                ");
            }
            catch (System.Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Prev track failed: {ex.Message}");
            }
        }

        private async void TitleTimer_Tick(object? sender, System.EventArgs e)
        {
            if (_previewInitialized && YoutubePreviewWebView.CoreWebView2 != null)
            {
                string title = await GetTitleAsync();
                TxtMiniPlayerTitle.Text = title;
            }
        }

        private async void BtnMiniPlayPause_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            await TogglePlayPauseAsync();
        }

        private async void BtnMiniNext_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            await NextTrackAsync();
        }

        private async void BtnMiniPrev_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            await PrevTrackAsync();
        }

        private void BtnMiniMaximize_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            if (DataContext is ViewModels.MainViewModel vm)
            {
                vm.IsYoutubeVisible = true;
                vm.IsYoutubeMiniVisible = false;
            }
        }

        private void BtnMinimizePlayer_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            if (DataContext is ViewModels.MainViewModel vm)
            {
                vm.IsYoutubeVisible = false;
                vm.IsYoutubeMiniVisible = true;
            }
        }
    }
}
