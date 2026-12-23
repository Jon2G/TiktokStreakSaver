# Privacy Policy — Streak Saver

**Effective date:** December 23, 2026

Streak Saver ("the app") is an open-source mobile app maintained by Jon2G and
contributors. It runs on Android and iOS. This policy explains what data the
app handles and what it does NOT do.

## TL;DR

The app stores settings and run data on your device. When you use TikTok
features, your session cookie, required TikTok account/chat details, and
configured messages go directly to TikTok; GitHub receives update-check and
release-download requests. The developer operates no intermediary servers
and does not receive this traffic. There are no analytics, advertising, or
third-party tracking SDKs.

## What the app stores on your device

The app stores the following information in platform preferences, private app
files, and the system WebView cookie store. On iOS, background features may
also use the app's shared container.

- TikTok session data: cookies and the browser user-agent string captured at
  login, so background runs can send streak messages without re-logging in.
- The friends/groups list you add: TikTok user IDs, usernames, display names,
  group names, enable/disable state, and counters (last-sent timestamp,
  success/failure counts).
- Cached streak status and remaining restores, when available.
- Your custom message text and the randomized-messages toggle.
- Scheduling preferences: interval or fixed daily time, retry counter for
  the day, the "Send streaks if battery is running low" toggle, and similar
  app settings.
- Run history: per-run results (success/failure per friend), capped to the
  most recent 50 runs.
- Optional display name and profile photo you set in the app. The photo,
  if any, is stored as a file in the app's private storage.

Tapping "Logout / Clear Session" on the Profile page clears TikTok cookies
and session state. On Android, it also clears cached streak data and turns
off auto-restore. It does not remove your friends/groups, custom messages,
scheduling preferences, or run history. To erase all app data, clear the
app's storage through device settings where available or uninstall the app.

## Network connections

The app communicates directly with the following services from your device.
The developer does not operate any intermediary server and does not see
this traffic:

1. **TikTok** (`tiktok.com` and subdomains) — the app uses your cookies in
   an in-app WebView to show your profile, open chats, and send your
   configured messages. Chat participants and message text are sent to TikTok
   as part of these features. TikTok's privacy policy applies to your use of
   TikTok.
   The app downloads your profile photo from TikTok's image servers without
   sending your session cookie.

   On Android, to check or import streaks and check restore eligibility or
   restore a streak, the app sends your `sessionid` cookie directly to
   TikTok's unofficial mobile API (`api-va.tiktokv.com`) over HTTPS. Requests
   include TikTok user or conversation IDs when needed; a restore request
   includes the other person's TikTok user ID. Automatic restore is on by
   default on Android and can be turned off in Profile. When enabled, Run Now
   and scheduled runs may use a restore for eligible individual friends;
   groups are excluded.
2. **GitHub** (`api.github.com`, `github.com`, and release-asset download
   URLs) — for the in-app "Check for updates" feature. The app calls the
   public GitHub Releases API for repo `Jon2G/TiktokStreakSaver` and
   downloads APK files from release assets. The only header sent is
   `User-Agent: TiktokStreakSaver/1.0`. No account, device, or personal
   identifiers are sent.

That is the entire set of outbound connections. There are no analytics
endpoints, no crash-reporting endpoints, no advertising endpoints.

## Permissions and why they are requested (Android)

| Permission | Purpose |
|---|---|
| `INTERNET`, `ACCESS_NETWORK_STATE` | Connect to TikTok to send streaks and to GitHub for update checks; detect Wi-Fi / cellular availability before starting a run |
| `FOREGROUND_SERVICE`, `FOREGROUND_SERVICE_DATA_SYNC`, `WAKE_LOCK` | Keep the streak-sender service alive while a run is in progress |
| `SCHEDULE_EXACT_ALARM`, `USE_EXACT_ALARM` | Trigger the next streak run at the configured time |
| `RECEIVE_BOOT_COMPLETED` | Reschedule the alarm after the device restarts |
| `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS` | Ask Android to keep the app reliable in the background |
| `POST_NOTIFICATIONS` | Show progress and completion notifications |
| `REQUEST_INSTALL_PACKAGES` | Install updated APKs downloaded from GitHub Releases |

The app uses these permissions only for the purposes listed above.

## Minimum Age

The app is not intended for users below the age of 13 or your region's age
requirements for TikTok.

## Third parties

The app does not embed any third-party advertising, analytics, attribution,
marketing, or social SDKs. The only services it talks to are TikTok (your
own account) and GitHub (public release metadata), each with their own
privacy practices, which apply to your direct interaction with them.

## Security

Local data is kept inside the app's private storage, protected by Android's
standard app-sandboxing model. Because nothing is transmitted to a
developer-controlled server, there is no remote breach risk on the
developer's side.

## Changes

Updates to this policy are committed to `PRIVACY.md` in the repository and
reflected in the in-app Privacy screen on the next app update. The
"Effective date" above changes whenever the text changes.

## Contact

This app is maintained on GitHub. To report a privacy concern, open an
issue at <https://github.com/Jon2G/TiktokStreakSaver/issues>.
