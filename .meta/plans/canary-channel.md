# Plan: Canary Update Channel

- **Status:** Draft (planning and branch setup)
- **Repository:** TiktokStreakSaver
- **Baseline:** `v2.4.0` (PRs #40 and #41 merged on `main`)
- **Feature branch:** `feature/canary-channel` (branched from `main`)
- **Plan location:** `.meta/plans/canary-channel.md` (on `meta` branch per repository convention)
- **Owner / Assignee:** `Jon2G`
- **Candidate first canary feature:** `#36` (direct username messaging)

## 1. Summary

Add an opt-in pre-release ("canary") update channel so early testers can install experimental builds via GitHub pre-releases while existing users remain on stable releases with no change in default behavior.

## 2. Goals and Non-Goals

### Goals

- Default all installs (fresh and upgraded) to the `stable` update channel.
- Provide an opt-in `Stable` / `Canary` channel selector discoverable near the About / version screen, with a clear warning before enabling `Canary` and an easy switch back to `Stable`.
- Publish canary builds as GitHub pre-releases (`prerelease=true`) signed with the same signing keys as stable releases, never offered to `stable` users.
- Filter updates strictly by channel in the update checker, with deterministic version ordering and explicit downgrade / switch-back behavior.
- Add a separate canary CI build-and-release workflow that leaves stable release workflows, `CHANGELOG.md` `[Unreleased]` entries, and the acknowledgements flow intact.

### Non-Goals

- Changing the stable release process in `.github/workflows/android-release.yml` or `.github/workflows/ios-release.yml` beyond guarding against canary tags (if needed).
- Auto-enrolling any user in canary builds or showing upgrade prompts for canary builds to `stable` users.
- Implementing `#36` (direct username messaging) within this plan; it is tracked separately and targeted as the first canary feature after the channel exists.
- Silent/automatic binary downgrades where the platform OS prohibits in-place installation of an older version.

## 3. Branching and Repository Convention

| Item | Convention |
| --- | --- |
| Default branch | `main` (`v2.4.0`) |
| Existing branches | `main`, `dev`, `meta` |
| Feature branch | `feature/canary-channel` (created from `main`) |
| Plan document | `.meta/plans/canary-channel.md` on `meta` |
| PR target | `feature/canary-channel` -> `main` (or `dev` if maintainer prefers integration staging; confirm before opening) |
| Issue assignee | `Jon2G` |
| Language | English across issues, PRs, commits, and plan docs |

## 4. Design Overview

### 4.1 Update Channel Setting and UX

- **Default:** `stable`. Upgrading from `v2.4.0` or installing fresh initializes the preference to `stable` without prompting.
- **Placement:** Accessible near the About / app version section (keeping About information required for published apps clear and easy to find).
- **States:**
  - `Stable` (default): receives only non-prerelease GitHub releases.
  - `Canary`: receives GitHub pre-releases and stable releases (whichever has the highest version).
- **Opt-in warning:** Switching from `Stable` to `Canary` requires explicit confirmation via a dialog/sheet stating that canary builds are experimental, may contain bugs or regressions, and switching back may require waiting for a newer stable release or reinstalling.
- **Active indicator:** Show the active channel and current version string clearly (including `-canary.N` suffix when running a canary build).
- **Switch-back:** Switching from `Canary` to `Stable` is a single action with immediate confirmation of the saved preference and clear guidance if the installed build is newer than the latest stable release.
- **Re-check behavior:** Changing the channel triggers (or offers) an immediate update check against the selected channel without interrupting the user if offline.

### 4.2 Release Format, Tagging, and Signing

- **GitHub release flags:** `prerelease=true`, `draft=false`, and explicitly not marked as the repository's `latest` release (so `/releases/latest` and stable badge/links remain pinned to the newest stable release).
- **Version / tag scheme (proposed):** `vX.Y.Z-canary.N`, where `X.Y.Z` is the upcoming target minor/patch/major version and `N` is a monotonically increasing integer starting at `1` (e.g., `v2.5.0-canary.1`, `v2.5.0-canary.2`). See Open Questions for final confirmation.
- **Signing:** Sign canary artifacts with the same signing keys/certificates as stable releases so users can upgrade in place from `stable -> canary -> newer stable` without signature mismatch errors.
- **Visibility:** Never offered to users on `stable`; pre-release notes must clearly label the build as canary/experimental and link back to the comparison range or tracked issues.

### 4.3 Channel-Filtered Update Checker

- **Data source:** Fetch the GitHub releases list endpoint (paginated as needed) rather than relying solely on `/releases/latest`, because `/releases/latest` excludes pre-releases. Always skip `draft=true` releases and tags that do not match the supported version pattern.
- **Version parsing and ordering:**
  - Accept optional leading `v`.
  - Compare `major.minor.patch` numerically.
  - A stable release supersedes a pre-release with the same base version (`2.5.0` > `2.5.0-canary.N`).
  - Compare `-canary.N` numerically (`canary.10` > `canary.2`).
  - Ignore unrelated pre-release tags that do not match the agreed canary pattern (unless broadened in Open Questions).
- **Filtering rules:**
  - `stable` channel: filter to `prerelease == false` only; offer update if highest matching stable > installed version.
  - `canary` channel: include `prerelease == true` (matching canary scheme) and `prerelease == false`; offer update if highest matching release > installed version (so a newer stable release automatically supersedes an older canary build).
- **Downgrade / switch-back behavior:**
  - **Installed canary <= latest stable (e.g., on `2.5.0-canary.1`, `2.5.0` is out):** Switching to `Stable` immediately surfaces `2.5.0` as an available normal upgrade.
  - **Installed canary > latest stable (e.g., on `2.5.0-canary.2`, latest stable is `2.4.0`):**
    - Do **not** trigger an automatic in-place downgrade (Android/iOS disallow downgrading an installed build with a lower version/build number in place).
    - Do **not** repeatedly nag the user with an invalid "update available" prompt.
    - Expose a distinct status state (e.g., `AheadOfStable` / "On pre-release newer than latest stable") explaining the two options:
      1. **Stay installed and wait** for the next stable release with a higher version (`>=` the canary base version, e.g., `2.5.0`).
      2. **Manual downgrade:** link to the latest stable release notes/asset with a clear warning that downgrading requires uninstalling the current build first and may clear local app data unless backed up/exported.
  - **No downgrade of version code:** Monotonic build/version codes must be preserved across canary and stable builds on Android so future stable releases always upgrade cleanly over prior canaries.

### 4.4 CI Workflows, Changelog, and Acknowledgements

- **Separate canary workflow:** Add a dedicated workflow (e.g., `.github/workflows/canary-release.yml`) separate from `.github/workflows/android-release.yml` and `.github/workflows/ios-release.yml`.
- **Triggers:**
  - `workflow_dispatch` (inputs: target version tag or prerelease counter, dry-run flag, optional notes).
  - Tag push matching canary pattern (e.g., `v*-canary.*`).
- **Stable workflow isolation:** Verify `.github/workflows/android-release.yml` and `.github/workflows/ios-release.yml` only trigger on non-prerelease tags (e.g., exclude `*-canary.*` or match `v[0-9]*.[0-9]*.[0-9]*` without hyphen) and leave `.github/workflows/ci.yml` passing for all PRs.
- **Release creation:** Create or update the GitHub release with `prerelease: true` and `make_latest: "false"`.
- **CHANGELOG handling:** Do **not** rename, finalize, or empty the `[Unreleased]` section of `CHANGELOG.md` during canary builds. Generate canary pre-release notes from the current `[Unreleased]` section (read-only snapshot) and/or commit list since the previous tag, prefixed with a canary stability notice.
- **Acknowledgements flow:** Keep the existing acknowledgements process unchanged; canary builds must not alter acknowledgements metadata, credits files, or publication steps.
- **Dry-run support:** Provide a dry-run path in `workflow_dispatch` that builds, runs checks/tests, validates tag/version metadata, and renders release notes without publishing a GitHub pre-release.

## 5. Implementation Phases

### Phase 0: Branch Setup and Planning

- **Scope:**
  - Create branch `feature/canary-channel` from `main` (`v2.4.0`).
  - Commit `.meta/plans/canary-channel.md` to the `meta` branch per repository convention.
  - Open phase sub-issues in English, assigned to `Jon2G`, referencing this plan and branch.
  - Confirm the Open Questions in Section 7 before starting Phase 1 implementation (or confirm defaults).
- **Deliverable:**
  - `feature/canary-channel` branch pushed from `main`.
  - `.meta/plans/canary-channel.md` committed on `meta`.
  - Linked phase sub-issues assigned to `Jon2G`.
- **Verification:**
  - Confirm `feature/canary-channel` base commit matches `main` (`v2.4.0`).
  - Confirm `.meta/plans/canary-channel.md` renders cleanly on `meta`.
  - Confirm no code changes or workflow modifications exist yet.

### Phase 1: Update Checker and Channel Filtering

- **Scope:**
  - Add persistent update-channel preference defaulting to `stable`.
  - Implement version parsing and comparison for `vX.Y.Z` and `vX.Y.Z-canary.N` (numeric prerelease ordering, `stable` > `canary` for same base).
  - Update the GitHub release fetcher to read the releases list (skipping drafts and malformed tags) and filter strictly by selected channel.
  - Add explicit update evaluation states including `UpToDate`, `UpdateAvailable`, and `AheadOfStable` (downgrade/switch-back guidance state).
  - Add fallback/error handling if the releases list request fails or is rate-limited.
- **Deliverable:**
  - Update channel preference storage and update-checker logic on `feature/canary-channel`.
  - Automated unit tests covering version parsing, channel filtering, and downgrade states.
- **Verification:**
  - Unit tests pass covering:
    - Default channel is `stable` on fresh state and missing preference key.
    - `stable` ignores all `prerelease=true` entries and picks highest non-prerelease.
    - `canary` sees both canary pre-releases and newer stable releases, picking the highest version.
    - `v2.5.0` supersedes `v2.5.0-canary.9`, and `v2.5.0-canary.10` supersedes `v2.5.0-canary.2`.
    - Draft releases and malformed tags are ignored.
    - Switching `canary -> stable` while on `v2.5.0-canary.2` with latest stable `v2.4.0` returns `AheadOfStable` (not an invalid downgrade prompt).
    - Switching `canary -> stable` while on `v2.5.0-canary.1` with latest stable `v2.5.0` returns `UpdateAvailable` for `v2.5.0`.
  - `.github/workflows/ci.yml` passes on the PR/branch.

### Phase 2: In-App Channel Setting, Warning, and About Placement

- **Scope:**
  - Add the `Update Channel` selector (`Stable` / `Canary`) discoverable near the About / app version screen, preserving existing About content required for published apps.
  - Add opt-in confirmation warning dialog when switching `Stable` -> `Canary` (cancel leaves channel on `Stable`; confirm saves `Canary` and triggers/offers an update check).
  - Display the active channel and current version clearly (including canary badge/label when on `Canary` or running a canary build).
  - Provide straightforward switch back to `Stable` with clear inline/dialog messaging when the current build is `AheadOfStable` (wait for next stable vs. manual reinstall warning regarding local data).
- **Deliverable:**
  - UI changes for channel selection, warning dialog, active-channel indicator, and switch-back messaging on `feature/canary-channel`.
- **Verification:**
  - Automated UI/unit checks (where supported) plus manual verification checklist:
    - Fresh install and upgrade from `v2.4.0` default to `Stable`.
    - Canceling the opt-in warning leaves the setting on `Stable` and does not fetch pre-releases.
    - Confirming the warning persists `Canary` across app restarts.
    - Setting is clearly discoverable near About / version without cluttering required About information.
    - Switching back to `Stable` while ahead of stable displays clear wait vs. manual-reinstall messaging with no broken install prompt.

### Phase 3: Canary CI and Pre-Release Workflow

- **Scope:**
  - Add dedicated canary release workflow (e.g., `.github/workflows/canary-release.yml`) separate from `.github/workflows/android-release.yml` and `.github/workflows/ios-release.yml`.
  - Support `workflow_dispatch` (with `dry_run` input) and canary tag trigger (e.g., `v*-canary.*`).
  - Enforce version/tag validation, release signing matching stable, `prerelease: true`, and `make_latest: "false"`.
  - Read `CHANGELOG.md` `[Unreleased]` without modifying or consuming it; attach a clear canary notice to the pre-release body.
  - Leave the acknowledgements flow completely unchanged.
  - Audit `.github/workflows/android-release.yml` and `.github/workflows/ios-release.yml` tag filters so canary tags cannot trigger a stable release.
  - Keep iOS canary builds disabled/deferred until confirmed in Open Questions.
- **Deliverable:**
  - Canary release workflow file, minimal tag-guard updates to stable workflows if required, and dry-run instructions in the plan/PR.
- **Verification:**
  - Workflow YAML validation passes (syntax and trigger filters verified).
  - Workflow dry run via `workflow_dispatch` (`dry_run=true`) succeeds: validates tag format, builds and signs artifact, renders pre-release notes from `[Unreleased]` without modifying `CHANGELOG.md`, leaves acknowledgements untouched, and skips publishing.
  - Confirm canary tag push pattern does not match stable workflow triggers in `.github/workflows/android-release.yml` or `.github/workflows/ios-release.yml`.
  - `.github/workflows/ci.yml` passes.

### Phase 4: First Canary Release and On-Device Validation

- **Scope:**
  - Cut the first canary pre-release (either a channel-validation build `v2.5.0-canary.1` or the first canary including `#36` once ready).
  - Execute the end-to-end on-device test flow: `stable -> canary -> stable`.
  - Verify a `stable` client (`v2.4.0` and channel-enabled `Stable` build) never receives the canary pre-release.
  - Document a concise maintainer checklist for publishing and rolling back/yanking a bad canary build.
- **Deliverable:**
  - Published GitHub pre-release (`prerelease=true`, non-latest) validated on device.
  - Recorded on-device verification notes and maintainer canary release/rollback checklist.
- **Verification:**
  - On-device test `stable -> canary -> stable` passes and records:
    - Starting version (`v2.4.0`, `Stable`): no canary update offered.
    - Opt-in warning accepted -> channel set to `Canary`: canary pre-release detected, downloaded/installed in place with matching signature, app data preserved.
    - Switch back to `Stable`: preference persists as `Stable`; `AheadOfStable` state shown with accurate guidance (no invalid downgrade prompt).
    - Upgrade to a higher stable release (or simulated newer release fixture): installs cleanly over canary on both channels.
    - Confirm manual-reinstall path note is accurate and clear.
  - GitHub release page confirms `Pre-release` badge, `Latest` remains on `v2.4.0`, `CHANGELOG.md` `[Unreleased]` intact, and acknowledgements unchanged.

## 6. Phase Sub-Issues

All sub-issues should be opened in English, assigned to `Jon2G`, and linked to this plan (`.meta/plans/canary-channel.md`) and `feature/canary-channel`.

| Issue Title | Phase | Scope Summary | Assignee | Depends On |
| --- | --- | --- | --- | --- |
| `Canary channel: update checker and channel filtering` | Phase 1 | Preference default (`stable`), semver/canary parser, releases-list filter, `AheadOfStable` state, unit tests | `Jon2G` | Phase 0 |
| `Canary channel: in-app setting, warning, and About placement` | Phase 2 | `Stable`/`Canary` selector near About/version, opt-in warning dialog, active indicator, switch-back messaging | `Jon2G` | Phase 1 |
| `Canary channel: CI pre-release workflow and changelog handling` | Phase 3 | Separate canary workflow (`workflow_dispatch` + tag trigger), `prerelease=true`, signing, read-only `[Unreleased]`, stable workflow tag guards, dry run | `Jon2G` | Phase 0 (Open Questions confirmed) |
| `Canary channel: first pre-release and on-device validation` | Phase 4 | First canary pre-release (channel check / `#36`), `stable -> canary -> stable` on-device test, release/rollback checklist | `Jon2G` | Phases 1–3 |

## 7. Open Questions

1. **Version scheme:** Confirm `vX.Y.Z-canary.N` (e.g., `v2.5.0-canary.1`, monotonic `N` targeting next stable `X.Y.Z`). Alternative: date-based tags (e.g., `v2.5.0-canary.20261229.1`) or build-number suffix. Also confirm how Android `versionCode` increments across canary and stable builds so stable always upgrades over prior canaries.
2. **Canary cadence:** Should canary builds be cut on demand (manual `workflow_dispatch` / tag push per notable feature like `#36`), per merged PR to a staging branch, or on a schedule (e.g., weekly when `[Unreleased]` has changes)?
3. **iOS inclusion:** Should canary releases include iOS builds (requiring updates/companion workflow alongside `.github/workflows/ios-release.yml` and confirming signing/distribution constraints for pre-release iOS installs), or should the initial rollout be Android-only?
4. **First canary payload:** Cut `v2.5.0-canary.1` immediately after Phases 1–3 as a channel/CI smoke test, or wait until `#36` (direct username messaging) is ready to bundle in the first canary?
5. **Canary retention and cleanup:** Should old canary GitHub pre-releases remain indefinitely, or be pruned/archived after a newer stable release ships (keeping the tag or marking superseded in notes)?
6. **PR target branch:** Should `feature/canary-channel` merge directly into `main` or via `dev`?
7. **Rollback / bad build handling:** If a canary build has a critical regression, confirm whether the preferred response is deleting/marking the GitHub pre-release as draft and immediately cutting `canary.(N+1)`.

## 8. Risks and Mitigations

| Risk | Impact | Mitigation |
| --- | --- | --- |
| Canary tag accidentally triggers stable release workflow | High — ships experimental build to all users | Audit `.github/workflows/android-release.yml` and `.github/workflows/ios-release.yml` tag filters; test with a dry run before pushing a real canary tag. |
| Signing mismatch between canary and stable artifacts | High — blocks in-place `stable -> canary -> stable` upgrades | Reuse the existing stable release signing configuration and verify signature fingerprint during Phase 3/4. |
| `versionCode` regression blocks upgrade from canary to next stable | High — traps canary testers until manual reinstall | Document and enforce monotonically increasing build numbers across canary and stable builds. |
| GitHub API rate limit on unauthenticated `/releases` list calls | Medium — delayed update checks | Request minimal page size, cache responses with TTL/ETag, and fail silently to current state without blocking app use. |
| Canary release consumes `CHANGELOG.md` `[Unreleased]` | Medium — breaks stable release notes | Read `[Unreleased]` strictly read-only in the canary workflow; verify `git diff` is clean in dry run. |
| Users opt into canary without understanding downgrade limits | Low/Medium — avoidable data loss on reinstall | Require explicit confirmation dialog on opt-in and clear data warning on manual downgrade guidance. |
