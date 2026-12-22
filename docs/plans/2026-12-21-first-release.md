# First GitHub Release Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A pushed tag `v0.2.0` builds x64 and ARM64 zips of the app in GitHub Actions, attests them, and leaves a draft release with the zips and their SHA256 sums for the owner to publish.

**Architecture:** A new workflow `.github/workflows/release.yml` runs `publish.proj` on a native runner per architecture, tests the published `agtermctl.exe`, and zips the output. On a tag it also attests the zips with `actions/attest-build-provenance` and creates a draft release with `gh release create`. A pull request that touches the release files runs the same build without the release, so the ARM64 app publish is proven before the first tag.

**Tech Stack:** GitHub Actions (GitHub-owned actions only), PowerShell 7, MSBuild (`publish.proj`), xUnit source-pinning tests.

**Spec:** this plan. The decisions come from the owner discussion of 2026-12-21: zip plus attestation plus SHA256, no installer, no code signing, no winget yet, version 0.2.0, the build from source stays in README.

## Global Constraints

- Only actions owned by GitHub: the repository allows `github_owned_allowed` and nothing else. Every `uses:` starts with `actions/`.
- The workflow-level `permissions` stay `contents: read`. Only the release job gets `contents: write`, `id-token: write` and `attestations: write`.
- The release is created as a draft (`--draft`). Publishing it is the owner's action.
- The tag is `v` plus `<Version>` from `Directory.Build.props`, and it must point at a commit on `main`.
- Zip names: `agterm-win-<version>-x64.zip` and `agterm-win-<version>-arm64.zip`. Each holds one top folder with the same name without `.zip`.
- The sums file is `SHA256SUMS.txt`, lines in the `sha256sum` format: `<lowercase hex>  <file name>`.
- Every zip carries `LICENSE`, `THIRD-PARTY-NOTICES.md` and the license files of the redistributed Microsoft runtimes.
- Version in this PR: 0.2.0.
- Text in README follows the owner's English rules: short sentences, no em dashes.

## Review Focus

- A tag pushed on a commit that is not on `main`, or a tag that differs from `<Version>`: the workflow fails before it builds, and nothing is uploaded. Pinned by `ReleaseVersionTests` (Task 1) and `ReleaseWorkflowTests.The_release_job_runs_only_for_a_tag_and_after_both_builds` (Task 3).
- A second run for the same tag, when the draft already exists: `gh release create` fails with "already exists" and nothing is overwritten. No test: the failure message says what happened, and the fix is to delete the draft and re-run.
- A user on ARM64 takes the x64 zip or the reverse: README says how to tell the machine's architecture (Task 4).
- Explorer marks extracted files as downloaded, so the first start shows SmartScreen: README says what the user sees and what to click (Task 4).
- A Windows App SDK update changes its license file while the copy in `licenses/` stays old: `RuntimeLicenseTests` compares the copies with the package version in `AgTerm.App.csproj` (Task 2).

---

### Task 1: Release version check

**Files:**
- Create: `tools/get-release-version.ps1`
- Test: `tests/AgTerm.Cli.Tests/ReleaseVersionTests.cs`

**Interfaces:**
- Produces: `pwsh -File tools/get-release-version.ps1 [-Tag <tag>]`. Without `-Tag` it prints the `<Version>` of `Directory.Build.props` (for example `0.2.0`) and exits 0. With `-Tag` it does the same when the tag equals `v<Version>`, and otherwise writes `tag <tag> does not match <Version> <version> in Directory.Build.props` to stderr and exits 1. It reads the props file of the current directory.

