using TiktokStreakSaver.Localization;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Webkit;
using Android.Runtime;
using AndroidX.Core.App;
using Android.Content.PM;
using Java.Interop;
using TiktokStreakSaver.Models;
using TiktokStreakSaver.Services;
using TiktokStreakSaver.Platforms.Android;
using WebView = Android.Webkit.WebView;

namespace TiktokStreakSaver.Platforms.Android.Services;

[Service(Name = AppConstants.PackageName + ".Services.StreakService", ForegroundServiceType = global::Android.Content.PM.ForegroundService.TypeDataSync)]
[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public class StreakService : Service
{
    private const string ChannelId = "streak_service_channel";
    private const string ChannelName = "Streak Service";
    /// <summary>Ongoing foreground + completion / offline alerts that should be visible (not Low importance).</summary>
    private const string StatusChannelId = "streak_status_channel";
    private const string StatusChannelName = "Streak status";
    private const int NotificationId = 1001;

    private WebView? _webView;
    private Handler? _mainHandler;
    private SettingsService? _settingsService;
    private List<FriendConfig>? _friendsToProcess;
    private int _currentFriendIndex;
    private StreakRunResult? _runResult;
    private HashSet<string>? _targetFriendIds;
    private PowerManager.WakeLock? _wakeLock;
    private string _baseScript = string.Empty;
    private readonly List<string> _disabledUsernames = new();
    private const string UserNotFoundError = "User not found in chat list";

    // ── Randomized Normal Messages state ──
    private List<string>? _shuffledNormalMessages;
    private int _normalMessageIndex = 0;

    private readonly Random _rng = new();

    // ── Service lifecycle flags ──
    private bool _isCancelRequested = false;
    private bool _automationStarted = false;

    // ── Direct username navigation state ──
    private bool _useDirectForCurrentTarget = false;
    private bool _wasOnDirectTarget = false;
    private bool _awaitingMessagesForGroup = false;
    private bool _profileScriptInjected = false;
    private DirectNavigationPhase _directPhase = DirectNavigationPhase.None;
    private int _currentNavigationToken = 0;
    private Java.Lang.IRunnable? _directTimeoutRunnable;

    private const int ProfilePageLoadTimeoutMs = 20_000;
    private const int ProfileJsTimeoutMs = 15_000;
    private const int ChatPageLoadTimeoutMs = 20_000;
    // Covers the whole direct-chat script: up to 10s waiting for the chat header,
    // 8s for the composer/history, typing, and 3s of send verification. A shorter
    // timeout could fire after Send was clicked and trigger a duplicate retry.
    private const int ChatJsTimeoutMs = 30_000;
    private const int ChatSpaSettleDelayMs = 3_000;

    private static readonly System.Text.RegularExpressions.Regex ScriptPlaceholderRegex =
        new(@"\[(DirectMode|DirectPhase|IsGroup|UserName|Message|ReadOnly)\]", System.Text.RegularExpressions.RegexOptions.Compiled);

    // ── Run-level mutex: prevents concurrent automation sessions ──
    private static volatile bool _isRunning = false;
    private static readonly object _runLock = new();

    /// <summary>
    /// True while an automation session is active. Checked by StreakScheduler.RunNow
    /// and OnStartCommand to prevent overlapping runs.
    /// </summary>
    public static bool IsRunning => _isRunning;

    private int _cooldownSkippedCount = 0;

    private int _failureAttemptsForCurrentFriend;
    private const int MaxSendAttemptsPerFriend = 4;
    private bool _allowSendRetries = true;
    private bool _readOnly;
    private int _readOnlyFailures;

    private static readonly object LogLock = new();
    private static readonly List<string> _logs = new();

    public static List<string> GetLogs()
    {
        lock (LogLock)
            return new List<string>(_logs);
    }

    public static void ClearLogs()
    {
        lock (LogLock)
            _logs.Clear();
    }

    private static void AppLog(string phase, string username, string message)
    {
        var entry = $"[{DateTime.Now:HH:mm:ss}] [{phase}] [{username}] {message}";
        lock (LogLock)
            _logs.Add(entry);
        System.Diagnostics.Debug.WriteLine(entry);
    }

    public override void OnCreate()
    {
        base.OnCreate();

        // Create notification channel FIRST before anything else
        CreateNotificationChannel();
        CreateStatusNotificationChannel();

        _mainHandler = new Handler(Looper.MainLooper!);
        _settingsService = new SettingsService();
        AcquireWakeLock();

        // Start foreground IMMEDIATELY in OnCreate to avoid ANR
        StartForegroundServiceImmediate();
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action == "STOP_SERVICE")
        {
            _isCancelRequested = true;
            ResetDirectNavigationState();
            AppLog("SYSTEM", "-", "Service stop requested by user");
            CompleteService(false, "Run stopped by user.");
            return StartCommandResult.NotSticky;
        }

        // Ensure we're in foreground mode (in case OnCreate didn't complete it)
        StartForegroundServiceImmediate();

        // ── Run-level mutex: ignore duplicate starts while a session is active ──
        // IMPORTANT: Do not StopSelf() here — a second start (e.g. alarm + Run now) would kill the in-flight run.
        lock (_runLock)
        {
            if (_isRunning)
            {
                AppLog("SYSTEM", "-", "OnStartCommand ignored — automation already running");
                return StartCommandResult.NotSticky;
            }
            _isRunning = true;
        }

        ResetDirectNavigationState();

        var targetIds = intent?.GetStringExtra(StreakScheduler.ExtraTargetFriendIds);
        _targetFriendIds = string.IsNullOrWhiteSpace(targetIds)
            ? null
            : targetIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.Ordinal);
        _isCancelRequested = false;
        _readOnly = intent?.GetBooleanExtra(StreakScheduler.ExtraReadOnly, false) ?? false;
        _readOnlyFailures = 0;

        // Start the WebView automation on main thread
        _mainHandler?.Post(StartWebViewAutomation);

        // A restarted service gets no intent and would send for real, so never restart a read-only run.
        return _readOnly ? StartCommandResult.NotSticky : StartCommandResult.Sticky;
    }

    private void StartForegroundServiceImmediate()
    {
        try
        {
            var notification = CreateNotification(L.T("Preparing_to_send_streaks"));

            if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
            {
                // Android 10+ requires specifying the foreground service type
                StartForeground(NotificationId, notification, ForegroundService.TypeDataSync);
            }
            else
            {
                StartForeground(NotificationId, notification);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"StartForeground error: {ex.Message}");
        }
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnDestroy()
    {
        _isCancelRequested = true;
        ResetDirectNavigationState();

        // Safety net: release the run-level mutex if the service is destroyed
        // without CompleteService being called (e.g. system kill while WebView is loading).
        lock (_runLock)
        {
            _isRunning = false;
        }
        ReleaseWakeLock();
        CleanupWebView();
        base.OnDestroy();
    }

    private void AcquireWakeLock()
    {
        var powerManager = (PowerManager?)GetSystemService(PowerService);
        _wakeLock = powerManager?.NewWakeLock(WakeLockFlags.Partial, "TiktokStreakSaver::StreakWakeLock");
        // 30 minute ceiling — generous upper bound for a normal run with a large friend list.
        _wakeLock?.Acquire(30L * 60 * 1000);
    }

    private void ReleaseWakeLock()
    {
        if (_wakeLock?.IsHeld == true)
        {
            _wakeLock.Release();
        }
    }

    private void CreateNotificationChannel()
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
            var notificationManager = (NotificationManager?)GetSystemService(NotificationService);
            if (notificationManager == null) return;

            // Check if channel already exists
            var existingChannel = notificationManager.GetNotificationChannel(ChannelId);
            if (existingChannel != null) return;

            var channel = new NotificationChannel(ChannelId, L.T("Streak_Service"), NotificationImportance.Low)
            {
                Description = L.T("Notification_channel_for_streak_service")
            };
            channel.SetShowBadge(false);

            notificationManager?.CreateNotificationChannel(channel);
        }
    }

    private void CreateStatusNotificationChannel()
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
            var notificationManager = (NotificationManager?)GetSystemService(NotificationService);
            if (notificationManager == null) return;

            if (notificationManager.GetNotificationChannel(StatusChannelId) != null) return;

            var channel = new NotificationChannel(StatusChannelId, L.T("Streak_status"), NotificationImportance.Default)
            {
                Description = L.T("Run_results_and_connection_issues")
            };
            notificationManager.CreateNotificationChannel(channel);
        }
    }

    private Notification CreateNotification(string message)
    {
        var intent = new Intent(this, typeof(MainActivity));
        intent.SetFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop);
        var pendingIntent = PendingIntent.GetActivity(this, 0, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        var builder = new NotificationCompat.Builder(this, ChannelId)
            .SetContentTitle("TikTok Streak Saver")
            .SetContentText(message)
            .SetStyle(new NotificationCompat.BigTextStyle().BigText(message))
            .SetSmallIcon(Resource.Drawable.ic_notification)
            .SetContentIntent(pendingIntent)
            .SetOngoing(true)
            .SetForegroundServiceBehavior(NotificationCompat.ForegroundServiceImmediate)
            .SetCategory(NotificationCompat.CategoryService)
            .SetPriority(NotificationCompat.PriorityLow)
            .SetProgress(0, 0, true);

        return builder.Build()!;
    }

    private void UpdateNotification(string message, int progress = -1, int max = 0)
    {
        var intent = new Intent(this, typeof(MainActivity));
        intent.SetFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop);
        var pendingIntent = PendingIntent.GetActivity(this, 0, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        var builder = new NotificationCompat.Builder(this, ChannelId)
            .SetContentTitle("TikTok Streak Saver")
            .SetContentText(message)
            .SetStyle(new NotificationCompat.BigTextStyle().BigText(message))
            .SetSmallIcon(Resource.Drawable.ic_notification)
            .SetContentIntent(pendingIntent)
            .SetOngoing(true)
            .SetForegroundServiceBehavior(NotificationCompat.ForegroundServiceImmediate)
            .SetCategory(NotificationCompat.CategoryService)
            .SetPriority(NotificationCompat.PriorityLow);

        if (progress >= 0 && max > 0)
            builder!.SetProgress(max, progress, false);
        else
            builder!.SetProgress(0, 0, true);

        var notificationManager = (NotificationManager?)GetSystemService(NotificationService);
        notificationManager?.Notify(NotificationId, builder.Build()!);
    }

    private void CancelDirectTimeout()
    {
        if (_directTimeoutRunnable != null)
        {
            _mainHandler?.RemoveCallbacks(_directTimeoutRunnable);
            _directTimeoutRunnable = null;
        }
    }

    private int AdvanceNavigationToken()
    {
        CancelDirectTimeout();
        _currentNavigationToken++;
        return _currentNavigationToken;
    }

    private void ResetDirectNavigationState()
    {
        AdvanceNavigationToken();
        _directPhase = DirectNavigationPhase.None;
        _useDirectForCurrentTarget = false;
        _wasOnDirectTarget = false;
        _awaitingMessagesForGroup = false;
        _profileScriptInjected = false;
    }

    private void ScheduleDirectTimeout(int token, int delayMs, string errorMessage)
    {
        CancelDirectTimeout();
        var runnable = new Java.Lang.Runnable(() =>
        {
            if (_isCancelRequested || token != _currentNavigationToken || !_isRunning)
                return;

            _directTimeoutRunnable = null;
            HandleDirectTimeout(errorMessage);
        });
        _directTimeoutRunnable = runnable;
        _mainHandler?.PostDelayed(runnable, delayMs);
    }

    private void HandleDirectTimeout(string errorMessage)
    {
        if (!_useDirectForCurrentTarget)
            return;

        var friend = GetCurrentFriend();
        if (friend == null)
            return;

        AppLog("TIMEOUT", $"@{friend.Username}", $"{errorMessage} (phase={_directPhase})");
        OnMessageResult(friend.Username, false, errorMessage);
    }

    private void PostDelayedWithToken(int token, int delayMs, Action action)
    {
        _mainHandler?.PostDelayed(() =>
        {
            if (_isCancelRequested || token != _currentNavigationToken || !_isRunning)
                return;

            action();
        }, delayMs);
    }

    private FriendConfig? GetCurrentFriend()
    {
        if (_friendsToProcess == null || _currentFriendIndex < 0 || _currentFriendIndex >= _friendsToProcess.Count)
            return null;

        return _friendsToProcess[_currentFriendIndex];
    }

    private bool ShouldUseDirectForFriend(FriendConfig friend) =>
        DirectMessagePolicy.CanUseDirectNavigation(directModeEnabled: true, friend.IsGroup, friend.Username);

    private string _currentMessageText = string.Empty;

    private string GetNextMessageText() => _currentMessageText = PickMessageText();

    private string PickMessageText()
    {
        if (_shuffledNormalMessages != null && _shuffledNormalMessages.Count > 0)
        {
            var message = _shuffledNormalMessages[_normalMessageIndex % _shuffledNormalMessages.Count];
            _normalMessageIndex++;
            // Reshuffle when pool is exhausted so the same per-run sequence is not repeated.
            if (_normalMessageIndex >= _shuffledNormalMessages.Count)
            {
                ShuffleList(_shuffledNormalMessages);
                _normalMessageIndex = 0;
            }
            return message;
        }

        return _settingsService?.GetMessageText() ?? SettingsService.DefaultMessage;
    }

    private void StartDirectNavigationForCurrentFriend()
    {
        if (_isCancelRequested || !_isRunning)
            return;

        var friend = GetCurrentFriend();
        if (friend == null)
            return;

        if (!DirectMessagePolicy.TryNormalizeUsername(friend.Username, out var normalized, out _))
        {
            OnMessageResult(friend.Username, false, "Invalid username");
            return;
        }

        _useDirectForCurrentTarget = true;
        _wasOnDirectTarget = true;
        _awaitingMessagesForGroup = false;
        _profileScriptInjected = false;
        _directPhase = DirectNavigationPhase.LoadingProfile;
        _allowSendRetries = true;

        int token = AdvanceNavigationToken();
        var profileUrl = DirectMessagePolicy.BuildDirectProfileUrl(normalized);

        UpdateNotification($"{_currentFriendIndex + 1}/{_friendsToProcess?.Count ?? 1} \u2014 Processing: @{normalized}",
            _currentFriendIndex, _friendsToProcess?.Count ?? 1);
        AppLog("DIRECT", $"@{normalized}", $"Loading profile URL: {profileUrl}");

        ScheduleDirectTimeout(token, ProfilePageLoadTimeoutMs, DirectMessagePolicy.ErrorProfileLoadTimeout);
        _webView?.LoadUrl(profileUrl);
    }

    private async void StartWebViewAutomation()
    {
        try
        {
            _automationStarted = false;
            _failureAttemptsForCurrentFriend = 0;
            _disabledUsernames.Clear();
            ResetDirectNavigationState();

            _currentFriendIndex = 0;
            var isTargetedRetry = _targetFriendIds is { Count: > 0 };
            _runResult = new StreakRunResult { IsTargetedRetry = isTargetedRetry };
            _noReplyIds.Clear();
            _cooldownSkippedCount = 0;
            ClearLogs();

            _friendsToProcess = new List<FriendConfig>();
            var allEnabled = _settingsService?.GetEnabledFriends() ?? new List<FriendConfig>();
            if (isTargetedRetry)
            {
                allEnabled = allEnabled
                    .Where(friend => _targetFriendIds!.Contains(friend.Id))
                    .ToList();
                AppLog("SYSTEM", "-", $"Targeted retry requested for {_targetFriendIds!.Count} IDs; {allEnabled.Count} enabled targets matched");
            }
            var today = DateTime.Now.Date;

            if (_readOnly)
                allEnabled = allEnabled.Where(friend => !friend.IsGroup).ToList();

            foreach (var friend in allEnabled)
            {
                if (!_readOnly && !isTargetedRetry &&
                    friend.LastMessageSent.HasValue &&
                    friend.LastMessageSent.Value.Date == today)
                {
                    _cooldownSkippedCount++;
                    AppLog("SKIP", $"@{friend.Username}",
                        $"Already messaged today at {friend.LastMessageSent.Value:HH:mm}");
                }
                else
                {
                    _friendsToProcess.Add(friend);
                }
            }

            ApplyChatPriority(_friendsToProcess);

            // Initialize randomized message pool if user opted in.
            if (_settingsService?.GetRandomizeNormalMessages() == true)
            {
                _shuffledNormalMessages = new List<string>(SettingsService.BuiltInStreakMessages);
                ShuffleList(_shuffledNormalMessages);
                _normalMessageIndex = 0;
                AppLog("SYSTEM", "-", $"Randomized messages enabled: {_shuffledNormalMessages.Count} variants loaded");
            }
            else
            {
                _shuffledNormalMessages = null;
            }

            AppLog("SYSTEM", "-",
                $"Starting automation: {_friendsToProcess.Count} to process, {_cooldownSkippedCount} skipped (already sent today)");

            if (_friendsToProcess.Count == 0)
            {
                var msg = _cooldownSkippedCount > 0
                    ? $"All {_cooldownSkippedCount} friends already messaged today"
                    : isTargetedRetry
                        ? "No matching enabled retry targets"
                    : "No friends configured";
                CompleteService(_cooldownSkippedCount > 0, msg);
                return;
            }

            if (!NetworkConnectivity.HasWifiOrCellularInternet(this))
            {
                CompleteSkippedNoNetwork();
                return;
            }

            UpdateNotification(L.T("Preparing_automation"));

            using var resourceStream = await FileSystem.OpenAppPackageFileAsync("tiktok_automation.js");
            using var reader = new StreamReader(resourceStream);
            this._baseScript = await reader.ReadToEndAsync();
            this._baseScript = string.Join("\n", this._baseScript.Split('\n').Where(line => !line.TrimStart().StartsWith("//")));
            this._baseScript = System.Text.RegularExpressions.Regex.Replace(this._baseScript, @"\s+", " ").Trim();

            // Reuse the UA captured at login time so cookies stay valid; fall back to a modern Chrome desktop UA.
            var sessionService = new SessionService();
            var loginUa = sessionService.GetLoginUserAgent()
                ?? "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

            var firstTargetDirect = ShouldUseDirectForFriend(_friendsToProcess[0]);

            // WebView must be created on a thread with a Looper. Some OEM builds
            // (HyperOS) crash or refuse navigation when it is constructed off the UI thread.
            _mainHandler!.Post(() =>
            {
                try
                {
                    if (_isCancelRequested || !_isRunning)
                        return;

                    _webView = new WebView(this);
                    _webView.ResumeTimers();
                    _webView.Settings.JavaScriptEnabled = true;
                    _webView.Settings.DomStorageEnabled = true;
                    _webView.Settings.DatabaseEnabled = true;
                    _webView.Settings.CacheMode = CacheModes.Normal;
                    _webView.Settings.UserAgentString = loginUa;

                    _webView.Settings.SetSupportZoom(false);
                    _webView.Settings.BuiltInZoomControls = false;
                    _webView.Settings.UseWideViewPort = false;
                    _webView.Settings.LoadWithOverviewMode = false;
                    _webView.SetInitialScale(100);

                    // Layout() takes physical pixels. Scale the 1920×1080 CSS viewport by
                    // density so TikTok's virtualized inbox still has a full desktop size.
                    var dm = Resources?.DisplayMetrics;
                    float density = dm?.Density ?? 2.0f;
                    int widthPx = (int)(1920 * density);
                    int heightPx = (int)(1080 * density);
                    _webView.Layout(0, 0, widthPx, heightPx);

                    var cookieManager = CookieManager.Instance;
                    cookieManager?.SetAcceptCookie(true);
                    cookieManager?.SetAcceptThirdPartyCookies(_webView, true);
                    cookieManager?.Flush();

                    _webView.SetWebViewClient(new StreakWebViewClient(this));
                    _webView.AddJavascriptInterface(new StreakJsInterface(this), "StreakApp");

                    if (firstTargetDirect)
                    {
                        StartDirectNavigationForCurrentFriend();
                    }
                    else
                    {
                        int initialToken = AdvanceNavigationToken();
                        _webView.LoadUrl("https://www.tiktok.com/messages?lang=en");

                        PostDelayedWithToken(initialToken, 5000, () =>
                        {
                            if (_useDirectForCurrentTarget)
                                return;

                            if (!(_webView?.Url ?? "").Contains("tiktok.com/messages"))
                            {
                                _webView?.LoadUrl("https://www.tiktok.com/messages?lang=en");
                                PostDelayedWithToken(initialToken, 5000, () =>
                                {
                                    if (_useDirectForCurrentTarget)
                                        return;

                                    if (!(_webView?.Url ?? "").Contains("tiktok.com/messages"))
                                    {
                                        CompleteService(false, "Could not navigate to tiktok.com/messages");
                                    }
                                });
                            }
                        });
                    }
                }
                catch (Exception ex)
                {
                    CompleteService(false, $"Error initializing WebView on MainThread: {ex.Message}");
                }
            });
        }
        catch (Exception ex)
        {
            CompleteService(false, $"Error starting WebView: {ex.Message}");
        }
    }

    private void CleanupWebView()
    {
        _mainHandler?.Post(() =>
        {
            _webView?.StopLoading();
            _webView?.Destroy();
            _webView = null;
        });
    }

    internal void OnVisitedHistoryUpdated(string url)
    {
        if (_isCancelRequested || !_isRunning)
            return;

        if (_useDirectForCurrentTarget && _directPhase == DirectNavigationPhase.AwaitingChat)
        {
            TryTransitionAwaitingChatToSending(url, "DoUpdateVisitedHistory");
        }
    }

    private void TryTransitionAwaitingChatToSending(string url, string source)
    {
        if (_isCancelRequested || !_isRunning || !_useDirectForCurrentTarget)
            return;

        if (_directPhase != DirectNavigationPhase.AwaitingChat)
            return;

        if (!DirectMessagePolicy.IsMessagesUrl(url))
            return;

        var friend = GetCurrentFriend();
        if (friend == null)
            return;

        int token = AdvanceNavigationToken();
        _directPhase = DirectNavigationPhase.SendingInChat;
        AppLog("DIRECT", $"@{friend.Username}", $"Messages page reached via {source}: {url}");
        UpdateNotification($"{_currentFriendIndex + 1}/{_friendsToProcess?.Count ?? 1} \u2014 Opening chat: @{friend.Username}",
            _currentFriendIndex, _friendsToProcess?.Count ?? 1);

        PostDelayedWithToken(token, ChatSpaSettleDelayMs, () =>
        {
            if (_directPhase != DirectNavigationPhase.SendingInChat)
                return;

            var current = GetCurrentFriend();
            if (current == null)
                return;

            var message = GetNextMessageText();
            _allowSendRetries = true;
            ScheduleDirectTimeout(token, ChatJsTimeoutMs, DirectMessagePolicy.ErrorDirectChatTimeout);
            var js = GetFriendMessageScript(current.Username, message, false, true, "chat");
            AppLog("DIRECT", $"@{current.Username}", "Injecting direct chat verification & send script");
            _webView?.EvaluateJavascript(js, null);
        });
    }

    internal void OnDirectStatus(string username, string status, string detail)
    {
        if (_isCancelRequested || !_isRunning || !_useDirectForCurrentTarget)
            return;

        if (_directPhase != DirectNavigationPhase.LoadingProfile)
            return;

        var friend = GetCurrentFriend();
        if (friend == null)
            return;

        if (!DirectMessagePolicy.IsSameTarget(friend.Username, username))
        {
            AppLog("WARN", $"@{username}", $"Ignoring onDirectStatus for unexpected target (expected @{friend.Username})");
            return;
        }

        if (string.Equals(status, "opening_chat", StringComparison.OrdinalIgnoreCase))
        {
            int token = AdvanceNavigationToken();
            _directPhase = DirectNavigationPhase.AwaitingChat;
            AppLog("DIRECT", $"@{friend.Username}", "Profile Message button triggered — awaiting chat navigation");
            ScheduleDirectTimeout(token, ChatPageLoadTimeoutMs, DirectMessagePolicy.ErrorDirectChatTimeout);
        }
    }

    private static bool IsLoginUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            return false;

        if (!uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) &&
            !uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var path = uri.AbsolutePath;
        return path.Equals("/login", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("/login/", StringComparison.OrdinalIgnoreCase);
    }

    internal void OnPageLoaded(string url)
    {
        if (_isCancelRequested || !_isRunning)
            return;

        if (IsLoginUrl(url))
        {
            AppLog("NAVIGATION", "-", "TikTok login required");
            AdvanceNavigationToken();
            // User needs to login
            CompleteService(false, "TikTok login required. Please login via the app first.");
            return;
        }

        if (_useDirectForCurrentTarget)
        {
            var friend = GetCurrentFriend();
            if (friend == null)
                return;

            if (_directPhase == DirectNavigationPhase.LoadingProfile)
            {
                if (!_profileScriptInjected && DirectMessagePolicy.IsProfileUrlForUser(url, friend.Username))
                {
                    _profileScriptInjected = true;
                    int token = AdvanceNavigationToken();
                    AppLog("DIRECT", $"@{friend.Username}", $"Profile page loaded: {url}");

                    PostDelayedWithToken(token, 1000, () =>
                    {
                        if (_directPhase != DirectNavigationPhase.LoadingProfile)
                            return;

                        var current = GetCurrentFriend();
                        if (current == null)
                            return;

                        ScheduleDirectTimeout(token, ProfileJsTimeoutMs, DirectMessagePolicy.ErrorProfileLoadTimeout);
                        var js = GetFriendMessageScript(current.Username, string.Empty, false, true, "profile");
                        AppLog("DIRECT", $"@{current.Username}", "Injecting profile Message-button script");
                        _webView?.EvaluateJavascript(js, null);
                    });
                }
                return;
            }

            if (_directPhase == DirectNavigationPhase.AwaitingChat)
            {
                TryTransitionAwaitingChatToSending(url, "OnPageFinished");
            }
            return;
        }

        if (_awaitingMessagesForGroup && DirectMessagePolicy.IsMessagesUrl(url))
        {
            _awaitingMessagesForGroup = false;
            _automationStarted = true;
            int token = AdvanceNavigationToken();
            UpdateNotification(L.T("Connecting_to_TikTok"));
            AppLog("NAVIGATION", "-", "Messages page ready for group chat");
            PostDelayedWithToken(token, ChatSpaSettleDelayMs, SendCurrentFriendMessage);
            return;
        }

        // Check if we're on the messages page
        if (url.Contains("tiktok.com/messages"))
        {
            // Guard: only start the automation chain once (first page load).
            // Subsequent friends reuse the same SPA session — inject script only (no full reload).
            if (_automationStarted) return;
            _automationStarted = true;

            UpdateNotification(L.T("Connecting_to_TikTok"));
            AppLog("NAVIGATION", "-", "Messages page ready");
            int token = _currentNavigationToken;
            // Wait a bit for the page to fully render, then start automation
            PostDelayedWithToken(token, 3000, ProcessNextFriend);
        }
    }

    private void ProcessNextFriend()
    {
        if (_isCancelRequested) return;

        // When "Skip Unreachable Users" is OFF, abort the entire run on any per-user failure
        bool skipUnreachable = _settingsService?.GetSkipUnreachableUsers() ?? false;
        if (!skipUnreachable && _runResult is not null && _runResult.Failed)
        {
            CompleteService(false, $"Run stopped: {_runResult.ErrorMessage ?? _runResult.FriendsErrorMessage}");
            return;
        }

        if (_friendsToProcess == null || _currentFriendIndex >= _friendsToProcess.Count)
        {
            // All friends processed — mark success only if every friend succeeded
            var allSucceeded = _runResult?.FriendResults.All(r => r.Success) ?? false;
            var completionMessage = allSucceeded
                ? "All messages sent successfully"
                : $"{_runResult?.FriendResults.Count(r => r.Success) ?? 0} of {_runResult?.FriendResults.Count ?? 0} sent";
            CompleteService(allSucceeded, completionMessage);
            return;
        }

        var friend = _friendsToProcess[_currentFriendIndex];

        if (ShouldUseDirectForFriend(friend))
        {
            AppLog("PROCESS", $"@{friend.Username}", "Starting direct profile messaging");
            StartDirectNavigationForCurrentFriend();
            return;
        }

        if (!friend.IsGroup)
        {
            // Never fall back to /messages inbox scanning for invalid DM usernames:
            // that risks matching the wrong chat or triggering auto-disable on typos.
            const string invalidUsernameError = "Invalid username";
            friend.FailureCount++;
            friend.ConsecutiveFailures++;
            _settingsService?.UpdateFriend(friend);
            _runResult?.FriendResults.Add(new FriendMessageResult
            {
                FriendId = friend.Id,
                Username = friend.Username,
                Success = false,
                ErrorMessage = invalidUsernameError
            });
            AppLog("FAIL", $"@{friend.Username}", "Invalid username — skipping without inbox fallback or auto-disable");
            _failureAttemptsForCurrentFriend = 0;
            _currentFriendIndex++;
            PostDelayedWithToken(AdvanceNavigationToken(), 1000, ProcessNextFriend);
            return;
        }

        if (_wasOnDirectTarget || _useDirectForCurrentTarget)
        {
            _wasOnDirectTarget = false;
            _useDirectForCurrentTarget = false;
            _directPhase = DirectNavigationPhase.None;
            _profileScriptInjected = false;
            _awaitingMessagesForGroup = true;

            var logTargetGroup = friend.IsGroup ? $"Group: {friend.DisplayName}" : $"@{friend.Username}";
            AppLog("PROCESS", logTargetGroup, "Returning to /messages for inbox-based messaging");
            UpdateNotification($"{_currentFriendIndex + 1}/{_friendsToProcess.Count} \u2014 Processing: {logTargetGroup}",
                _currentFriendIndex, _friendsToProcess.Count);

            int token = AdvanceNavigationToken();
            const string messagesUrl = "https://www.tiktok.com/messages?lang=en";
            _webView?.LoadUrl(messagesUrl);

            PostDelayedWithToken(token, 5000, () =>
            {
                if (_awaitingMessagesForGroup && !DirectMessagePolicy.IsMessagesUrl(_webView?.Url))
                {
                    AppLog("NAVIGATION", "-", "Retrying /messages navigation for group chat");
                    _webView?.LoadUrl(messagesUrl);
                    PostDelayedWithToken(token, 5000, () =>
                    {
                        if (_awaitingMessagesForGroup && !DirectMessagePolicy.IsMessagesUrl(_webView?.Url))
                        {
                            CompleteService(false, "Could not navigate to tiktok.com/messages");
                        }
                    });
                }
            });
            return;
        }

        var logTarget = friend.IsGroup ? $"Group: {friend.DisplayName}" : $"@{friend.Username}";
        AppLog("PROCESS", logTarget, "Starting regular messaging");

        SendCurrentFriendMessage();
    }

    private void SendCurrentFriendMessage()
    {
        if (_isCancelRequested) return;

        var friend = _friendsToProcess![_currentFriendIndex];
        var message = GetNextMessageText();

        var displayLabel = friend.IsGroup ? friend.DisplayName : $"@{friend.Username}";
        UpdateNotification($"{_currentFriendIndex + 1}/{_friendsToProcess.Count} \u2014 Processing: {displayLabel}",
            _currentFriendIndex, _friendsToProcess.Count);

        // For groups TikTok has no @handle, so we match the chat header by display name instead.
        var target = friend.IsGroup ? friend.DisplayName : friend.Username;
        if (string.IsNullOrWhiteSpace(target))
        {
            var error = friend.IsGroup ? "Group name is empty" : "Username is empty";
            friend.FailureCount++;
            friend.ConsecutiveFailures++;
            _settingsService?.UpdateFriend(friend);
            _runResult?.FriendResults.Add(new FriendMessageResult
            {
                FriendId = friend.Id,
                Username = target,
                Success = false,
                ErrorMessage = error
            });
            AppLog("FAIL", "-", error);
            _currentFriendIndex++;
            int nextToken = AdvanceNavigationToken();
            PostDelayedWithToken(nextToken, 1000, ProcessNextFriend);
            return;
        }

        _allowSendRetries = true;
        var js = GetFriendMessageScript(target, message, friend.IsGroup);
        _webView?.EvaluateJavascript(js, null);
    }

    private void ShuffleList<T>(List<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = _rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private void ApplyChatPriority(List<FriendConfig> friends)
    {
        var priority = _settingsService?.GetChatPriority() ?? SettingsService.ChatPriorityMixed;
        if (priority == SettingsService.ChatPriorityMixed)
            return;

        bool groupsFirst = priority == SettingsService.ChatPriorityGroupsFirst;
        var ordered = friends
            .Select((friend, index) => new { friend, index })
            .OrderBy(item => item.friend.IsGroup == groupsFirst ? 0 : 1)
            .ThenBy(item => item.index)
            .Select(item => item.friend)
            .ToList();
        friends.Clear();
        friends.AddRange(ordered);
        AppLog("SYSTEM", "-", $"Chat priority applied: {priority}");
    }

    private string GetFriendMessageScript(string target, string message, bool isGroup, bool directMode = false, string directPhase = "")
    {
        // Escape special characters for JavaScript string literals and substitute in a single pass
        // so values (e.g. a group name containing "[Message]") are never rescanned as placeholders.
        var escapedTarget = DirectMessagePolicy.EscapeJsString(target);
        var escapedMessage = DirectMessagePolicy.EscapeJsString(message);
        var escapedPhase = DirectMessagePolicy.EscapeJsString(directPhase);
        var directModeLiteral = directMode ? "true" : "false";
        var isGroupLiteral = isGroup ? "true" : "false";

        return ScriptPlaceholderRegex.Replace(this._baseScript, match => match.Groups[1].Value switch
        {
            "DirectMode" => directModeLiteral,
            "DirectPhase" => escapedPhase,
            "IsGroup" => isGroupLiteral,
            "ReadOnly" => _readOnly ? "true" : "false",
            "UserName" => escapedTarget,
            "Message" => escapedMessage,
            _ => match.Value
        });
    }

    internal void OnMessageResult(string username, bool success, string error)
    {
        if (_isCancelRequested) return;
        if (_friendsToProcess == null || _settingsService == null) return;

        if (_readOnly)
        {
            // Nothing was sent, so no counters, retries or history: just move on.
            AppLog("SYSTEM", $"@{username}", success ? "Streak data refreshed" : $"Could not refresh: {error}");
            if (!success) _readOnlyFailures++;
            _useDirectForCurrentTarget = false;
            _currentFriendIndex++;
            PostDelayedWithToken(AdvanceNavigationToken(), 1000, ProcessNextFriend);
            return;
        }

        // The JS callback reports the target it was given: a username for DMs, or the
        // display name for groups (groups have no @handle on TikTok).
        FriendConfig? friend;
        if (_useDirectForCurrentTarget)
        {
            var current = GetCurrentFriend();
            friend = current != null && !current.IsGroup &&
                (current.Username.Equals(username, StringComparison.OrdinalIgnoreCase) ||
                 DirectMessagePolicy.IsSameTarget(current.Username, username))
                ? current
                : null;
        }
        else
        {
            friend = _friendsToProcess.FirstOrDefault(f =>
                (f.IsGroup && f.DisplayName.Equals(username, StringComparison.OrdinalIgnoreCase)) ||
                (!f.IsGroup && f.Username.Equals(username, StringComparison.OrdinalIgnoreCase)));
        }

        if (friend == null)
        {
            if (_useDirectForCurrentTarget)
            {
                const string mismatchError = "Max retries exceeded for unmatched callback target";
                var currentFriend = GetCurrentFriend();
                if (currentFriend == null) return;

                _failureAttemptsForCurrentFriend++;
                int token = AdvanceNavigationToken();
                _directPhase = DirectNavigationPhase.None;

                if (_allowSendRetries && DirectMessagePolicy.ShouldRetryDirectAttempt(_failureAttemptsForCurrentFriend, mismatchError))
                {
                    AppLog("WARN", $"@{username}",
                        "Direct target from JS callback did not match current target. Reloading profile to retry...");
                    PostDelayedWithToken(token, 3000, StartDirectNavigationForCurrentFriend);
                }
                else
                {
                    currentFriend.FailureCount++;
                    currentFriend.ConsecutiveFailures++;
                    _settingsService.UpdateFriend(currentFriend);
                    _runResult?.FriendResults.Add(new FriendMessageResult
                    {
                        FriendId = currentFriend.Id,
                        Username = currentFriend.Username,
                        Success = false,
                        ErrorMessage = mismatchError
                    });
                    AppLog("FAIL", $"@{username}", mismatchError);
                    _failureAttemptsForCurrentFriend = 0;
                    _useDirectForCurrentTarget = false;
                    _currentFriendIndex++;
                    PostDelayedWithToken(token, 3000, ProcessNextFriend);
                }
                return;
            }

            // Target reported by JS doesn't match any friend/group in the list. This can happen
            // when TikTok returns a different casing/format. Retry the current friend
            // a few times rather than silently advancing past it.
            AppLog("WARN", $"@{username}",
                "Target from JS callback did not match any entry in the list. Retrying current friend...");
            _failureAttemptsForCurrentFriend++;
            if (_failureAttemptsForCurrentFriend < MaxSendAttemptsPerFriend)
            {
                _mainHandler?.PostDelayed(SendCurrentFriendMessage, 3000);
            }
            else
            {
                var currentFriend = _friendsToProcess[_currentFriendIndex];
                const string mismatchError = "Max retries exceeded for unmatched callback target";
                currentFriend.FailureCount++;
                currentFriend.ConsecutiveFailures++;
                _settingsService.UpdateFriend(currentFriend);
                _runResult?.FriendResults.Add(new FriendMessageResult
                {
                    FriendId = currentFriend.Id,
                    Username = currentFriend.IsGroup ? currentFriend.DisplayName : currentFriend.Username,
                    Success = false,
                    ErrorMessage = mismatchError
                });
                AppLog("FAIL", $"@{username}", mismatchError);
                _failureAttemptsForCurrentFriend = 0;
                _currentFriendIndex++;
                _mainHandler?.PostDelayed(ProcessNextFriend, 3000);
            }
            return;
        }

        var isDirectTarget = _useDirectForCurrentTarget;
        if (isDirectTarget)
        {
            AdvanceNavigationToken();
            _directPhase = DirectNavigationPhase.None;
        }

        var label = friend.IsGroup ? $"Group: {friend.DisplayName}" : $"@{friend.Username}";
        if (!success)
        {
            _failureAttemptsForCurrentFriend++;
            if (isDirectTarget)
            {
                if (_allowSendRetries && DirectMessagePolicy.ShouldRetryDirectAttempt(_failureAttemptsForCurrentFriend, error))
                {
                    int retryToken = AdvanceNavigationToken();
                    AppLog("RETRY", label,
                        $"Direct attempt {_failureAttemptsForCurrentFriend}/{DirectMessagePolicy.MaxDirectAttempts}: {error}");
                    PostDelayedWithToken(retryToken, 3000, StartDirectNavigationForCurrentFriend);
                    return;
                }

                friend.FailureCount++;
                friend.ConsecutiveFailures++;
                AppLog("FAIL", label, error);
                // Direct-mode errors never auto-disable saved friends.
                _settingsService.UpdateFriend(friend);

                _runResult?.FriendResults.Add(new FriendMessageResult
                {
                    FriendId = friend.Id,
                    Username = friend.Username,
                    Success = false,
                    ErrorMessage = error
                });

                _failureAttemptsForCurrentFriend = 0;
                _useDirectForCurrentTarget = false;
                _currentFriendIndex++;
                UpdateNotification(L.F("S_0_1_Failed_2", _currentFriendIndex, _friendsToProcess.Count, label), _currentFriendIndex, _friendsToProcess.Count);
                int nextToken = AdvanceNavigationToken();
                PostDelayedWithToken(nextToken, 3000, ProcessNextFriend);
                return;
            }

            if (_allowSendRetries && _failureAttemptsForCurrentFriend < MaxSendAttemptsPerFriend)
            {
                AppLog("RETRY", label,
                    $"Attempt {_failureAttemptsForCurrentFriend}/{MaxSendAttemptsPerFriend}: {error}");
                _mainHandler?.PostDelayed(SendCurrentFriendMessage, 3000);
                return;
            }

            friend.FailureCount++;
            friend.ConsecutiveFailures++;
            AppLog("FAIL", label, error);

            bool skipUnreachable = _settingsService.GetSkipUnreachableUsers();
            if (skipUnreachable && error == UserNotFoundError && friend.FailureCount >= 3)
            {
                friend.IsEnabled = false;
                _disabledUsernames.Add(label);
                AppLog("DISABLED", label, "Auto-disabled — not found in chat list after 3 failed runs");
            }
            _settingsService.UpdateFriend(friend);

            _runResult?.FriendResults.Add(new FriendMessageResult
            {
                FriendId = friend.Id,
                Username = username,
                Success = false,
                ErrorMessage = error
            });

            _failureAttemptsForCurrentFriend = 0;
            _currentFriendIndex++;
            UpdateNotification(L.F("S_0_1_Failed_2", _currentFriendIndex, _friendsToProcess.Count, label), _currentFriendIndex, _friendsToProcess.Count);
            _mainHandler?.PostDelayed(ProcessNextFriend, 3000);
            return;
        }

        friend.SuccessCount++;
        friend.ConsecutiveFailures = 0;
        friend.StreakDays = StreakInsights.NextStreakDays(friend.LastMessageSent, friend.StreakDays, DateTime.Now);
        friend.LastMessageSent = DateTime.Now;
        AppLog("SUCCESS", label, "Message sent");

        _settingsService.UpdateFriend(friend);

        _runResult?.FriendResults.Add(new FriendMessageResult
        {
            FriendId = friend.Id,
            Username = friend.IsGroup ? username : friend.Username,
            Message = _currentMessageText,
            Success = true,
            ErrorMessage = null
        });

        AdvanceToNextFriend(friend.IsGroup ? username : friend.Username);
    }

    private readonly HashSet<string> _noReplyIds = new();

    private bool IsMatchingDirectFriend(string username, out FriendConfig? friend)
    {
        var current = GetCurrentFriend();
        if (current != null && current.IsGroup)
        {
            friend = null;
            return false;
        }

        friend = _friendsToProcess?.FirstOrDefault(f =>
            !f.IsGroup && DirectMessagePolicy.IsSameTarget(f.Username, username));
        return friend != null;
    }

    internal void OnCurrentUser(string username, string avatarUrl)
    {
        if (!DirectMessagePolicy.TryNormalizeUsername(username, out var normalized, out _))
            return;

        var sessionService = new SessionService();
        sessionService.SetTikTokUsername(normalized);
        SessionState.NotifyChanged();
        if (!string.IsNullOrWhiteSpace(avatarUrl) && StreakInsights.IsTikTokImageUrl(avatarUrl))
        {
            _ = Task.Run(async () =>
            {
                var savedPath = await AvatarStore.SaveSelfAsync(avatarUrl);
                if (savedPath != null)
                {
                    sessionService.SetTikTokAvatarPath(savedPath);
                    SessionState.NotifyChanged();
                }
            });
        }
    }

    internal void OnFriendAvatar(string username, string url)
    {
        if (IsMatchingDirectFriend(username, out var friend) && friend != null)
            _ = AvatarStore.SaveAsync(friend.Id, url);
    }

    internal void OnStreakNotices(string username, string noticesJson)
    {
        if (!IsMatchingDirectFriend(username, out var friend) || friend == null)
        {
            AppLog("WARN", $"@{username}", "Streak notices ignored (not a matching direct friend)");
            return;
        }

        var flame = StreakFlame.Parse(noticesJson);
        if (flame == null)
        {
            AppLog("WARN", $"@{username}", "Streak notices could not be used");
            return;
        }

        friend.Flame = StreakFlame.Merge(friend.Flame, flame);
        _settingsService?.UpdateFriend(friend);
    }

    internal void OnReplyStatus(string username, bool replied)
    {
        if (!IsMatchingDirectFriend(username, out var friend) || friend == null)
            return;

        friend.FriendRepliedSinceLast = replied;
        if (replied) _noReplyIds.Remove(friend.Id);
        else _noReplyIds.Add(friend.Id);
        _settingsService?.UpdateFriend(friend);
    }

    private void NotifyStreakRisks(NotificationManager? manager, IReadOnlyList<FriendMessageResult> failed)
    {
        var failedIds = failed.Select(r => r.FriendId).ToHashSet();
        var friends = _friendsToProcess?.Where(f => !f.IsGroup).ToList() ?? new List<FriendConfig>();
        for (int i = 0; i < friends.Count; i++)
        {
            var friend = friends[i];
            var name = string.IsNullOrWhiteSpace(friend.DisplayName) ? friend.Username : friend.DisplayName;
            if (failedIds.Contains(friend.Id))
                manager?.Notify(2000 + i, BuildChatReminder(2000 + i, friend.Username,
                    L.F("Send_failed_0", name), L.T("Send_failed_body")));
            else if (_noReplyIds.Contains(friend.Id))
                manager?.Notify(3000 + i, BuildChatReminder(3000 + i, friend.Username,
                    L.F("No_reply_0", name), L.T("No_reply_body")));
        }
    }

    private Notification BuildChatReminder(int requestCode, string username, string title, string text)
    {
        var open = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(StreakInsights.ProfileUrl(username)));
        open.AddFlags(ActivityFlags.NewTask);
        var pending = PendingIntent.GetActivity(this, requestCode, open,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        return new NotificationCompat.Builder(this, StatusChannelId)
            .SetContentTitle(title)
            .SetContentText(text)
            .SetStyle(new NotificationCompat.BigTextStyle().BigText(text))
            .SetSmallIcon(Resource.Drawable.ic_notification)
            .SetContentIntent(pending)
            .SetAutoCancel(true)
            .Build()!;
    }

    private void AdvanceToNextFriend(string username)
    {
        var prevFriend = _friendsToProcess != null && _currentFriendIndex < _friendsToProcess.Count
            ? _friendsToProcess[_currentFriendIndex] : null;
        var sentLabel = prevFriend?.IsGroup == true ? prevFriend.DisplayName : $"@{username}";

        _directPhase = DirectNavigationPhase.None;
        _useDirectForCurrentTarget = false;
        _currentFriendIndex++;
        _failureAttemptsForCurrentFriend = 0;
        var completedCount = _currentFriendIndex;
        var totalCount = _friendsToProcess?.Count ?? 0;
        var resultText = L.F("S_0_1_Sent_to_2", completedCount, totalCount, sentLabel);
        UpdateNotification(resultText, completedCount, totalCount);

        int token = AdvanceNavigationToken();
        if (_currentFriendIndex < totalCount)
        {
            var nextFriend = _friendsToProcess![_currentFriendIndex];
            if (ShouldUseDirectForFriend(nextFriend))
                AppLog("NAVIGATION", "-", "Next friend — navigating directly to profile");
            else if (_wasOnDirectTarget)
                AppLog("NAVIGATION", "-", "Next target — returning to /messages for group/inbox");
            else
                AppLog("NAVIGATION", "-", "Next friend — injecting without reloading /messages");
            PostDelayedWithToken(token, 3000, ProcessNextFriend);
        }
        else
            PostDelayedWithToken(token, 1000, ProcessNextFriend);
    }

    private PendingIntent CreateMainActivityPendingIntent()
    {
        var intent = new Intent(this, typeof(MainActivity));
        intent.SetFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop);
        return PendingIntent.GetActivity(this, 1, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    private void CompleteSkippedNoNetwork()
    {
        if (_readOnly)
        {
            CompleteService(false, "No network");
            return;
        }

        try
        {
            ResetDirectNavigationState();

            if (_runResult != null && _settingsService != null)
            {
                _runResult.Success = false;
                _runResult.ErrorMessage = "Skipped: no Wi‑Fi or mobile data";
                _settingsService.AddRunResult(_runResult);
            }

            string title;
            string body;
            var attempt = StreakScheduler.TryScheduleRetryOrGiveUp(this, SettingsService.FailureReasonNoNetwork);
            var max = SettingsService.MaxRetriesPerDay;

            if (attempt > 0)
            {
                title = L.T("TikTok_Streak_Saver_offline");
                body = L.F("No_Wi_Fi_or_mobile", attempt, max);
                UpdateNotification(L.F("No_Wi_Fi_or_mobile_2", attempt, max));
            }
            else
            {
                title = L.T("TikTok_Streak_Saver_gave_up");
                body = L.F("No_Wi_Fi_or_mobile_3", max);
                UpdateNotification(L.F("No_Wi_Fi_or_mobile_4", max));
            }

            var finalNotification = new NotificationCompat.Builder(this, StatusChannelId)
                .SetContentTitle(title)
                .SetContentText(body)
                .SetStyle(new NotificationCompat.BigTextStyle().BigText(body))
                .SetSmallIcon(Resource.Drawable.ic_notification)
                .SetContentIntent(CreateMainActivityPendingIntent())
                .SetAutoCancel(true)
                .SetPriority(NotificationCompat.PriorityDefault)
                .Build()!;

            var notificationManager = (NotificationManager?)GetSystemService(NotificationService);
            notificationManager?.Notify(NotificationId + 1, finalNotification);
        }
        finally
        {
            ResetDirectNavigationState();
            lock (_runLock)
            {
                _isRunning = false;
            }

            CleanupWebView();
            StopForeground(StopForegroundFlags.Remove);
            StopSelf();
        }
    }

    private void CompleteService(bool success, string message)
    {
        try
        {
            ResetDirectNavigationState();

            if (_readOnly)
            {
                // Nothing was sent: no history, last-run time, warnings or rescheduling.
                NotificationManager.FromContext(this)?.Notify(1002, new NotificationCompat.Builder(this, StatusChannelId)
                    .SetContentTitle("TikTok Streak Saver")
                    .SetContentText(L.T(success && _readOnlyFailures == 0 ? "Flames_updated" : "Flames_not_updated"))
                    .SetSmallIcon(Resource.Drawable.ic_notification)
                    .SetContentIntent(CreateMainActivityPendingIntent())
                    .SetAutoCancel(true)
                    .Build());
                return;
            }

            // Update run result
            if (_runResult != null && _settingsService != null)
            {
                _runResult.Success = success;
                _runResult.ErrorMessage = success ? null : message;
                _runResult.Duration = DateTime.Now - _runResult.RunTime;
                _settingsService.AddRunResult(_runResult);
                _settingsService.SetLastRunTime(DateTime.Now);
            }

            // Show completion notification
            var results = _runResult?.FriendResults ?? new List<FriendMessageResult>();
            var successCount = results.Count(r => r.Success);
            var failedResults = results.Where(r => !r.Success).ToList();
            var totalAttempted = results.Count;

            var summaryParts = new List<string>();
            if (totalAttempted > 0)
                summaryParts.Add(L.F("S_0_1_sent", successCount, totalAttempted));

            if (failedResults.Count > 0)
            {
                var failedNames = failedResults
                    .Select(GetResultDisplayLabel)
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var visibleNames = string.Join(", ", failedNames.Take(5));
                var remaining = Math.Max(0, failedNames.Count - 5);
                var namesText = string.IsNullOrEmpty(visibleNames)
                    ? string.Empty
                    : $" ({visibleNames}{(remaining > 0 ? L.F("S_0_more", remaining) : string.Empty)})";
                summaryParts.Add(L.F("S_0_failed_1", failedResults.Count, namesText));
            }

            if (_disabledUsernames.Count > 0)
                summaryParts.Add(L.F("S_0_disabled", _disabledUsernames.Count));
            if (_cooldownSkippedCount > 0)
                summaryParts.Add(L.F("S_0_already_sent_today", _cooldownSkippedCount));

            string finalText = summaryParts.Count > 0
                ? L.F("Done_0", string.Join(", ", summaryParts))
                : L.F("Stopped_0", message);

            var finalNotification = new NotificationCompat.Builder(this, StatusChannelId)
                .SetContentTitle("TikTok Streak Saver")
                .SetContentText(finalText)
                .SetStyle(new NotificationCompat.BigTextStyle().BigText(finalText))
                .SetSmallIcon(Resource.Drawable.ic_notification)
                .SetContentIntent(CreateMainActivityPendingIntent())
                .SetAutoCancel(true)
                .SetPriority(NotificationCompat.PriorityDefault)
                .Build()!;

            var notificationManager = (NotificationManager?)GetSystemService(NotificationService);
            notificationManager?.Notify(NotificationId + 1, finalNotification);
            NotifyStreakRisks(notificationManager, failedResults);

            // Re-arm the scheduler if scheduling is enabled (skip for ad-hoc direct runs). Either:
            //   - everything succeeded → normal next-run slot, retry counter reset
            //   - anything failed → 1-hour retry (up to MaxRetriesPerDay), then normal slot
            if (_settingsService?.IsScheduled() == true)
            {
                bool allSucceeded = success
                    && (_runResult?.FriendResults.Count == 0
                        || _runResult.FriendResults.All(r => r.Success));

                if (allSucceeded)
                {
                    _settingsService.ResetTodayRetryCount();
                    _settingsService.SetLastRunFailed(false, null);
                    StreakScheduler.ScheduleNextRun(this);
                }
                else
                {
                    var attempt = StreakScheduler.TryScheduleRetryOrGiveUp(this, SettingsService.FailureReasonSendError);
                    if (attempt > 0)
                        AppLog("SYSTEM", "-", $"Run had errors — scheduled hourly retry {attempt}/{SettingsService.MaxRetriesPerDay}");
                    else
                        AppLog("SYSTEM", "-", $"Run had errors — retry budget exhausted, normal next-run slot scheduled");
                }
            }

            AppLog("SYSTEM", "-", $"Run complete: {(success ? "Success" : message)}");
        }
        finally
        {
            // ── Clear the run-level mutex on ALL exit paths ──
            lock (_runLock)
            {
                _isRunning = false;
            }

            CleanupWebView();
            StopForeground(StopForegroundFlags.Remove);
            StopSelf();
        }
    }

    private string GetResultDisplayLabel(FriendMessageResult result)
    {
        var friend = _friendsToProcess?.FirstOrDefault(f => f.Id == result.FriendId);
        if (friend?.IsGroup == true)
            return string.IsNullOrWhiteSpace(friend.DisplayName) ? result.Username : friend.DisplayName;

        var username = friend?.Username;
        if (string.IsNullOrWhiteSpace(username))
            username = result.Username;
        return string.IsNullOrWhiteSpace(username) ? string.Empty : $"@{username}";
    }

    /// <summary>
    /// WebView client for handling page events
    /// </summary>
    [Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
    private class StreakWebViewClient : WebViewClient
    {
        private readonly StreakService _service;

        public StreakWebViewClient(StreakService service)
        {
            _service = service;
        }

        public override void OnPageFinished(WebView? view, string? url)
        {
            base.OnPageFinished(view, url);
            if (!string.IsNullOrEmpty(url))
            {
                _service.OnPageLoaded(url);
            }
        }

        public override void DoUpdateVisitedHistory(WebView? view, string? url, bool isReload)
        {
            base.DoUpdateVisitedHistory(view, url, isReload);
            if (!string.IsNullOrEmpty(url))
            {
                _service.OnVisitedHistoryUpdated(url);
            }
        }

        public override bool ShouldOverrideUrlLoading(WebView? view, IWebResourceRequest? request)
        {
            if (request?.Url is not null)
            {
                var scheme = (request.Url.Scheme ?? string.Empty).ToLowerInvariant();
                if (scheme != "http" && scheme != "https")
                {
                    StreakService.AppLog("NAV-BLOCK", "-", $"Blocked non-http(s) navigation scheme: {scheme}");
                    return true;
                }

                if ((request.Url.EncodedSchemeSpecificPart ?? "").StartsWith("//aweme"))
                {
                    return true;
                }
            }
            // Allow navigation within TikTok
            return false;
        }
    }

    /// <summary>
    /// JavaScript interface for communication from WebView
    /// </summary>
    [Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
    private class StreakJsInterface : Java.Lang.Object
    {
        private readonly StreakService _service;

        public StreakJsInterface(StreakService service)
        {
            _service = service;
        }

        [JavascriptInterface]
        [Export("onMessageSent")]
        public void OnMessageSent(string username, bool success, string error)
        {
            _service._mainHandler?.Post(() => _service.OnMessageResult(username, success, error));
        }

        [JavascriptInterface]
        [Export("onDirectStatus")]
        public void OnDirectStatus(string username, string status, string detail)
        {
            _service._mainHandler?.Post(() => _service.OnDirectStatus(username, status, detail));
        }

        [JavascriptInterface]
        [Export("onReplyStatus")]
        public void OnReplyStatus(string username, bool replied)
        {
            _service._mainHandler?.Post(() => _service.OnReplyStatus(username, replied));
        }

        [JavascriptInterface]
        [Export("onStreakNotices")]
        public void OnStreakNotices(string username, string noticesJson)
        {
            _service._mainHandler?.Post(() => _service.OnStreakNotices(username, noticesJson));
        }

        [JavascriptInterface]
        [Export("onFriendAvatar")]
        public void OnFriendAvatar(string username, string url)
        {
            _service._mainHandler?.Post(() => _service.OnFriendAvatar(username, url));
        }

        [JavascriptInterface]
        [Export("onCurrentUser")]
        public void OnCurrentUser(string username, string avatarUrl)
        {
            _service._mainHandler?.Post(() => _service.OnCurrentUser(username, avatarUrl));
        }

        [JavascriptInterface]
        [Export("log")]
        public void Log(string message)
        {
            var entry = $"[{DateTime.Now:HH:mm:ss}] {message}";
            lock (LogLock)
                StreakService._logs.Add(entry);
            global::Android.Util.Log.Debug("StreakJS", message);
        }
    }
}

