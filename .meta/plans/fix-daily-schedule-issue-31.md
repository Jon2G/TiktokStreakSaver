# Fix daily schedule randomization (issue #31)

## Report
User set daily schedule to 23:30, but the run time still randomizes/drifts instead of staying at 23:30.

## Current code pointers
- `src/TiktokStreakSaver/Platforms/Android/StreakScheduler.cs`
  - `ScheduleNextRun()` already has a fixed-time branch: if `GetUseFixedTime()` is true, next run is today/tomorrow at `GetFixedTimeHour():GetFixedTimeMinute()`.
  - Otherwise it uses interval mode: `lastRun + intervalHours` (default 23h), which naturally drifts by an hour each day and can look randomized.
  - Retry path `ScheduleRetryInOneHour()` / `TryScheduleRetryOrGiveUp()` can also move the next run away from the fixed slot.
- `src/TiktokStreakSaver/Services/SettingsService.cs`
  - Keys: `use_fixed_time`, `fixed_time_hour`, `fixed_time_minute`, `interval_hours`.
  - `GetNextRunTime()` mirrors fixed vs interval logic for UI display.
  - Defaults: fixed hour/minute fall back to current time when unset.

## Investigate first
1. Find the settings UI that sets daily/fixed time. Verify picking 23:30 actually calls `SetUseFixedTime(true)`, `SetFixedTimeHour(23)`, `SetFixedTimeMinute(30)`, persists them, and reschedules immediately (`ScheduleNextRun` / restart schedule), cancelling any prior interval alarm.
2. Check every caller of `ScheduleNextRun`, `ScheduleAt`, `ScheduleRetryInOneHour`, boot/network receivers, and run-completion paths. Confirm none overwrites a fixed-time alarm with interval/retry timing except a deliberate same-day retry that then restores the next fixed slot.
3. Check UI copy: if the control is labeled daily schedule, it must not silently remain in interval mode. Displayed next run must match the alarm actually scheduled.
4. Check exact-alarm permission fallback: inexact alarms may be batched/delayed by Android, but must not change the stored/displayed target time. Surface permission state if exact alarms are unavailable.
5. Check timezone/DST handling around 23:30 and date rollover (`nextRunTime <= now` -> tomorrow).

## Likely fixes
- Persist fixed-time mode atomically when user selects a daily time; reschedule immediately.
- After a fixed-time run or retry exhaustion, schedule the next calendar day at the same fixed time, never `lastRun + interval`.
- Add diagnostics/log line showing mode, stored fixed time, computed next run, and exact vs inexact alarm.
- If interval mode remains a feature, label it separately from daily fixed schedule.

## Done when
- Setting 23:30 shows next run today 23:30 (or tomorrow if past), survives app restart/reboot reschedule, and the following day remains 23:30.
- Changing fixed time replaces the old alarm immediately.
- Retry behavior does not permanently drift the daily slot.
- Build/tests pass; add focused unit tests for fixed-time next-run calculation if test project exists, otherwise extract pure calculation and test it.
- Update issue #31 with root cause and verification; do not close until on-device/alarm verification is recorded.

## Cursor prompt
Implement issue #31 following `.meta/plans/fix-daily-schedule-issue-31.md` on branch `meta`. Work from `main`, investigate first, explain root cause before product-code changes, then fix with the smallest change. Do not commit or push without Jonathan's explicit approval.
