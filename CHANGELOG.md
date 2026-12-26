# Changelog

All notable changes to Streak Saver are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project follows [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- Import selected one-to-one streaks from TikTok with friends' usernames and display names when available.
- The Friends tab shows each streak's day count and flame, with separate totals for active and gray streaks.
- When a status check fails, saved results show a “Last known” label and the time of the last successful check.
- Restore eligible one-to-one streaks manually or automatically. Auto-restore is on by default and can be turned off in Profile.
- See how many restores remain for each streak when TikTok provides a count.
- Dashboard and Profile show the signed-in TikTok account's display name and photo. Profile also shows the username.

### Changed

- Streak Saver matches friends by TikTok user ID and flags username changes so messages stay with the same account.
- The privacy policy explains how streak checks, imports, and restores use the TikTok session cookie.

### Fixed

- Standalone Debug APKs now include the app assemblies needed to launch without an IDE.

## [2.3.0] - 2026-12-07

### Added

- Warning on Profile when Daily Schedule is set less than three hours before midnight, so same-day hourly retries may not fit.
- Unit tests for next-run calculation and the late fixed-time warning helper.

### Fixed

- Daily Schedule next-run display now follows the alarm actually armed (including hourly retries) instead of a recomputed theoretical slot ([#31](https://github.com/Jon2G/TiktokStreakSaver/issues/31)).
- Profile no longer rewrites Daily Schedule settings when the page appears.
- Background alarms prefer `SetAlarmClock` for more reliable delivery on OEM Android builds, with exact/inexact fallbacks.

## [2.2.0] - 2026-10-17

### Added

- Live activity on the Dashboard while a streak run is in progress.
- Retry Failed for today's failed friends and groups, without changing the daily schedule.
- Daily progress that counts each chat once and lets a later successful retry replace an earlier failure.
- Completion notifications that name up to five failed chats, with a count when there are more.
- Green, yellow, and red health indicators based on consecutive send failures.
- A chat priority setting: mixed order, friends first, or groups first.

### Fixed

- Login no longer follows TikTok app links such as `snssdk://` or `intent://`, which closed the page with an unknown URL scheme.
- The desktop browser identity is applied before the first login request, and login cookies are saved before the session is marked valid.
- Background automation starts its browser on the UI thread, uses a screen-density-scaled inbox, and resumes browser timers after login.
- Inbox lookup waits longer and uses tighter chat selectors.
- A missing chat is disabled only after three failed runs.
- Exact alarms fall back to inexact alarms when Android blocks exact scheduling.
- A low-battery run starts only when an enabled chat still needs a message, and it is recorded only after the run actually starts.

[2.3.0]: https://github.com/Jon2G/TiktokStreakSaver/compare/v2.2.0...v2.3.0
[2.2.0]: https://github.com/Jon2G/TiktokStreakSaver/compare/v2.1.4...v2.2.0
