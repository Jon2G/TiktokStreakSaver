# Privacy Policy — Streak Saver

**Effective date:** December 26, 2026

Streak Saver ("the app") is an open-source mobile app maintained by Jon2G and
contributors. It runs on Android and iOS. This policy explains what data the
app handles and what it does NOT do.

## TL;DR

Streak Saver keeps your settings and run history on your device. It uses
your TikTok session to look up chats, send messages, and manage streaks.
It contacts GitHub for updates. The developer receives none of this traffic.
The app has no analytics, advertising, or third-party tracking SDKs.

## What the app stores on your device

The app stores the following information in platform preferences, private app
files, and the system WebView cookie store. On iOS, background features may
also use the app's shared container.

- TikTok session data: cookies and the browser user-agent string captured at
  login, so background runs can send streak messages without re-logging in.
- The friends/groups list you add: TikTok user IDs, usernames, display names,
  group names, enable/disable state, and counters (last-sent timestamp,
  success/failure counts).
- On Android, cached conversation IDs, streak status, and remaining restores
  when available. The app keeps a record of restore attempts to avoid repeats.
- Your custom message text and the randomized-messages toggle.
- Scheduling preferences: interval or fixed daily time, retry counter for
  the day, the "Send streaks if battery is running low" toggle, and similar
  app settings.
- Run history: per-run results (success/failure per friend), capped to the
  most recent 50 runs.
- Diagnostic logs can include usernames, group names, and message excerpts.
  In History, Clear removes the in-app logs and run history. Export creates
  a text file you can share with an app you choose.
- Optional display name and profile photo you set in the app. The photo,
  if any, is stored as a file in the app's private storage.

Tapping "Logout / Clear Session" on the Profile page clears TikTok cookies
and session state. On Android, it also clears the cached TikTok profile and
streak data and turns off auto-restore. It does not remove your friends,
groups, custom messages, scheduling preferences, or run history.
To erase all local app data, clear the app's storage through device settings
where available or uninstall the app.

## Network connections

The app communicates directly with the following services from your device.
The developer does not operate any intermediary server and does not see
this traffic.

1. **TikTok** (`tiktok.com` and subdomains) — the app uses your cookies in
   an in-app WebView to show your profile, open chats, and send your
   configured messages. TikTok receives the recipient and message text.
   On Android, the app looks up public profiles by username or user ID
   and downloads your profile photo from TikTok's image servers without
   sending your session cookie on those requests. TikTok's privacy policy applies.
2. **TikTok mobile API** (Android only, `api-va.tiktokv.com`) — the app sends
   your `sessionid` cookie directly to TikTok's unofficial mobile API over
   HTTPS to check, import, or restore streaks. To check restore eligibility,
   it sends the friend's user ID and the conversation ID. Manual and automatic
   restore requests include the friend's user ID. Auto-restore is on by
   default. Run Now and scheduled runs can use one of your limited restores
   for eligible friends. Groups are excluded. You can turn it off in Profile.
3. **GitHub** (`api.github.com`, `github.com`, and release download URLs) —
   the app checks public releases for `Jon2G/TiktokStreakSaver` and can
   download updates. It sends `User-Agent: TiktokStreakSaver/1.0`. It does
   not send your TikTok cookies, contact list, or messages to GitHub.

Streak Saver has no analytics, crash-reporting, or advertising endpoints.

## Android permissions and why they are requested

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
own account) and GitHub (updates and downloads), each with their own
privacy practices, which apply to your direct interaction with them.

## Security

The device's app sandbox protects private app files. On Android, diagnostic
messages can also appear in the system log. Clearing in-app logs does not
remove system logs or copies you have already shared.

## Changes

The Privacy screen shows the policy included with your version of Streak Saver.
View on GitHub opens the original project's `PRIVACY.md`, which may differ.
Updates to the in-app policy take effect when you install a new version.

## Contact

This app is maintained on GitHub. To report a privacy concern, open an
issue at <https://github.com/Jon2G/TiktokStreakSaver/issues>.
