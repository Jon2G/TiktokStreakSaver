using TiktokStreakSaver.Localization;
using TiktokStreakSaver.Services;
using TiktokStreakSaver.Services.Storage;

namespace TiktokStreakSaver;

[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public partial class LoginPage : ContentPage
{
    private readonly SessionService _sessionService;
    private readonly SettingsService _settingsService;
    private bool _isLoggedIn;
    private bool _webViewTornDown;
    private bool _completionInProgress;
    private EventHandler? _webViewHandlerChanged;

    public LoginPage()
    {
        InitializeComponent();
        _sessionService = new SessionService();
        _settingsService = new SettingsService();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _webViewTornDown = false;
        _isLoggedIn = false;
        _completionInProgress = false;
        LoadTikTok();
        await TryCompleteExistingSessionAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        TearDownLoginWebView();
    }

    private void LoadTikTok()
    {
        LoadingOverlay.IsVisible = true;

        var desktopUa = AppConstants.DesktopChromeUserAgent;
#if ANDROID || IOS
        _sessionService.SetLoginUserAgent(desktopUa);

        if (TikTokWebViewHelper.TryConfigureWebView(TikTokWebView, desktopUa))
        {
            TikTokWebView.Source = TikTokWebViewHelper.LoginUrl;
            return;
        }

        _webViewHandlerChanged = (_, _) =>
        {
            if (_webViewTornDown ||
                !TikTokWebViewHelper.TryConfigureWebView(TikTokWebView, desktopUa))
                return;

            TikTokWebView.HandlerChanged -= _webViewHandlerChanged;
            _webViewHandlerChanged = null;
            TikTokWebView.Source = TikTokWebViewHelper.LoginUrl;
        };
        TikTokWebView.HandlerChanged += _webViewHandlerChanged;
#else
        TikTokWebView.Source = TikTokWebViewHelper.LoginUrl;
#endif
    }

    private void OnWebViewNavigating(object? sender, WebNavigatingEventArgs e)
    {
        // http(s) navigations are real pages. Custom schemes (snssdk://, intent://)
        // crash or white-screen the Android WebView with ERR_UNKNOWN_URL_SCHEME.
        if (e.Url != null && e.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            return;

        e.Cancel = true;

        const string key = "params_url=";
        var idx = e.Url?.IndexOf(key, StringComparison.Ordinal) ?? -1;
        if (idx < 0 || e.Url == null)
            return;

        var rest = e.Url.Substring(idx + key.Length);
        var amp = rest.IndexOf('&');
        if (amp > 0)
            rest = rest.Substring(0, amp);

        var decoded = Uri.UnescapeDataString(rest);
        if (decoded.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            TikTokWebView.Source = decoded;
    }

    private async Task TryCompleteExistingSessionAsync()
    {
        await Task.Delay(800);
        if (_isLoggedIn || _completionInProgress)
            return;

#if IOS
        Platforms.iOS.Services.IosWebViewConfigurator.AttachWebView(TikTokWebView);
        if (!await TikTokWebViewHelper.HasValidSessionCookieAsync(TikTokWebView))
            return;

        _isLoggedIn = true;
        await Platforms.iOS.Services.IosWebViewConfigurator.ExportCookiesFromCurrentWebViewAsync();
        await SessionRefreshHelper.RefreshAndGetRunReadyAsync(_sessionService);
        await Done(showSuccessAlert: false);
#elif ANDROID
        if (!TikTokWebViewHelper.HasValidSessionCookie())
            return;

        _isLoggedIn = true;
        await Done(showSuccessAlert: false);
#endif
    }

    private async void OnWebViewNavigated(object? sender, WebNavigatedEventArgs e)
    {
        if (_isLoggedIn || _completionInProgress) return;
        LoadingOverlay.IsVisible = false;

        bool hasSession;
#if IOS
        Platforms.iOS.Services.IosWebViewConfigurator.AttachWebView(TikTokWebView);
        hasSession = await TikTokWebViewHelper.HasValidSessionCookieAsync(TikTokWebView);
        if (!hasSession && TikTokWebViewHelper.CheckLoginStatus(e.Url).IsLoggedIn)
        {
            await Task.Delay(400);
            hasSession = await TikTokWebViewHelper.HasValidSessionCookieAsync(TikTokWebView);
        }
#else
        hasSession = TikTokWebViewHelper.HasValidSessionCookie();
#endif

        if (!hasSession)
            return;

        _isLoggedIn = true;
#if IOS
        await Platforms.iOS.Services.IosWebViewConfigurator.ExportCookiesFromCurrentWebViewAsync();
#endif
        await Done();
    }

    private async void OnBackClicked(object? sender, EventArgs e)
    {
        if (TikTokWebView.CanGoBack)
            TikTokWebView.GoBack();
        else
            await LeaveLoginPageAsync();
    }

    private void OnRefreshClicked(object? sender, EventArgs e)
    {
        LoadingOverlay.IsVisible = true;
        TikTokWebView.Reload();
    }

    private void TearDownLoginWebView()
    {
        if (_webViewTornDown)
            return;
        _webViewTornDown = true;
        if (_webViewHandlerChanged != null)
        {
            TikTokWebView.HandlerChanged -= _webViewHandlerChanged;
            _webViewHandlerChanged = null;
        }
        TikTokWebViewHelper.TearDownLoginWebView(TikTokWebView);
    }

    private async Task Done(bool showSuccessAlert = true)
    {
        if (_completionInProgress)
            return;
        _completionInProgress = true;

        if (_isLoggedIn)
        {
#if ANDROID
            TikTokWebViewHelper.FlushCookies();
#endif
            if (!_sessionService.TrySetSessionValid(true, out var persistError))
            {
                _completionInProgress = false;
                await DisplayAlert(L.T("Could_Not_Save_Session"),
                    persistError ?? L.T("Login_succeeded_but_session_state"), L.T("OK"));
                return;
            }

            AppStorageProvider.Current.SetBool(AppConstants.AuthRequiredKey, false);

            await TryCaptureCurrentUserAsync();

            bool justEnabled = false;
            if (!_settingsService.IsScheduled())
            {
#if ANDROID
                var context = Platform.CurrentActivity ?? Android.App.Application.Context;
                TiktokStreakSaver.Platforms.Android.StreakScheduler.ScheduleNextRun(context);
#endif
                justEnabled = true;
            }

            SessionState.NotifyChanged();

            if (showSuccessAlert)
            {
                var body = justEnabled
#if IOS
                    ? L.T("You_re_logged_in_to")
#else
                    ? L.T("You_re_logged_in_to_2")
#endif
                    : L.T("You_re_logged_in_to_3");
                await DisplayAlert(L.T("Logged_In"), body, L.T("OK"));
            }

            await LeaveLoginPageAsync();
        }
        else
        {
            _sessionService.TrySetSessionValid(false, out _);
            await DisplayAlert(L.T("Not_Logged_In_2"),
                L.T("Please_login_to_TikTok_first"), L.T("OK"));
            _completionInProgress = false;
        }
    }

    private async Task TryCaptureCurrentUserAsync()
    {
        try
        {
            const string script =
                "(function(){try{" +
                "var node=document.getElementById('__UNIVERSAL_DATA_FOR_REHYDRATION__');" +
                "var d=node?JSON.parse(node.textContent):null;" +
                "var u=d&&d.__DEFAULT_SCOPE__&&d.__DEFAULT_SCOPE__['webapp.app-context']&&d.__DEFAULT_SCOPE__['webapp.app-context'].user;" +
                "if(u&&u.uniqueId){var cs=[u.avatarUri,u.avatarThumb,u.avatarMedium,u.avatarLarger];var pic='';" +
                "for(var i=0;i<cs.length&&!pic;i++){var vs=Array.isArray(cs[i])?cs[i]:[cs[i]];" +
                "for(var j=0;j<vs.length;j++){if(typeof vs[j]==='string'&&vs[j].trim()){pic=vs[j].trim();break;}}}" +
                "return JSON.stringify({username:String(u.uniqueId),avatarUrl:pic});}" +
                "var nav=document.querySelector('[data-e2e=\"nav-profile\"]')||document.querySelector('nav a[href*=\"/@\"],header a[href*=\"/@\"]');" +
                "var href=nav&&(nav.getAttribute('href')||(nav.querySelector('a[href*=\"/@\"]')&&nav.querySelector('a[href*=\"/@\"]').getAttribute('href')))||'';" +
                "var m=href.match(/\\/@([^\\/?#]+)/);" +
                "var iconBox=document.querySelector('[data-e2e=\"profile-icon\"]')||document.querySelector('[data-e2e=\"nav-profile\"]');" +
                "var img=iconBox&&(iconBox.tagName==='IMG'?iconBox:iconBox.querySelector('img'));" +
                "var src=img&&(img.currentSrc||img.src)||'';" +
                "if(m&&m[1]){return JSON.stringify({username:m[1],avatarUrl:src});}" +
                "return '';}catch(e){return '';}})()";

            var raw = await TikTokWebView.EvaluateJavaScriptAsync(script);
            if (string.IsNullOrWhiteSpace(raw) || raw == "null")
                return;

            var json = raw.StartsWith('"')
                ? System.Text.Json.JsonSerializer.Deserialize<string>(raw)
                : raw;
            var parsed = SelfProfilePolicy.ParseCurrentUserPayload(json);
            if (parsed == null)
                return;

            _sessionService.SetTikTokUsername(parsed.Username);
            if (!string.IsNullOrWhiteSpace(parsed.AvatarUrl))
            {
                var savedPath = await AvatarStore.SaveSelfAsync(parsed.AvatarUrl);
                if (savedPath != null)
                    _sessionService.SetTikTokAvatarPath(savedPath);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Could not capture current TikTok user: {ex.Message}");
        }
    }

    private async Task LeaveLoginPageAsync()
    {
        if (Navigation.NavigationStack.Count > 1)
            await Navigation.PopAsync();
        else if (Navigation.ModalStack.Count > 0)
            await Navigation.PopModalAsync();
        else if (Shell.Current != null)
            await Shell.Current.GoToAsync("//DashboardPage");
    }
}