- [ ] **Step 1: Write the failing tests** in the fixture style of `VersionBumpCheckTests` (a temp folder with a `Directory.Build.props`, the script run with `pwsh -NoLogo -NoProfile -NonInteractive -File`):
  - `Prints_the_version_without_a_tag`: props `0.2.0`, no tag → exit 0, output trimmed is `0.2.0`.
  - `A_matching_tag_passes`: `-Tag v0.2.0` → exit 0, output `0.2.0`.
  - `A_tag_without_the_v_fails`: `-Tag 0.2.0` → exit 1, output contains `tag 0.2.0 does not match <Version> 0.2.0`.
  - `A_different_tag_fails`: `-Tag v0.2.1` → exit 1, output contains `tag v0.2.1 does not match <Version> 0.2.0`.
- [ ] **Step 2: Run** `dotnet test tests/AgTerm.Cli.Tests --filter "FullyQualifiedName~ReleaseVersionTests"`. Expected: FAIL, the script does not exist.
- [ ] **Step 3: Write the script.** Read `<Version>` with the same regex as `Get-AppVersion` in `tools/check-version-bump.ps1`. A missing `<Version>` throws `no <Version> in Directory.Build.props`.
- [ ] **Step 4: Run the tests again.** Expected: PASS.
- [ ] **Step 5: Commit** `Add the release version check`.

### Task 2: Runtime licenses in the published folder

The zip redistributes Microsoft runtime files: the .NET runtime (MIT), the Windows App SDK (Microsoft Software License Terms) and WebView2 (`WebView2Loader.dll`, `Microsoft.Web.WebView2.Core.dll`, BSD-style). The Windows App SDK terms allow redistribution of the files its NuGet package places beside the app (section 3.a.i) and ask that end users get terms that protect Microsoft at least as much (3.b.ii). Shipping the license text in the zip and pointing to it from THIRD-PARTY-NOTICES is how this plan meets that. This is not legal advice; the owner confirms the approach in the PR.

