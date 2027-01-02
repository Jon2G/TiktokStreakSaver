# Changelog

All notable changes to Streak Saver are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project follows [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- TikTok flame per friend (level, lost or active, estimated days), read from the chat on each send.
- **Update flames** button on Friends: opens each direct chat to read flames and pictures without sending anything.
- Portuguese, German and Italian translations, including built-in streak messages.
- Friend profile pictures, saved from the chat on each send.
- Activity shows the message sent to each friend.
- Reminder when a friend had not replied by the last send (direct messages only), and when a message could not be sent; tapping it opens their TikTok profile.
- Each friend shows how many days in a row the app has sent, and an **Open** button to their TikTok profile.
- Language setting in Profile (follows system language by default, with English, Spanish, French, Portuguese, German and Italian).

### Changed

- One UI style redesign: large centred headers, rounder cards and a new dashboard summary.
- Profile picture and display name are now read-only and come directly from the logged-in TikTok session.

### Fixed

- Direct-chat timeout now covers the full header/composer wait plus send verification, so a slow chat cannot time out after Send and retry into a duplicate message.
- Account picture falls back past empty `avatarUri` values, including after login.

### Acknowledgements

- Huge thanks to @carlosgbd94-design for contributing TikTok flames, friend profile pictures, reminders, the One UI redesign in canary, and the flames-update/account-picture/run-button fixes.

## [2.4.0] - 2026-12-28

### Added

- Spanish and French translations; the app follows the device language (and the Android 13+ per-app language setting). English is the fallback.
- 50 popular Spanish and 50 French phrases for **Randomize Messages**, picked according to the app language.

### Changed

- Bottom navigation redesigned as a One UI style floating capsule with a sliding selection highlight.

### Fixed

- Saved dates are read back in local time. Before, sends made in the evening (in timezones behind UTC) counted as the next day, so that friend could be skipped on the following run, and History showed UTC times.
- History now shows the duration of the last run on Android.
- Friend list search box is no longer clipped, and the Edit/Delete buttons and the success chart label are translated.
- **Run Interval** used the native stepper, which rendered two oversized buttons; replaced with a compact control.
- Friends/Groups toolbar buttons no longer get clipped with longer labels.
- Android/iOS automation matches TikTok's current messages page: one item per conversation, username read from the chat header, and the real send button ([#39](https://github.com/Jon2G/TiktokStreakSaver/issues/39)).
- Friends are no longer auto-disabled when no chat header can be read at all.

### Acknowledgements

- Huge thanks to @carlosgbd94-design for reporting the "User not found in chat list" bug, shipping the fix for TikTok's updated messages page, and contributing the Spanish/French localization and navigation redesign.
- Thanks to @MaverickMeade for confirming the bug and verifying the fix end to end.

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

[2.4.0]: https://github.com/Jon2G/TiktokStreakSaver/compare/v2.3.0...v2.4.0
[2.3.0]: https://github.com/Jon2G/TiktokStreakSaver/compare/v2.2.0...v2.3.0
[2.2.0]: https://github.com/Jon2G/TiktokStreakSaver/compare/v2.1.4...v2.2.0
