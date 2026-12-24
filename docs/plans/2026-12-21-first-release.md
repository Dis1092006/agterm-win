# First GitHub Release Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A pushed tag `v0.2.0` builds x64 and ARM64 zips of the app in GitHub Actions, attests them, and leaves a draft release with the zips and their SHA256 sums for the owner to publish.

**Architecture:** A new workflow `.github/workflows/release.yml` runs `publish.proj` on a native runner per architecture, tests the published `agtermctl.exe`, and zips the output. On a tag it also attests the zips with `actions/attest-build-provenance` and creates a draft release with `gh release create`. A pull request that touches the release files runs the same build without the release, so the ARM64 app publish is proven before the first tag.

**Tech Stack:** GitHub Actions (GitHub-owned actions only), PowerShell 7, MSBuild (`publish.proj`), xUnit source-pinning tests.

**Spec:** this plan. The decisions come from the owner discussion of 2026-12-21: zip plus attestation plus SHA256, no installer, no code signing, no winget yet, version 0.2.0, the build from source stays in README. The license decision of 2026-12-22: full open source and Microsoft notices, `MICROSOFT-TERMS.txt` in the zip, one notice in README and in the release notes; no first-run dialog, no Microsoft Store for now. The review of 2026-12-24 (an outside maintainer's advice, accepted by the owner): a fixed folder name inside the zip so an update keeps every stored path, Update and Uninstall in README, a start check of the app on both architectures in CI, Smart App Control in README, the terms notice at the end of README's Install and of the notes, release notes written by hand with Known issues, and a feature freeze before the tag.

## Global Constraints

- Only actions owned by GitHub: the repository allows `github_owned_allowed` and nothing else. Every `uses:` starts with `actions/`.
- The workflow-level `permissions` stay `contents: read`. Only the release job gets `contents: write`, `id-token: write` and `attestations: write`.
- The release is created as a draft (`--draft`). Publishing it is the owner's action.
- The tag is `v` plus `<Version>` from `Directory.Build.props`, and it must point at a commit on `main`.
- Zip names: `agterm-win-<version>-x64.zip` and `agterm-win-<version>-arm64.zip`. Each holds one top folder named `agterm-win`, the same in every version: the user Path entry of Install Command Line Tool and the agent status hooks store the full path of `agtermctl.exe`, and a new version extracted in the same place keeps them valid.
- The sums file is `SHA256SUMS.txt`, lines in the `sha256sum` format: `<lowercase hex>  <file name>`.
- Every zip carries `LICENSE`, `THIRD-PARTY-NOTICES.md`, `MICROSOFT-TERMS.txt` and `licenses\` at its top folder.
- The terms notice, the same text in README and in the release notes: `Before using or redistributing the bundled Microsoft SDK files, read and agree to [the Microsoft component terms](<URL of MICROSOFT-TERMS.txt>). If you do not agree, do not use or redistribute those files. These terms do not change the MIT license for agterm-win.` It is the last paragraph of README's Install section and of the release notes, not the first: a reader learns what the app is before the legal text.
- The release notes are written by hand in `docs/release-notes/v<version>.md` and reviewed in the pull request that raises the version. The workflow appends the terms notice and does not generate a list of pull requests.
- System requirements say only what was checked: Windows 11, x64. ARM64 is "starts in CI, not tested on a device". Windows 10 is not promised. README and CONTRIBUTING say the same.
- Public texts call the app "a terminal for Windows", never "Windows terminal": Microsoft has a product of that name.
- Three pull requests: Tasks 1-2 (licenses), Task 3 (workflow), Task 4 (README, notes, version). The first two raise `<Version>` by one patch as every PR does; Task 4 sets `0.2.0`. The plan travels in the first PR and moves to `docs/plans/completed/` in the third.
- Text in README follows the owner's English rules: short sentences, no em dashes.

## Review Focus

- A tag pushed on a commit that is not on `main`, or a tag that differs from `<Version>`: the workflow fails before it builds, and nothing is uploaded. Pinned by `ReleaseVersionTests` (Task 1) and `ReleaseWorkflowTests.The_release_job_runs_only_for_a_tag_and_after_both_builds` (Task 3).
- A second run for the same tag, when the draft already exists: `gh release create` fails with "already exists" and nothing is overwritten. No test: the failure message says what happened, and the fix is to delete the draft and re-run.
- A user on ARM64 takes the x64 zip or the reverse: README says how to tell the machine's architecture (Task 4).
- Explorer marks extracted files as downloaded, so the first start shows SmartScreen: README says what the user sees and what to click (Task 4). With Smart App Control on, Windows blocks the unsigned app and offers no way to allow it: README says so and does not advise turning the protection off (Task 4).
- A user updates by extracting the new zip next to the old one: the Path entry and the hooks still point at the old folder, so an old `agtermctl` answers. The fixed folder name and README's Update steps (Quit, delete the old folder, extract the new one in the same place) prevent it (Tasks 3, 4).
- The ARM64 app does not start, while its `agtermctl` tests pass: the start check runs the app itself on both runners (Task 3).
- A Windows App SDK or WebView2 update changes its license file while the copy in `licenses/` stays old: `RuntimeLicenseTests` compares the copies with the package versions the build restores (Task 2).
- A .NET servicing release lands before the tag: the runner publishes a newer runtime, `msquic.dll` or SDK projections than `THIRD-PARTY-NOTICES.md` names, and the runtime notices file changes between patches. `tools/check-runtime-notices.ps1` compares them with the published folder in every `build` run (Task 3).
- A DLL in the zip that no notice covers, for example a new transitive package: Task 3 Step 6 lists both zips and matches every non-agterm DLL to a section of `THIRD-PARTY-NOTICES.md`.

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

### Task 2: Licenses and Microsoft terms in the published folder

The zip redistributes the .NET runtime, the Windows App SDK 2.7.2 (WinUI and its Base, Foundation and InteractiveExperiences packages), the Windows SDK projections (`Microsoft.Windows.SDK.NET.dll`, `WinRT.Runtime.dll`), WebView2, Markdig and System.CommandLine. Each license file goes into `licenses\`, and `THIRD-PARTY-NOTICES.md` has a section per component that names its version, its license and its file. `MICROSOFT-TERMS.txt` covers the two Microsoft SDKs whose terms ask that end users agree to protective terms.

**Files:**
- Create in `licenses/`, each copied byte for byte from the source named:
  - `windows-app-sdk-license.txt` from `microsoft.windowsappsdk.winui/2.7.2/license.txt` in the NuGet cache. The Base, Foundation and InteractiveExperiences packages carry the same file.
  - `windows-app-sdk-winui-NOTICE.txt` and `windows-app-sdk-base-NOTICE.txt` from `NOTICE.txt` of `microsoft.windowsappsdk.winui/2.7.2/` and `microsoft.windowsappsdk.base/2.7.2/`. The two differ; Foundation and InteractiveExperiences have none.
  - `webview2-LICENSE.txt` and `webview2-NOTICE.txt` from `microsoft.web.webview2/1.0.3719.77/`.
  - `dotnet-runtime-LICENSE.txt` and `dotnet-runtime-THIRD-PARTY-NOTICES.txt` from `microsoft.netcore.app.runtime.win-x64/<runtime version of the publish output>/`. Compare them with the same files of `microsoft.netcore.app.runtime.win-arm64`; if they differ, ship both with an `-x64` / `-arm64` suffix.
  - `windows-sdk-license.txt`: the text of https://aka.ms/WinSDKLicenseURL, the `licenseUrl` of `Microsoft.Windows.SDK.NET.Ref` 10.0.26100.57. The first line names the URL and the date it was taken.
  - `markdig-LICENSE.txt` from `license.txt` of xoofx/markdig at `56e9c238`, the commit in the Markdig 1.4.0 nuspec.
  - `System.CommandLine-LICENSE.txt` from the command-line-api license in dotnet/dotnet at `f7d90799`, the commit in the System.CommandLine 2.0.10 nuspec.
  - `msquic-LICENSE.txt` from `LICENSE` of microsoft/msquic at the version of `msquic.dll` in the publish output. The .NET notices name MsQuic without its full license text.
  - `Apache-2.0.txt` from https://www.apache.org/licenses/LICENSE-2.0.txt. The .NET notices refer to it without printing it.
- Create: `MICROSOFT-TERMS.txt` at the repository root, with this text:

  > These terms apply only to the Microsoft redistributable files in this folder that come from the Windows App SDK and the Windows SDK projections (`Microsoft.Windows.SDK.NET.dll`, `WinRT.Runtime.dll`). You may use them on Windows as part of agterm-win. You agree to the Microsoft Software License Terms for each component: Windows App SDK (`licenses\windows-app-sdk-license.txt`) and Windows SDK projections (`licenses\windows-sdk-license.txt`). Those terms are incorporated here for the respective files. Microsoft is an intended beneficiary of these protections.
  >
  > Keep all notices. Do not distribute these files separately. Before redistributing them with agterm-win, agree to the applicable distribution requirements and restrictions, and require your distributors and external end users to agree to terms at least as protective of the files and Microsoft. These conditions do not limit rights you have independently under applicable law or separate open source licenses.
  >
  > Microsoft provides these components as is. The attached terms include warranty disclaimers, limits on damages and, for US users of the Windows App SDK, binding individual arbitration and a class action waiver. If you disagree, do not use or redistribute the affected files.

- Modify: `publish.proj` (copy `licenses\*` into `$(_OutDir)\licenses\` and `MICROSOFT-TERMS.txt` into `$(_OutDir)\`), `THIRD-PARTY-NOTICES.md` (the introduction becomes `The MIT license in LICENSE covers the original agterm-win code. The following components keep their own licenses. For the Microsoft SDK files in the release zip, see MICROSOFT-TERMS.txt.`; new sections `## .NET runtime`, `## Windows App SDK`, `## Windows SDK projections`, `## WebView2`, `## Markdig`, `## System.CommandLine`, each one line: component and version, license name, file under `licenses\`; the .NET section also points to `msquic-LICENSE.txt` and `Apache-2.0.txt`), `Directory.Build.props` (`<Copyright>Copyright (c) 2026 Dmitry Samsonov</Copyright>`: the About dialog shows it already, the exe file properties do not)
- Test: `tests/AgTerm.Xterm.Tests/DistributionNoticeTests.cs`, `tests/AgTerm.Xterm.Tests/RuntimeLicenseTests.cs`

**Interfaces:**
- Produces: the published folder has `MICROSOFT-TERMS.txt` and `licenses\` with the twelve files. Task 3 relies on it only through `publish.proj`; Task 4 links to `MICROSOFT-TERMS.txt`.

- [ ] **Step 1: Write the failing tests.**
  - `DistributionNoticeTests.Publish_copies_the_licenses_and_the_microsoft_terms`: `publish.proj` contains a `Copy` of `$(MSBuildThisFileDirectory)licenses\*` with `DestinationFolder="$(_OutDir)\licenses"` and a `Copy` of `MICROSOFT-TERMS.txt` into `$(_OutDir)`.
  - `DistributionNoticeTests.Third_party_notices_point_to_every_license_file`: `THIRD-PARTY-NOTICES.md` contains the six section headings above, and the name of every file under `licenses/` appears in it.
  - `DistributionNoticeTests.Microsoft_terms_name_both_sdk_licenses`: `MICROSOFT-TERMS.txt` exists and contains `licenses\windows-app-sdk-license.txt` and `licenses\windows-sdk-license.txt`, and both files exist.
  - `DistributionNoticeTests.The_executables_carry_the_copyright`: `Directory.Build.props` contains `<Copyright>Copyright (c) 2026 Dmitry Samsonov</Copyright>`.
  - `RuntimeLicenseTests.Copied_licenses_match_the_restored_packages`: runs the same restore as `AppPackageReferenceTests` (move it into a shared helper) and reads the `Microsoft.WindowsAppSDK.WinUI` and `Microsoft.Web.WebView2` versions from `artifacts/obj/AgTerm.App/project.assets.json`; `licenses/windows-app-sdk-license.txt` equals `license.txt` of that WinUI package, and `licenses/webview2-LICENSE.txt` equals `LICENSE.txt` of that WebView2 package, byte for byte.
- [ ] **Step 2: Run** `dotnet test tests/AgTerm.Xterm.Tests -m:1 --filter "FullyQualifiedName~DistributionNoticeTests|FullyQualifiedName~RuntimeLicenseTests"`. Expected: the new tests FAIL.
- [ ] **Step 3: Add the files, the copies, the notices sections and the copyright.** The existing test that counts `Permission is hereby granted, free of charge` (3 today) keeps its count: the new sections point to files and do not repeat the MIT text.
- [ ] **Step 4: Run the tests again.** Expected: PASS.
- [ ] **Step 5: Commit** `Ship the licenses and the Microsoft component terms with the published app`.

### Task 3: The release workflow

**Files:**
- Create: `.github/workflows/release.yml`, `tools/check-app-starts.ps1`, `tools/check-runtime-notices.ps1`
- Test: `tests/AgTerm.Xterm.Tests/ReleaseWorkflowTests.cs`; the start script is proven by the PR run (Step 6), not by a unit test

**Interfaces:**
- Consumes: `tools/get-release-version.ps1` (Task 1), `publish.proj` with `RunnablePlatform` and `RunnableOutDir`.
- Produces: workflow artifacts `zip-x64` and `zip-arm64`, each one zip; on a tag, a draft release `v<version>` titled `agterm-win <version>` with both zips and `SHA256SUMS.txt`, and an attestation for each zip.

Shape of the workflow:

- `on`: `push: tags: ['v*']`, `pull_request` with `paths` `.github/workflows/release.yml`, `publish.proj`, `tools/get-release-version.ps1`, `tools/check-app-starts.ps1`, `tools/check-runtime-notices.ps1`, `licenses/**`, `THIRD-PARTY-NOTICES.md`, `MICROSOFT-TERMS.txt`, `docs/release-notes/**`, and `workflow_dispatch`.
- `concurrency`: `release-${{ github.ref }}`, `cancel-in-progress: false`.
- Job `build`, matrix `arch: x64` on `windows-latest` and `arch: arm64` on `windows-11-arm`, with `platform` `x64` / `ARM64`. Steps: checkout with `fetch-depth: 0`; `setup-dotnet` with `global-json-file`; on a tag, check that `github.sha` is an ancestor of `origin/main` (`git merge-base --is-ancestor`) and run the version script with `-Tag ${{ github.ref_name }}`; otherwise run it without `-Tag`; `dotnet build "publish.proj" "-p:RunnablePlatform=<platform>" "-p:RunnableOutDir=$env:RUNNER_TEMP\agterm-win"`; the `PublishedCliTests` filter against that folder's `agtermctl.exe`, the same way `tests.yml` runs it; the start check `pwsh -File tools/check-app-starts.ps1 -AppDir "$env:RUNNER_TEMP\agterm-win"`; `Compress-Archive -Path "$env:RUNNER_TEMP\agterm-win" -DestinationPath <zip>` so the zip holds the folder; `upload-artifact` as `zip-<arch>`, retention 14 days.
- Job `release`: `if: startsWith(github.ref, 'refs/tags/v')`, `needs: build`, `runs-on: ubuntu-latest`, job `permissions` `contents: write`, `id-token: write`, `attestations: write`. Steps: checkout first (`sparse-checkout: docs/release-notes`), because a checkout empties the workspace and would delete files downloaded before it; `download-artifact` with `pattern: zip-*` and `merge-multiple: true`; `sha256sum agterm-win-*.zip > SHA256SUMS.txt`; `attest-build-provenance` with `subject-path: agterm-win-*.zip`; `notes.md` is `docs/release-notes/${GITHUB_REF_NAME}.md` from that checkout, followed by an empty line and the terms notice (Global Constraints), with the URL `https://github.com/${GITHUB_REPOSITORY}/blob/${GITHUB_REF_NAME}/MICROSOFT-TERMS.txt`; a missing notes file fails the job with `no release notes: docs/release-notes/<tag>.md`; `gh release create "$GITHUB_REF_NAME" --draft --verify-tag --notes-file notes.md --title "agterm-win ${GITHUB_REF_NAME#v}" agterm-win-*.zip SHA256SUMS.txt` with `GH_TOKEN: ${{ github.token }}`.
- `tools/check-runtime-notices.ps1 -AppDir <folder>`, run in `build` right after the publish: the .NET runtime, `msquic.dll` and the Windows SDK projections come from whatever SDK `setup-dotnet` installs (`global.json` rolls forward), so their versions are known only here. It reads the runtime version from `includedFrameworks` of `<folder>\agterm-win.runtimeconfig.json` and the `Microsoft.Windows.SDK.NET.Ref` version from `downloadDependencies` of `artifacts\obj\AgTerm.App\project.assets.json` (the dll's own file version differs from the package version), and fails with `licenses\<file> differs from runtime <version>` when `licenses\dotnet-runtime-LICENSE.txt` or `licenses\dotnet-runtime-THIRD-PARTY-NOTICES.txt` differs byte for byte from `LICENSE.TXT` / `THIRD-PARTY-NOTICES.TXT` of `microsoft.netcore.app.runtime.win-<arch>/<version>` in the NuGet cache, and with `THIRD-PARTY-NOTICES.md does not name <what> <version>` when the notices do not contain the runtime version, the product version of `msquic.dll` (the part before `.` after the third number, for example `2.5.12`) or that `Microsoft.Windows.SDK.NET.Ref` version. A failure means: copy the new files, update the versions in the notices, and commit before the tag.
- `tools/check-app-starts.ps1 -AppDir <folder>`: starts `<folder>\agterm-win.exe` with every `AGTERM_*` variable removed, `AGTERM_STATE_DIR` and `WEBVIEW2_USER_DATA_FOLDER` set to fresh folders under `$env:RUNNER_TEMP` (or `$env:TEMP`); polls `<folder>\agtermctl.exe tree --socket "<state dir>\agterm.sock"` until it exits 0, for at most 90 seconds. Either way it then stops the pid it started (`quit` is a keymap action with no wire command, and a clean exit is not what the check proves). It exits 0 when `tree` answered; otherwise it prints `the app did not answer within 90 s` and exits 1. If the hosted runner cannot show a WinUI window at all (the x64 check fails while the same zip starts locally), drop the check for both architectures and say in the PR and in the Known issues that ARM64 was never started.
- Pin the current major of each action at implementation time (on 2026-12-21: `checkout@v7`, `setup-dotnet@v6`, `upload-artifact@v7`, `download-artifact@v8`, `attest-build-provenance@v4`).

- [ ] **Step 1: Write the failing tests**, reading the file the way `CiTestGuardTests.ReadWorkflow` does, with line endings normalized:
  - `Every_workflow_uses_only_github_owned_actions`: in every file under `.github/workflows/`, every `uses:` value starts with `actions/`.
  - `The_release_runs_on_tags_and_on_pull_requests_that_touch_it`: contains `tags: ['v*']` and a `pull_request:` with `paths:` listing the nine paths above.
  - `The_workflow_grants_only_read_access_by_default`: the top-level block is `permissions:\n  contents: read`.
  - `The_release_job_runs_only_for_a_tag_and_after_both_builds`: contains `if: startsWith(github.ref, 'refs/tags/v')`, `needs: build`, `git merge-base --is-ancestor` and `get-release-version.ps1 -Tag`.
  - `The_release_is_a_draft_with_attested_zips_and_sums`: contains `actions/attest-build-provenance@`, `subject-path: agterm-win-*.zip`, `sha256sum agterm-win-*.zip > SHA256SUMS.txt` and `gh release create "$GITHUB_REF_NAME" --draft --verify-tag --notes-file notes.md`, and does not contain `--generate-notes`.
  - `The_release_notes_are_the_written_file_and_then_the_terms_notice`: contains `docs/release-notes/${GITHUB_REF_NAME}.md`, `no release notes: docs/release-notes/`, `read and agree to [the Microsoft component terms]` and `/blob/${GITHUB_REF_NAME}/MICROSOFT-TERMS.txt`, and the notes file is written to `notes.md` before the terms notice.
  - `The_build_checks_the_runtime_notices_against_the_publish`: contains `tools/check-runtime-notices.ps1 -AppDir`.
  - `Both_architectures_are_built_on_native_runners_and_started`: contains `windows-11-arm`, `-p:RunnablePlatform=`, `RunnableOutDir=$env:RUNNER_TEMP\agterm-win` and `tools/check-app-starts.ps1`.
- [ ] **Step 2: Run** `dotnet test tests/AgTerm.Xterm.Tests --filter "FullyQualifiedName~ReleaseWorkflowTests"`. Expected: FAIL, the file does not exist.
- [ ] **Step 3: Write `release.yml`** in the shape above.
- [ ] **Step 4: Run the tests again.** Expected: PASS. `Every_workflow_uses_only_github_owned_actions` also passes for `tests.yml`.
- [ ] **Step 5: Commit** `Add the release workflow`.
- [ ] **Step 6: After the PR is open, check its run.** Both `build` jobs pass, including the start check, and the `release` job is skipped. If the start check fails on x64, start the same zip locally (skill agterm-win-verify): it starts there → the runner cannot show the window, follow the fallback under the script's description; it does not start → a real defect, fix it first. Download `zip-x64`, extract it outside the repository and start the app with its own `AGTERM_STATE_DIR` (skill agterm-win-verify), never in the owner's working app. `licenses\`, `LICENSE`, `THIRD-PARTY-NOTICES.md` and `MICROSOFT-TERMS.txt` are in the folder. List both zips recursively and match every DLL that is not agterm's own to a section of `THIRD-PARTY-NOTICES.md`; a DLL with no section is a finding for Task 2. The ARM64 zip is not started, unless an ARM64 machine is at hand.

### Task 4: README and version

**Files:**
- Create: `docs/release-notes/v0.2.0.md`
- Modify: `README.md` (Status line; requirements; Quick start becomes "Install" for the zip and "Build from source" for the current text; Update and Uninstall; the terms notice; the trademark line), `CONTRIBUTING.md` (requirements line), `Directory.Build.props` (`0.2.0`)
- Move: this plan to `docs/plans/completed/`
- Test: `tests/AgTerm.Xterm.Tests/DistributionNoticeTests.cs`

- [ ] **Step 1: Write the failing test** `DistributionNoticeTests.Release_notes_have_known_issues_and_no_terms_notice`: `docs/release-notes/` has at least one `v*.md`, and each has a `## Known issues` heading and does not contain `the Microsoft component terms` (the workflow appends it). It fails until Step 3. Not every version gets notes: the version rises in every PR, and a missing file for a tag is caught by the release job.
- [ ] **Step 2: Write the README text.** Status: `Early release, used daily by the author. Download a build from [Releases](https://github.com/Dis1092006/agterm-win/releases), or build it from source.` Requirements: Windows 11 on x64; the ARM64 build starts in CI and was not tested on a device; Windows 10 is not tested. CONTRIBUTING's requirements line says the same for running the app. The Install section says, in this order:
  - Pick the zip by `$env:PROCESSOR_ARCHITECTURE`: `AMD64` takes x64, `ARM64` takes arm64.
  - Extract it anywhere and start `agterm-win\agterm-win.exe`. Keep the folder together.
  - The build is not signed. Windows shows "Windows protected your PC" on the first start: More info, then Run anyway. With Smart App Control on, Windows blocks the app and has no way to allow it; build from source instead. No advice to turn the protection off.
  - Then the Help menu installers and the restart settings, as in the current Quick start.
  - Check the download (optional): `gh attestation verify "agterm-win-0.2.0-x64.zip" -R "Dis1092006/agterm-win"`. It shows that the zip was built by this repository's release workflow. `Get-FileHash` and `SHA256SUMS.txt` check the file without `gh`.
  - Last: the terms notice from Global Constraints, linking `MICROSOFT-TERMS.txt` on `main`.

  Update: Menu ▸ Quit (it keeps the windows for the next launch), delete the old `agterm-win` folder, extract the new zip in the same place. Extracting over the old folder can leave old DLLs behind. Uninstall: Quit, delete the folder; what stays and how to remove it: the user Path entry (Install Command Line Tool), the hooks in the agent settings (Install Agent Status Hooks) and the skill folders (Install Agent Skill), with the folders the README already names, and `~\.agterm-win` with the sessions and settings. Watch > Custom > Releases is how to hear about new versions. The current build steps stay under "Build from source", unchanged. The last line of README: `Microsoft and Windows are trademarks of the Microsoft group of companies. Microsoft does not sponsor or endorse agterm-win.`
- [ ] **Step 3: Write `docs/release-notes/v0.2.0.md`**, 15-25 lines, in the owner's English rules:
  - What it is, in two sentences: an unofficial reimplementation of agterm for Windows; agterm's `agtermctl` scripts, `AGTERM_*` variables and keymap work unchanged.
  - What works: at most seven grouped lines, each checked in the app at the tagged commit, not taken from upstream's site: workspaces, sessions and splits; agent status for Claude Code, Codex, Copilot CLI and Pi; the control API; overlays, pages and file viewers; companions; quick terminal, scratch and dashboard; themes and keymap.
  - Not yet: one line naming the upstream features the port does not have, checked against the code when written (candidates: remote sessions and agterm-server, Live sessions, the phone app, snooze, update check).
  - Install: one line linking README's Install section.
  - `## Known issues`: #114 (blank view after a GPU driver reset), #113 (hotkeys after Reload terminal view), the build is not signed, ARM64 not tested on a device. Re-check which of them are still open on the day of the PR.
- [ ] **Step 4: Set `<Version>` to `0.2.0`, move the plan, run** `dotnet test tests/AgTerm.Xterm.Tests --filter "FullyQualifiedName~DistributionNoticeTests|FullyQualifiedName~ReleaseWorkflowTests|FullyQualifiedName~ProductIdentityTests"`. Expected: PASS.
- [ ] **Step 5: Commit** `Describe the release download in README, add the 0.2.0 release notes and raise the version`.

### Task 5: "a terminal for Windows" in the skill and the plugin manifests

A separate small PR, before or after the release. It does not block Tasks 1-4.

**Files:**
- Modify: `plugins/agterm/skills/agterm/SKILL.md` (lines 4 and 34), `plugins/agterm/.claude-plugin/plugin.json`, `plugins/agterm/.codex-plugin/plugin.json` (`description`, `shortDescription`), `.claude-plugin/marketplace.json` (both descriptions): "Windows terminal" becomes "terminal for Windows". The plugin version goes up in all three manifests; the app version goes up in `Directory.Build.props`.
- Test: `tests/AgTerm.Cli.Tests/SkillTextTests.cs`

- [ ] **Step 1: Write the failing test** `SkillTextTests.Public_descriptions_do_not_say_windows_terminal`: none of the five files contains `Windows terminal` (case-insensitive).
- [ ] **Step 2: Run** `dotnet test tests/AgTerm.Cli.Tests --filter "FullyQualifiedName~SkillTextTests"`. Expected: FAIL on the five files.
- [ ] **Step 3: Change the wording and the versions.**
- [ ] **Step 4: Run the tests again.** Expected: PASS, including the check that the three plugin versions are equal.
- [ ] **Step 5: Commit** `Call agterm-win a terminal for Windows in the skill and the plugin manifests`.

### Before the tag (owner)

Feature freeze from 2026-12-24 (app 0.1.181): until the tag, only fixes and the release PRs go into `main`.

1. After the Task 3 PR run, work 3-7 days on the `zip-x64` artifact of the latest release run, not on a local build. This switch of the working app is the owner's own step.
2. Start the zip on a clean machine: Windows Sandbox (turn it on in Windows Features first) or another computer, with the zip downloaded by a browser there, so the file carries the downloaded mark and SmartScreen shows. Follow README word for word, also without the .NET SDK, PowerShell 7 and agents installed.
3. Display scale 150%, and two monitors with different scales if at hand.
4. A WSL session: `wsl` as a session command starts, takes keys and colors, and comes back after a restart. Agent status from inside WSL is not expected to work (the hooks and `agtermctl` live on the Windows side); if it does not, it goes into Known issues.
5. Turn on immutable releases in the repository settings. A published release then cannot change its files or move its tag; a fix is a new version.

### After the merge (owner)

1. Check that the last `Tests` run on the merge commit in `main` is green. Every pull request passed `test` before its merge, but two merges in a row are tested together only by that run.
2. Tag the merge commit and push the tag: `git tag v0.2.0 <merge sha>`, `git push origin v0.2.0`. The ruleset protects `main` only, so a tag push is allowed.
3. Wait for the run: two builds with the start check, then the release job. Open the draft release and read the notes: the written file, then the terms notice.
4. `gh attestation verify` on one downloaded zip, then publish the draft.
5. The `release` job runs for the first time on the real tag, because pull requests skip it. If it fails, nothing is published: delete the draft and the tag, fix in a PR, tag again.
6. Post the release link as a reply in the Show and tell discussion (umputun/agterm#892), not as a new post. Wider announcements one or two weeks later, after the first fixes.
