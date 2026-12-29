# Canary Releases Runbook

Android canary builds ship early testing APKs as GitHub **pre-releases** without hijacking `releases/latest` or modifying `CHANGELOG.md`.

## Version & Tag Scheme

- **Stable:** `vX.Y.Z` (for example `v2.5.0`) triggers `.github/workflows/android-release.yml` only (`!v*-*` excludes prerelease tags).
- **Canary:** `vX.Y.Z-canary.N` (for example `v2.5.0-canary.1`) triggers `.github/workflows/canary-release.yml` only.
- **iOS:** `ios-vX.Y.Z` triggers `.github/workflows/ios-release.yml` only.

Constraints enforced before building:
- `minor` and `patch` must be `0..99`.
- Canary build number `N` must be `1..998` with no leading zeros.
- Computed `versionCode` must be strictly below Android's `Int32.MaxValue` (`2147483647`).

## Monotonic Android `versionCode` Formula

```text
versionCode = major * 10_000_000 + minor * 100_000 + patch * 1_000 + slot
```

- Canary builds use `slot = N` (`1..998`).
- Stable builds use `slot = 999`.

| Version | Channel | `versionCode` | Note |
|---|---|---|---|
| `2.4.0` (legacy) | Stable | `20400` | Built with old formula (`major*10000 + minor*100 + patch`) |
| `2.5.0-canary.1` | Canary | `20500001` | Upgrades cleanly over `20400` |
| `2.5.0-canary.2` | Canary | `20500002` | Upgrades cleanly over `canary.1` |
| `2.5.0` | Stable | `20500999` | Upgrades cleanly over all `2.5.0-canary.*` builds |
| `2.5.1-canary.1` | Canary | `20501001` | Upgrades cleanly over `2.5.0` |

## Cutting a Canary

1. **Dry run first (recommended):**
   - Open **Actions → Canary Pre-Release Build → Run workflow**.
   - Set `version` to `X.Y.Z-canary.N` (without leading `v`), keep `dry_run: true`, and optionally fill `notes`.
   - Confirm the run succeeds, passes `aapt` + `apksigner` checks, and preview `canary-release-notes.md` in the job summary or the `android-canary-apk` artifact.
2. **Publish live:**
   - Either re-run **Run workflow** with `dry_run: false`, **or**
   - Push the tag `git tag vX.Y.Z-canary.N && git push origin vX.Y.Z-canary.N`.

Canary releases attach **only** `StreakSaver-vX.Y.Z-canary.N.apk` (never the `StreakSaver.apk` stable alias).

## Post-Release Verification

- Release shows the **Pre-release** badge and title `Streak Saver vX.Y.Z-canary.N (Canary)`.
- The repository's **Latest** release remains pinned to the newest stable `vX.Y.Z` release, and `releases/latest/download/StreakSaver.apk` still resolves to stable.
- `apksigner` SHA-256 certificate digest in the workflow log matches the production signing certificate used by stable releases (`com.jon2g.tiktokstreaksaver`).
- `aapt` output confirms `versionName == X.Y.Z-canary.N` and expected `versionCode`.
- `CHANGELOG.md` is unmodified (`git diff --exit-code CHANGELOG.md` passes in CI).

## Rolling Back or Yanking a Bad Canary

- Edit the broken GitHub Release and switch it to **Draft** so testers stop downloading it (or note the known issue prominently at the top).
- Do **not** delete and reuse the same `versionCode` for a different APK.
- Ship the fix as `vX.Y.Z-canary.(N+1)` (or promote directly to stable `vX.Y.Z` if ready).
- Testers on a bad canary upgrade in place to the higher `versionCode` build without uninstalling or wiping app data.