**Files:**
- Create: `licenses/dotnet-runtime-LICENSE.txt`, `licenses/dotnet-runtime-THIRD-PARTY-NOTICES.txt` (from `microsoft.netcore.app.runtime.win-x64/<sdk runtime version>/`), `licenses/windows-app-sdk-LICENSE.txt`, `licenses/windows-app-sdk-NOTICE.txt` (from `microsoft.windowsappsdk/1.8.260416003/`), `licenses/webview2-LICENSE.txt` (from `microsoft.web.webview2/<version in the publish output>/`). Copy the files byte for byte from the NuGet cache.
- Modify: `publish.proj` (copy `licenses\*` into `$(_OutDir)\licenses\`), `THIRD-PARTY-NOTICES.md` (one section per runtime, each pointing to its file under `licenses\`)
- Test: `tests/AgTerm.Xterm.Tests/DistributionNoticeTests.cs`, `tests/AgTerm.Xterm.Tests/RuntimeLicenseTests.cs`

**Interfaces:**
- Produces: the published folder has `licenses\` with the five files. Task 3 relies on it only through `publish.proj`.

- [ ] **Step 1: Write the failing tests.**
  - `DistributionNoticeTests.Publish_copies_the_runtime_licenses_into_a_licenses_folder`: `publish.proj` contains a `Copy` of `$(MSBuildThisFileDirectory)licenses\*` with `DestinationFolder="$(_OutDir)\licenses"`.
  - `DistributionNoticeTests.Third_party_notices_point_to_every_runtime_license`: `THIRD-PARTY-NOTICES.md` contains `## .NET runtime`, `## Windows App SDK`, `## WebView2`, and each file name under `licenses/` appears in it.
  - `RuntimeLicenseTests.The_windows_app_sdk_license_is_from_the_referenced_package`: reads the `Microsoft.WindowsAppSDK` version from `src/AgTerm.App/AgTerm.App.csproj`; when `%USERPROFILE%\.nuget\packages\microsoft.windowsappsdk\<version>\license.txt` exists, `licenses/windows-app-sdk-LICENSE.txt` equals it byte for byte. When the package is not in the cache the test returns without asserting (CI restores it, so CI always checks).
- [ ] **Step 2: Run** `dotnet test tests/AgTerm.Xterm.Tests --filter "FullyQualifiedName~DistributionNoticeTests|FullyQualifiedName~RuntimeLicenseTests"`. Expected: the new tests FAIL.
- [ ] **Step 3: Add the files, the `Copy` and the notices sections.** The existing test that counts `Permission is hereby granted, free of charge` (3 today) keeps its count: the new sections point to files and do not repeat the MIT text.
- [ ] **Step 4: Run the tests again.** Expected: PASS.
- [ ] **Step 5: Commit** `Ship the runtime licenses with the published app`.

### Task 3: The release workflow

**Files:**
- Create: `.github/workflows/release.yml`
- Test: `tests/AgTerm.Xterm.Tests/ReleaseWorkflowTests.cs`

**Interfaces:**
- Consumes: `tools/get-release-version.ps1` (Task 1), `publish.proj` with `RunnablePlatform` and `RunnableOutDir`.
- Produces: workflow artifacts `zip-x64` and `zip-arm64`, each one zip; on a tag, a draft release `v<version>` titled `agterm-win <version>` with both zips and `SHA256SUMS.txt`, and an attestation for each zip.

Shape of the workflow:

- `on`: `push: tags: ['v*']`, `pull_request` with `paths` `.github/workflows/release.yml`, `publish.proj`, `tools/get-release-version.ps1`, `licenses/**`, and `workflow_dispatch`.
- `concurrency`: `release-${{ github.ref }}`, `cancel-in-progress: false`.
- Job `build`, matrix `arch: x64` on `windows-latest` and `arch: arm64` on `windows-11-arm`, with `platform` `x64` / `ARM64`. Steps: checkout with `fetch-depth: 0`; `setup-dotnet` with `global-json-file`; on a tag, check that `github.sha` is an ancestor of `origin/main` (`git merge-base --is-ancestor`) and run the version script with `-Tag ${{ github.ref_name }}`; otherwise run it without `-Tag`; `dotnet build "publish.proj" "-p:RunnablePlatform=<platform>" "-p:RunnableOutDir=$env:RUNNER_TEMP\<zip folder>"`; the `PublishedCliTests` filter against that folder's `agtermctl.exe`, the same way `tests.yml` runs it; `Compress-Archive -Path <folder> -DestinationPath <zip>` so the zip holds the folder; `upload-artifact` as `zip-<arch>`, retention 14 days.
- Job `release`: `if: startsWith(github.ref, 'refs/tags/v')`, `needs: build`, `runs-on: ubuntu-latest`, job `permissions` `contents: write`, `id-token: write`, `attestations: write`. Steps: `download-artifact` with `pattern: zip-*` and `merge-multiple: true`; `sha256sum agterm-win-*.zip > SHA256SUMS.txt`; `attest-build-provenance` with `subject-path: agterm-win-*.zip`; `gh release create "$GITHUB_REF_NAME" --draft --verify-tag --generate-notes --title "agterm-win ${GITHUB_REF_NAME#v}" agterm-win-*.zip SHA256SUMS.txt` with `GH_TOKEN: ${{ github.token }}`.
- Pin the current major of each action at implementation time (on 2026-12-21: `checkout@v7`, `setup-dotnet@v6`, `upload-artifact@v7`, `download-artifact@v8`, `attest-build-provenance@v4`).

- [ ] **Step 1: Write the failing tests**, reading the file the way `CiTestGuardTests.ReadWorkflow` does, with line endings normalized:
  - `Every_workflow_uses_only_github_owned_actions`: in every file under `.github/workflows/`, every `uses:` value starts with `actions/`.
  - `The_release_runs_on_tags_and_on_pull_requests_that_touch_it`: contains `tags: ['v*']` and a `pull_request:` with `paths:` listing the four paths above.
  - `The_workflow_grants_only_read_access_by_default`: the top-level block is `permissions:\n  contents: read`.
  - `The_release_job_runs_only_for_a_tag_and_after_both_builds`: contains `if: startsWith(github.ref, 'refs/tags/v')`, `needs: build`, `git merge-base --is-ancestor` and `get-release-version.ps1 -Tag`.
  - `The_release_is_a_draft_with_attested_zips_and_sums`: contains `actions/attest-build-provenance@`, `subject-path: agterm-win-*.zip`, `sha256sum agterm-win-*.zip > SHA256SUMS.txt` and `gh release create "$GITHUB_REF_NAME" --draft --verify-tag --generate-notes`.
  - `Both_architectures_are_built_on_native_runners`: contains `windows-11-arm` and `-p:RunnablePlatform=`.
- [ ] **Step 2: Run** `dotnet test tests/AgTerm.Xterm.Tests --filter "FullyQualifiedName~ReleaseWorkflowTests"`. Expected: FAIL, the file does not exist.
- [ ] **Step 3: Write `release.yml`** in the shape above.
- [ ] **Step 4: Run the tests again.** Expected: PASS. `Every_workflow_uses_only_github_owned_actions` also passes for `tests.yml`.
- [ ] **Step 5: Commit** `Add the release workflow`.
- [ ] **Step 6: After the PR is open, check its run.** Both `build` jobs pass and the `release` job is skipped. Download `zip-x64`, extract it outside the repository and start the app with its own `AGTERM_STATE_DIR` (skill agterm-win-verify), never in the owner's working app. `licenses\`, `LICENSE` and `THIRD-PARTY-NOTICES.md` are in the folder. The ARM64 zip is checked by its job passing, unless an ARM64 machine is at hand.

### Task 4: README and version

**Files:**
- Modify: `README.md` (Status line; Quick start becomes "Install" for the zip and "Build from source" for the current text), `Directory.Build.props` (`0.2.0`)
- Move: this plan to `docs/plans/completed/`

- [ ] **Step 1: Write the README text.** Status: `used daily by the author. Download a build from [Releases](https://github.com/Dis1092006/agterm-win/releases), or build it from source.` The Install section says, in this order:
  - Pick the zip by `$env:PROCESSOR_ARCHITECTURE`: `AMD64` takes x64, `ARM64` takes arm64.
  - Check the download: `gh attestation verify "agterm-win-0.2.0-x64.zip" -R "Dis1092006/agterm-win"`. It shows that the zip was built by this repository's workflow from a commit on `main`. `Get-FileHash` and `SHA256SUMS.txt` check the file without `gh`.
  - Extract it anywhere and start `agterm-win.exe`. Keep the folder together.
  - The build is not signed. Windows shows "Windows protected your PC" on the first start: More info, then Run anyway.
  - Then the Help menu installers and the restart settings, as in the current Quick start.
  The current build steps stay under "Build from source", unchanged.
- [ ] **Step 2: Set `<Version>` to `0.2.0`, move the plan, run** `dotnet test tests/AgTerm.Xterm.Tests --filter "FullyQualifiedName~DistributionNoticeTests|FullyQualifiedName~ReleaseWorkflowTests|FullyQualifiedName~ProductIdentityTests"`. Expected: PASS.
- [ ] **Step 3: Commit** `Describe the release download in README and raise the version to 0.2.0`.

### After the merge (owner)

1. Check that the last `Tests` run on the merge commit in `main` is green. Every pull request passed `test` before its merge, but two merges in a row are tested together only by that run.
2. Tag the merge commit and push the tag: `git tag v0.2.0 <merge sha>`, `git push origin v0.2.0`. The ruleset protects `main` only, so a tag push is allowed.
3. Wait for the run: two builds, then the release job. Open the draft release. For the first release the generated notes list every pull request since the start; replace them with a short note.
4. `gh attestation verify` on one downloaded zip, then publish the draft.
5. Optional: a tag ruleset for `v*` that blocks deletion and updates, so a published tag cannot move.

## Open questions

- Is shipping the Windows App SDK license text in the zip enough for its section 3.b.ii, or should README also say that using the app means accepting those terms? The plan does the first only.
