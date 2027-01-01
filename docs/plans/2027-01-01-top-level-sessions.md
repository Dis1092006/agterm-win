# Top-level sessions Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Sessions can live outside every named workspace, at the top of the sidebar, as upstream #1069 (`078c2829`) does: `session new --workspace root`, `session move root`, the action `new_root_session`, a `root: true` node in `tree`, `WorkspaceSnapshot.root`, and the last named workspace can be deleted.

**Architecture:** Each window's store holds one implicit root container: an ordinary `Workspace` with `IsRoot == true`, kept LAST in `AppStore.Workspaces` and shown FIRST. Keeping it last leaves every index over named workspaces unchanged (`workspace.move`, Recent Closed placement). Session lookups and session mutations include the root; every operation on one named workspace excludes it, also when it resolves the root by id.

**Tech Stack:** .NET 10, xUnit, WinUI 3 (sidebar only).

**Spec:** upstream `078c2829` in `C:\git\github\umputun\agterm` (`git -C C:\git\github\umputun\agterm show 078c2829:<path>`), in particular `docs/plans/completed/20261120-top-level-sessions.md`, `agtermCore/Sources/agtermCore/AppStore+Root.swift` and `agtermCore/Tests/agtermCoreTests/AppStoreRootTests.swift` at that commit (later upstream commit #1208 cut that test file down to 2 tests; port the `078c2829` version). Catalog entry: `docs/upstream/delta-c63e5158-to-v0.51.1.md` section 6. The v0.51.1 code is the same as `078c2829` for everything below, except `workspace new --after/--before` (#1437), which the port does not have.

## Decisions

- One plan, three PRs:
  - **(a)** model, snapshot, `tree`, refusals, deleting the last workspace, `root` on `session.new` and `session.move`, `new_root_session`, CLI output and help, `parity/adopted.json`, skill text and plugin version. Tasks 1 to 6.
  - **(b)** the sidebar block, drag into the root gap, Move to, menus disabled on the root, title bar. Tasks 7 to 9.
  - **(c)** Recent Closed and undo with the root, and a new window from a root session. Tasks 10 and 11.
- Every PR raises `<Version>` in `Directory.Build.props` (0.3.4 on `833be499`) by one patch step over what `main` has at that time. PR (a) also raises the plugin version in `plugins/agterm/.claude-plugin/plugin.json`, `plugins/agterm/.codex-plugin/plugin.json` and the plugin entry of `.claude-plugin/marketplace.json` (0.2.5 on `833be499`). PR (b) and (c) touch the skill only if their task says so.
- The PR of Task 11 moves this plan to `docs/plans/completed/`.
- Windows-only `workspace.theme` and `workspace.icon` refuse the root with upstream's string.
- `tree`'s workspace `active` keeps the port's rule (the selected session's workspace). Upstream #436 moved it to `currentWorkspaceID`; that change is out of scope.
- The remote window, zmx, agterm-server, catalog and iPhone parts of `078c2829` are out of scope. The port has none of them.
- Each task starts from failing tests. Upstream tests are ported by name where they fit (PascalCase, same words).

## Global Constraints

- Refusal string, verbatim: `top-level sessions are not a workspace`.
- Wire target for the root: `root`. Label a person reads: `Top-Level Sessions`. The root's `Name` is `""`.
- `tree` workspace node field order: `id, name, active, focused, collapsed, tint, tintOn, root, sessions`, then the Windows-only `theme, icon`. `root` is `true` on the root and absent (not `false`, not `null`) on a named workspace.
- The root node comes LAST in `tree.workspaces`, because the tree maps storage order.
- `WorkspaceSnapshot` JSON order: `id, name, sessions, collapsed, tint, root`, then the Windows-only `theme, icon`. `root` is written only as `true`; decoding is lossy (a non-bool reads as absent).
- `new_root_session`: no default chord, upstream or Windows. Title `New Top-Level Session`.
- The old error `cannot delete last workspace` is gone from `workspace.delete`. `cannot delete last window` stays.
- `RootLabel` and `RootTarget` live on `ControlWorkspaceNode` as `public const string`, as upstream's statics do.
- Run one test project at a time, with `-m:1` and narrow `--filter`s while iterating (the owner's machine stutters under full runs).

## Review Focus

1. A window file written before this change (no `root` key) loads, gets an empty root, and saves it at once; loading it again gives the same root id. Test: Task 4, `APreRootWindowFileGainsARootPersistedAtLoad`.
2. After `workspace.delete` of the last named workspace, `session.new` with no `--workspace` lands in the root and the selection is sane: a root session if one exists, else none. Test: Task 5, `TheLastNamedWorkspaceIsDeletedLeavingTheRoot`.
3. `root` without `--window` goes to the frontmost window, and never to a cross-window id match. With `--window` it names that window's root. Test: Task 5, `TheRootLiteralGoesToTheFrontmostWindowOrTheNamedOne`.
4. A reopened or undone named workspace lands before the root, so the root stays last. Test: Task 1, `ReopeningAClosedWorkspacePlacesItBeforeTheRoot` and `UndoingAWorkspaceRemovalPlacesItBeforeTheRoot`.
5. A hand-edited snapshot with two `root: true` entries folds into one root with all sessions and keeps the selection. Test: Task 1, `RestoreFoldsASecondRootBeforeRepairingTheSelection`.

## Which loads save the created root (upstream's open question)

Upstream saves a root created at load only when the window file decoded or did not exist, so an undecodable file survives byte for byte (`WindowLibraryTests.anUndecodableWindowFileSurvivesTheLoadByteForByte`). The port cannot and need not make that distinction here:

- `PersistenceStore.Load` (`src/AgTerm.Core/Model/PersistenceStore.cs:81-95`) maps a missing file, an unreadable file, corrupt JSON and a version mismatch to the same empty snapshot. The caller cannot tell them apart.
- Every local window load already saves. `LiveWindowHost`'s constructor (`src/AgTerm.Xterm/LiveWindowHost.cs:82-96`) restores or seeds, then calls `Store.SaveArmedLaunch()`, which writes through `SaveChecked` (`AppStore.RestoreCapture.cs:45`, `AppStore.cs:1285`). `HeadlessHost.Bootstrap` saves on both paths (`src/AgTerm.ControlServer/HeadlessHost.cs:267-290`: `SaveArmedLaunch` after a restore, `AddWorkspace`/`AddSession` on a seed).
- So: call `EnsureRoot()` after the restore or seed and before that save. The created root is persisted by the save that already happens. No extra save.
- An undecodable window file is already overwritten today by that same `SaveArmedLaunch`, with or without a root. That is an existing difference from upstream, not caused by this plan, and this plan does not change it. `AnUndecodableWindowFileSurvivesTheLoadByteForByte` is not ported.

## File map

| File | Change | Task |
|---|---|---|
| `src/AgTerm.Core/Model/Workspace.cs` | `IsRoot`, `Label`, snapshot `Root` | 1 |
| `src/AgTerm.Core/Model/Snapshot.cs` (`WorkspaceSnapshot` ~:111) | `root` field | 1 |
| `src/AgTerm.Core/Model/AppStore.Root.cs` (new) | root helpers, `EnsureRoot`, `ResolveWorkspaceTarget`, `RootRefusal` | 1 |
| `src/AgTerm.Core/Model/AppStore.cs` | named-only operations, restore fold, `CurrentWorkspaceId`, navigation | 1, 2 |
| `AppStore.Naming.cs:31`, `AppStore.Tint.cs:20`, `AppStore.Themes.cs:11`, `AppStore.Icons.cs:11`, `AppStore.PendingClose.cs:181,549,599`, `AppStore.RecentClosed.cs:55,93` | named only / named-count clamps | 1 |
| `AppStore.Focus.cs:11,155`, `AppStore.FlaggedOrder.cs`, `AppStore.CloseReselection.cs` | display order | 2 |
| `src/AgTerm.Core/Protocol/ControlTreeNodes.cs:327` | `Root`, `RootLabel`, `RootTarget` | 3 |
| `src/AgTerm.Cli/ClientOutput.cs:254` | root first, labeled | 3 |
| `parity/adopted.json`, `tests/AgTerm.Core.Tests/TestSupport/ParitySurface.cs` | adopt `root` ×2 and `new_root_session`; read v0.51.1 | 3, 6 |
| `src/AgTerm.Xterm/LiveWindowHost.cs:82-96`, `src/AgTerm.ControlServer/HeadlessHost.cs:267-290` | `EnsureRoot` at load | 4 |
| `src/AgTerm.Core/Model/SidebarProjection.cs:110`, `src/AgTerm.Xterm/SidebarController.cs:672` | no blank root row / entry (interim until PR b) | 4 |
| `src/AgTerm.ControlServer/HeadlessControlActions.cs:494,636,873-1030,1201` | root-aware resolution, refusals, delete last | 5 |
| `src/AgTerm.ControlServer/HeadlessControlActions.Messages.cs:24` | `msg --workspace root` via shared resolver | 5 |
| `src/AgTerm.Xterm/LiveApplicationHost.cs:1446-1449`, `LiveApplicationHost.Messages.cs:104` | `root` routes like `active` | 5 |
| `src/AgTerm.Cli/SessionCommands.cs:154,551`, `WorkspaceCommands.cs:257,347` | help text | 5 |
| `src/AgTerm.Core/Keymap/BuiltinAction.cs`, `KeybindingsCatalog.cs`, `WindowsDefaultChords.cs`, `src/AgTerm.App/MainWindow.xaml.cs:1252`, `WindowCommandRouter.cs:38`, `src/AgTerm.Xterm/SidebarController.cs:489` | `new_root_session` | 6 |
| `plugins/agterm/skills/agterm/SKILL.md`, `reference.md`, plugin manifests, `docs/PLATFORM-NOTES.md` | docs | 6 |
| `SidebarProjection.cs`, `SidebarRow`, `SidebarFlattenedDrop.cs`, `SidebarDropModel.cs`, `SidebarController.cs:474-481`, `src/AgTerm.App/SidebarView.xaml.cs` | root block, root gap, workspace drag counts | 7, 8 |
| `src/AgTerm.App/SidebarView.xaml.cs:709-720`, `MainWindow.xaml.cs:1238,1241,1404`, `WindowPaletteProjection.cs:335`, `src/AgTerm.Xterm/TitleBarState.cs:91,135`, `AppStore.Naming.cs` | Move to, disabled menus, labels, title bar | 9 |
| `src/AgTerm.Core/Model/RecentClosed.cs:58`, `AppStore.RecentClosed.cs`, `AppStore.PendingClose.cs` | root role on close and reopen | 10 |
| `src/AgTerm.Xterm/LiveApplicationHost.cs:728,1551-1570,2483`, `LiveWindowHost.cs:87-90` | new window from a root session | 11 |

---

# PR (a): model, wire and CLI

### Task 1: The root container in the store and the snapshot

**Files:**
- Create: `src/AgTerm.Core/Model/AppStore.Root.cs`
- Modify: `src/AgTerm.Core/Model/Workspace.cs`, `src/AgTerm.Core/Model/Snapshot.cs`, `src/AgTerm.Core/Model/AppStore.cs` (`DefaultWorkspaceName` :296, `AddWorkspace` :489-493, `SelectWorkspace` :505, `CanRemoveWorkspace` :733, `RemoveWorkspace` :739, `MoveWorkspace` :792, `ReorderWorkspace` :807, `SetWorkspaceExpanded` :970, `SetWorkspacesExpanded` :987, `RestoreCore` :1211-1240), `AppStore.Naming.cs:31`, `AppStore.Tint.cs:20`, `AppStore.Themes.cs:11`, `AppStore.Icons.cs:11`, `AppStore.PendingClose.cs:181,549,599`, `AppStore.RecentClosed.cs:55,93`
- Test: create `tests/AgTerm.Core.Tests/Ported/AppStoreRootTests.cs` (header: `// Ported from agtermCore/Tests/agtermCoreTests/AppStoreRootTests.swift (upstream 078c2829)`); modify `tests/AgTerm.Core.Tests/Model/SnapshotTests.cs`, `tests/AgTerm.Core.Tests/Ported/AppStoreTests.cs:1543-1551`

**Interfaces:**
- Produces:
  - `Workspace(Guid id, string name, List<Session>? sessions = null, bool isExpanded = true, bool isRoot = false)` and the same `isRoot` on the name-only constructor; `public bool IsRoot { get; }`; `public string Label` (`ControlWorkspaceNode.RootLabel` for the root, else `Name`).
  - `WorkspaceSnapshot.Root : bool?` (`[JsonPropertyName("root")]`, `LossyBoolConverter`), declared after `Tint` and before `Theme`.
  - On `AppStore`: `Workspace? RootWorkspace`, `List<Workspace> NamedWorkspaces`, `List<Workspace> DisplayWorkspaces` (root, then named; `Workspaces` when there is no root), `internal int? NamedWorkspaceIndex(Guid id)`, `internal int NamedEndIndex` (index of the root, else `Workspaces.Count`), `bool IsCurrentWorkspaceRoot`, `bool EnsureRoot()`, `TargetResolution ResolveWorkspaceTarget(string target)`, `string? RootRefusal(Guid workspaceId)` (the refusal string for the root's id, else null), `public const string RootRefusalError = "top-level sessions are not a workspace"`.
- Consumes: `ControlWorkspaceNode.RootLabel` and `RootTarget` from Task 3. Add the two constants in this task if Task 3 has not landed; Task 3 then only uses them.

- [ ] **Step 1: Write the failing tests** in `AppStoreRootTests`, with a helper `Rooted(params string[] names)` that adds each name with `revealNewWorkspace: false` and then calls `EnsureRoot()`:
  - `ADirectlyBuiltStoreHasNoRoot`: `MakeStore()` + `AddWorkspace("one")` → `RootWorkspace` is null, `NamedWorkspaces` names `["one"]`.
  - `EnsureRootMintsOneEmptyRootStoredLast`: first `EnsureRoot()` is true; the root has an empty name and no sessions and is `Workspaces[^1]`; a second call is false; exactly one root.
  - `RestoreFoldsASecondRootBeforeRepairingTheSelection`: snapshot `[root(rootId, [first]), named "one", root(otherId, [second])]`, selection `first`, focus `[rootId]` enabled → after `Restore` + `EnsureRoot`: `IsRoot` sequence `[false, true]`, root id `rootId`, root sessions `[first, second]`, selection `first`, `FocusEnabled` true.
  - `NamedAppendsMovesAndReordersKeepTheRootLast`: `Rooted("one")`, add `two` → names `["one","two",""]`; `MoveWorkspace(two, 99)` leaves the root last; `ReorderWorkspace(first named, Bottom)` gives named `["two","one"]` and the root last.
  - `TheRootRefusesNamedOperations`: `MoveWorkspace(root,0)`, `ReorderWorkspace(root,Top)`, `RenameWorkspace(root,"renamed")`, `SetWorkspaceExpanded(root,false)`, `SetWorkspacesExpanded({})`, `RemoveWorkspace(root)`, `SetWorkspaceTheme(root,…)`, `SetWorkspaceIcon(root,…)` change nothing; `SoftRemoveWorkspace(root, 60)` and `SetWorkspaceTint(root, red)` return false; `SelectWorkspace(root)` returns false. Afterwards the ids are unchanged, and the root has an empty name, is expanded, and has no tint, theme or icon.
  - `WorkspaceCountsReadNamedWorkspacesOnly`: `Rooted("one")` → `DefaultWorkspaceName == "workspace 2"`, `CanRemoveWorkspace` true; `Rooted()` → false.
  - `TheRootReadsAsTopLevelSessionsAndANamedWorkspaceAsItsName`: `new Workspace("", isRoot: true).Label == "Top-Level Sessions"`, `new Workspace("dev").Label == "dev"`.
  - `TheRootTargetNamesTheRootAndOtherTargetsResolveAsBefore`: `ResolveWorkspaceTarget("root")` is the root; `"active"` is the named one; the root's UUID string is the root; on `MakeStore()`, `"root"` is `NotFound`.
  - `ReopeningAClosedWorkspacePlacesItBeforeTheRoot`: store with a Recent Closed store, `one`, `two`, `EnsureRoot`, `RemoveWorkspace(two)`, restore the item → names `["one","two",""]`.
  - `UndoingAWorkspaceRemovalPlacesItBeforeTheRoot`: `Rooted("one","two")`, `SoftRemoveWorkspace(two, 60)`, `UndoPendingClose()` → names `["one","two",""]`.
  - `AppStoreTests.RemoveWorkspaceKeepsAtLeastOne` becomes `RemoveWorkspaceDeletesTheLastNamedWorkspace`: `MakeStore()` + `AddWorkspace("only")` → `CanRemoveWorkspace` true; after `RemoveWorkspace(only)` `Workspaces` is empty.
  - `SnapshotTests`: `AnEmptyRootRoundTripsAndIsTheOnlyWorkspaceMarkedRoot`, `RootSessionsRoundTripInTheRoot`, `ALegacyWorkspaceDecodesAsNamedAndEncodesWithoutARootKey` (the encoded JSON has no `"root"`), `AMalformedRootKeyDecodesAsNamed` (`"root":"yes"` → `Root == null`).

- [ ] **Step 2: Run them and watch them fail.** `dotnet test tests/AgTerm.Core.Tests -m:1 --filter "FullyQualifiedName~AppStoreRootTests|FullyQualifiedName~SnapshotTests|FullyQualifiedName~AppStoreTests.RemoveWorkspace"`. Expected: compile errors on `IsRoot`, `EnsureRoot`, `Root`.

- [ ] **Step 3: Implement.**
  - `EnsureRoot`: append an empty root when none exists, or move the existing one to the end; return whether anything changed.
  - Restore fold: a snapshot entry with `Root == true` joins an existing root as well as an entry with the same id (upstream `AppStore+Snapshot.swift:223`).
  - Named-only operations locate the workspace with `NamedWorkspaceIndex` and treat the root as unknown: `SelectWorkspace`, `RenameWorkspace`, `SetWorkspaceTint`, `SetWorkspaceTheme`, `SetWorkspaceIcon`, `SetWorkspaceExpanded`, `RemoveWorkspace`, `SoftRemoveWorkspace`, `MoveWorkspace`, `ReorderWorkspace`. `SetWorkspacesExpanded` skips the root.
  - Moves and inserts clamp to `NamedEndIndex`, and `AddWorkspace` inserts there. This covers `MoveWorkspace`, the rebuilt shells and the reinserted workspaces at `AppStore.RecentClosed.cs:55,93` and `AppStore.PendingClose.cs:549,599`. `ReorderWorkspace` computes the destination over `NamedWorkspaces.Count`.
  - `CanRemoveWorkspace => NamedWorkspaces.Count > 0`. Drop the keep-one guards in `RemoveWorkspace` and `SoftRemoveWorkspace`.

- [ ] **Step 4: Run the Step 2 command, then the whole `AgTerm.Core.Tests` project.** Expected: PASS. Tests that relied on keep-one are rewritten to the new rule in this task. Do not delete them.

- [ ] **Step 5: Commit** `Add the root container for top-level sessions to the store and the snapshot`.

### Task 2: Where new sessions go, display order, focus and navigation

**Files:**
- Modify: `src/AgTerm.Core/Model/AppStore.cs` (`CurrentWorkspaceId` :283-293, `CanStepWorkspaces` :524, `NavigateWorkspace` :540, `NavigableSessions` :1134), `AppStore.Focus.cs` (`VisibleWorkspaces` :11, `WorkspaceRemovalTarget` :155), `AppStore.FlaggedOrder.cs`, `AppStore.CloseReselection.cs`
- Test: `tests/AgTerm.Core.Tests/Ported/AppStoreRootTests.cs`, `AppStoreCurrentWorkspaceTests.cs`, `AppStoreNavigationTests.cs`

**Interfaces:**
- Consumes: Task 1 helpers.
- Produces: `CurrentWorkspaceId` tries, in order:
  1. the fresh workspace;
  2. in the tree sidebar mode (`SidebarMode == SidebarMode.Tree`), `SoleFocusedWorkspaceId` when it differs from the selected session's container;
  3. the selected session's container (root included);
  4. `NamedWorkspaces[^1]`;
  5. the root;
  6. null.

  `VisibleWorkspaces` is in display order and keeps the root only while the filter is off or the root is a focus member.

- [ ] **Step 1: Write the failing tests.**
  - In `AppStoreRootTests`:
    - `TheCurrentWorkspaceIsTheRootWhileARootSessionIsSelected`
    - `CurrentWorkspaceFallsBackToTheLastNamedThenTheRoot`
    - `ASelectedRootSessionMakesTheRootCurrent`
    - `DisplayOrderPutsTheRootFirst` (`VisibleWorkspaces` = `[root, one]`; `NavigableSessions` = `[top, named]`)
    - `FlaggedOrderAndBatchMovesFollowDisplayOrder`, `ABatchMoveIntoTheRootKeepsItsResidentsInPlace`, `ClosingAWorkspacesLastSessionReselectsInDisplayOrder`: port the bodies from `078c2829`.
    - `TheFocusFilterHidesRootSessionsUnlessTheRootIsAMember`: `[one]`, then `[root, one]`, then `[root]`.
    - `TheLastNamedWorkspaceIsRemovedAndARootSessionTakesTheSelection`: after removal, named is empty, the selection is the root session, and `CanRemoveWorkspace` is false.
    - `TheLastNamedWorkspaceSoftClosesIntoAnEmptyWindow`: `SoftRemoveWorkspace` is true, named is empty, the selection is null.
    - `TheRootJoinsTheFocusSetAndSurvivesRestorePruning`, `SelectingANamedSessionOutsideAFocusedRootTurnsTheFilterOff`.
    - `WorkspaceNavigationFromARootSessionEntersTheNamedWorkspaces`: next goes to `named[0]`, previous to `named[1]`.
    - `WorkspaceNavigationGoesNowhereWithNoVisibleNamedWorkspace`: `CanStepWorkspaces` false, `NavigateWorkspace(Next)` null.
    - `WorkspaceNavigationStepsNamedWorkspacesOnly`.
  - In `AppStoreCurrentWorkspaceTests`: `ASoleFocusedContainerTakesNewSessionsWhileTheSelectionIsHidden`, `ASoleFocusedContainerTakesNewSessionsWithNoSelection`, `ASoleFocusedRootTakesNewSessionsWhileTheSelectionIsHidden`, `TheFocusedContainerRungIsDormantInTheFlaggedView`, `AFilterOfSeveralContainersLeavesTheSelectedSessionsContainerCurrent` (bodies from upstream `AppStoreCurrentWorkspaceTests.swift` at `078c2829`).
  - In `AppStoreNavigationTests`: `NavigateWorkspaceEntersTheSoleFocusedWorkspaceWithNothingSelected`, `NavigateWorkspaceEntersASoleFocusedWorkspaceFilledInTheBackground`, `NavigateWorkspaceGoesNowhereInAnEmptySoleFocusedWorkspace`.

- [ ] **Step 2: Run and watch them fail.** `dotnet test tests/AgTerm.Core.Tests -m:1 --filter "FullyQualifiedName~AppStoreRootTests|FullyQualifiedName~AppStoreCurrentWorkspaceTests|FullyQualifiedName~AppStoreNavigationTests"`.

- [ ] **Step 3: Implement.**
  - `VisibleWorkspaces` walks `DisplayWorkspaces`; the empty-set fallback also returns `DisplayWorkspaces`.
  - `NavigableSessions`, `WorkspaceRemovalTarget`, flagged order and close reselection walk display order.
  - `NavigateWorkspace` and `CanStepWorkspaces` count named visible workspaces only. A current root is "outside the visible set", so next lands on the first named workspace and previous on the last.
  - `CanStepWorkspaces` also follows upstream: a sole focused workspace stays enterable while it holds a session and the selection is elsewhere or absent (upstream `AppStore.swift` at `078c2829`, `canStepWorkspaces`).

- [ ] **Step 4: Run the project's tests.** Expected: PASS.

- [ ] **Step 5: Commit** `Route new sessions and navigation through the root container`.

### Task 3: `tree` root node, CLI tree listing, parity

**Files:**
- Modify: `src/AgTerm.Core/Protocol/ControlTreeNodes.cs:327-369`, `src/AgTerm.Core/Model/AppStore.cs:417` (node construction), `src/AgTerm.Cli/ClientOutput.cs:254-260`, `parity/adopted.json`, `tests/AgTerm.Core.Tests/TestSupport/ParitySurface.cs:22-54`
- Test: `tests/AgTerm.Core.Tests/Ported/AppStoreRootTests.cs`, `tests/AgTerm.Core.Tests/Protocol/TreeNodeTests.cs`, `tests/AgTerm.Core.Tests/Model/SnapshotTests.cs:197`, `tests/AgTerm.Cli.Tests/Ported/SocketClientTests.cs`

**Interfaces:**
- Produces: `ControlWorkspaceNode.Root : bool?` (`[JsonPropertyName("root")]`, declared between `TintOn` and `Sessions`); `public const string RootLabel = "Top-Level Sessions"`; `public const string RootTarget = "root"`.

- [ ] **Step 1: Write the failing tests.**
  - `TheTreeMarksTheRootInStoredOrderWithItsFocusAndActiveState`: with `Rooted("one")`, a selected root session and the root a focus member, the nodes' `Root` values are `[null, true]`. The last node has the root's id, an empty name, `Active` true, `Focused` true and sessions `[top]`. The encoded JSON of `nodes[0]` does not contain `"root"`.
  - `TreeNodeTests`: the workspace node's serialized key order equals upstream v0.51.1 `control.workspaceNode` order (filtered to the port's keys), followed by `theme, icon`.
  - `SocketClientTests`, new `FormatTreeListsTheTopLevelSessionsFirst`: a tree `[named "one", root]` formats with the line `  Top-Level Sessions  [<rootId>]` before `  one  [<id>]`.
  - Parity: the existing `EveryAdoptedActionExistsUpstream`, `TreeNodeTests:93` and `SnapshotTests:197` cover `adopted.json` once the entries are added.

- [ ] **Step 2: Run and watch them fail.** `dotnet test tests/AgTerm.Core.Tests -m:1 --filter "FullyQualifiedName~AppStoreRootTests|FullyQualifiedName~TreeNodeTests|FullyQualifiedName~SnapshotTests"`; `dotnet test tests/AgTerm.Cli.Tests -m:1 --filter "FullyQualifiedName~SocketClientTests"`.

- [ ] **Step 3: Implement.**
  - Set `Root = workspace.IsRoot ? true : null` in the node.
  - `FormatTree` lists `Root == true` nodes first, labeled `RootLabel`.
  - Add `{ "name": "root", "upstream": "078c2829" }` to `workspaceNode` and `workspaceSnapshot` in `parity/adopted.json`. `new_root_session` is added in Task 6.
  - Point `ParitySurface.Upstream`, `UpstreamKeymapActions`, `LatestUpstreamPersistence` and `UpstreamDeclares` at `docs/upstream/surface-v0.51.1.json`; it is a superset of v0.40.0 (the delta says nothing is removed). If an existing parity test then fails for a reason other than `root`, stop and report it rather than editing the test.

- [ ] **Step 4: Run the Step 2 commands.** Expected: PASS.

- [ ] **Step 5: Commit** `Report the top-level sessions in tree`.

### Task 4: Every window has a root from its first load

**Files:**
- Modify: `src/AgTerm.Xterm/LiveWindowHost.cs:82-96`, `src/AgTerm.ControlServer/HeadlessHost.cs:267-290`, `src/AgTerm.Core/Model/SidebarProjection.cs:110-115`, `src/AgTerm.Xterm/SidebarController.cs:672-674`
- Test: `tests/AgTerm.Core.Tests/Ported/AppStoreRestoreSeedTests.cs` (or the live host test that already loads a window file), `tests/AgTerm.Xterm.Tests/LiveWindowRegistryTests.cs`, plus the test helpers listed in Step 4

**Interfaces:**
- Consumes: `EnsureRoot()` from Task 1.
- Produces: every store built by `LiveWindowHost` or `HeadlessHost` has exactly one root, stored last, saved to disk on the first load.

- [ ] **Step 1: Write the failing tests.**
  - `APreRootWindowFileGainsARootPersistedAtLoad`: write a window file with one named workspace and no root. Open a `LiveWindowHost` on it (`seedIfEmpty: false`). The file now has a `"root": true` entry. Dispose and open again: same root id.
  - `ANewWindowAndAMigratedLegacyTreeEachGetOneRoot`: a `seedIfEmpty: true` host on a missing file has `["workspace 1", root]`; the legacy migration path (`LiveApplicationHost.MigrateLegacy`, :2550) gives one root.
  - `AWindowHoldingOnlyTopLevelSessionsReopensAsSaved`: a file with only a root holding one session reopens with no named workspace and no seeded "workspace 1".
  - `HeadlessHost`: `BootstrapMintsOneRoot` for both the seed and the restore path.
  - `SidebarProjection`: `TheRootHasNoWorkspaceRowYet` (interim): the projection emits no `Workspace` row for the root, and `SidebarSnapshot.Workspaces` has no entry with an empty name.

- [ ] **Step 2: Run and watch them fail.** Use narrow filters on `AgTerm.Core.Tests` and `AgTerm.Xterm.Tests`.

- [ ] **Step 3: Implement.**
  - Call `Store.EnsureRoot()` after the restore-or-seed branch and before `SaveArmedLaunch` in `LiveWindowHost`.
  - Do the same in both `HeadlessHost.Bootstrap` paths, before the first save.
  - Interim sidebar until PR (b):
    - `SidebarProjection` renders the root's session rows first, with no header row.
    - `SidebarController` leaves the root out of `SidebarWorkspaceInfo`.

- [ ] **Step 4: Fix the suites that count workspaces.** Run `AgTerm.Core.Tests`, `AgTerm.Cli.Tests`, `AgTerm.E2E` and `AgTerm.Xterm.Tests` one at a time. Tests that read `tree.workspaces` or `store.Workspaces` now see the root; about 26 files match (`grep -rlE "Workspaces\.(Count|Length)|Workspaces\[\^1\]|\[\"workspaces\"\]" tests`). Fix them in the shared helpers, as upstream did ("the shared snapshot helpers in the UI suites skip the root entry"): `WorkspaceNames(tree)`, `ControlApiTestCase` and similar skip the node with `root: true`. Change an assertion itself only when the test is about the count of all containers. Expected: all four projects PASS.

- [ ] **Step 5: Commit** `Give every window its top-level sessions container at load`.

### Task 5: Wire: `root` as a target, refusals, deleting the last workspace

**Files:**
- Modify: `src/AgTerm.ControlServer/HeadlessControlActions.cs`:
  - `ResolveWorkspace` :494
  - `CreateSession` :634-638
  - `SelectWorkspace` :873, `RenameWorkspace` :882, `SetWorkspaceTheme` :893, `SetWorkspaceIcon` :907, `DeleteWorkspace` :924-931, `MoveWorkspace` :935, `SetWorkspaceExpansion` :962, `SetWorkspaceTint` :1201
  - `MoveSession` :1003, `MoveSessions` :1024
- Modify: `HeadlessControlActions.Messages.cs:28`, `src/AgTerm.Xterm/LiveApplicationHost.cs:1446-1449`, `LiveApplicationHost.Messages.cs:104`, `src/AgTerm.Cli/SessionCommands.cs:154,551`, `src/AgTerm.Cli/WorkspaceCommands.cs:257,347`
- Test: `tests/AgTerm.E2E/Ported/ControlApiTests.cs` (rewrite `WorkspaceDeleteLastErrors` at :688-698), new `tests/AgTerm.E2E/TopLevelSessionsE2ETests.cs`, `tests/AgTerm.Xterm.Tests/LiveApplicationHostRoutingTests.cs`, `tests/AgTerm.Cli.Tests` (help text)

**Interfaces:**
- Consumes: `ResolveWorkspaceTarget`, `RootRefusal`, `RootRefusalError` (Task 1).
- Produces:
  - `ResolveWorkspace(string? target, string? window, Func<AppStore, Guid, ControlResponse> body)` resolves through `store.ResolveWorkspaceTarget(target ?? "active")`.
  - New `ResolveNamedWorkspace(...)`, same signature, returns `Err(refusal)` when `store.RootRefusal(id)` is not null.
  - Named-only commands: select, rename, delete, move, collapse, expand, tint, theme, icon.
  - Root-inclusive commands: focus, flag, `session.new`, `session.move`, `msg --workspace`.

- [ ] **Step 1: Write the failing tests** (headless E2E, the ported names from upstream `ControlServerWorkspaceCommandsTests`).
  - `WorkspaceOnlyCommandsRefuseTheRootByIdPrefixAndActive`: for targets `root`, the root's UUID, an 8-character prefix of it, and `active` while a root session is selected, each of `workspace.select`, `rename`, `delete`, `move --to top`, `collapse`, `expand`, `tint red`, `theme <name>` and `icon <name>` answers `{"ok":false,"error":"top-level sessions are not a workspace"}`.
  - `TheRootTargetCreatesASessionInTheRootOfTheFrontmostWindow`: `session.new` with `workspace: "root"` is ok, and `tree` shows the new id in the node with `root: true`.
  - `SessionMoveByTheRootTargetRelocatesOneAndSeveralSessions`: single move ok; a batch of two answers `affected: 2`.
  - `AnchoredAndStepMovesStayAmongTheTopLevelSessions`: `--after` a root session lands in the root; `--to up` inside the root stays in the root.
  - `WorkspaceFocusAndFlagActOnTheRootByItsTargetAndAsActive`: `workspace.focus --target root` answers the root id, and `tree` shows `focused: true` on the root; `workspace.flag --target root on` flags every root session.
  - `WorkspaceGoFromATopLevelSessionEntersTheNamedWorkspaces`: `workspace.go next` answers the first named id.
  - `TheLastNamedWorkspaceIsDeletedLeavingTheRoot`, which replaces `WorkspaceDeleteLastErrors`: deleting `workspace 1` is ok; `tree` has no named node; a following `session.new` with no args is ok and lands in the root.
  - `ASessionIsCreatedInAndMovedIntoTheRootByItsId`.
  - `MsgSendAllToTheRootReachesTheTopLevelSessions`: `msg send --all --workspace root` reaches a pane of a root session only.
  - `LiveApplicationHostRoutingTests.TheRootLiteralGoesToTheFrontmostWindowOrTheNamedOne`: two open windows; `workspace.focus --target root` acts on the frontmost window's root; with `--window <other>` it acts on that window's root; neither answers `no such workspace: root`.
  - CLI help: `agtermctl session new --help` contains `Target workspace by id/prefix/active, or 'root' for top-level sessions (defaults to the current one). Excludes --workspace-name.`; `session move --help` contains `Destination workspace id/prefix, or root for the top-level sessions (relocate). Omit with --to or --after/--before.`; `workspace focus --help` and `workspace flag --help` end their description with `; use --target root for the top-level sessions.`

- [ ] **Step 2: Run and watch them fail.** `dotnet test tests/AgTerm.E2E -m:1 --filter "FullyQualifiedName~TopLevelSessions|FullyQualifiedName~WorkspaceDelete"`, and the routing filter in `AgTerm.Xterm.Tests`.

- [ ] **Step 3: Implement.**
  - Replace the three `Resolve(..., store.Workspaces...)` calls at :636, :1003 and :1024 with `store.ResolveWorkspaceTarget`.
  - Split `ResolveWorkspace` and `ResolveNamedWorkspace` as in Interfaces.
  - Drop `cannot delete last workspace`.
  - `LiveApplicationHost`: `workspaceTarget != "active" && workspaceTarget != ControlWorkspaceNode.RootTarget` at :1449, and `root` handled like `active` at `LiveApplicationHost.Messages.cs:104`.
  - Use the help strings above, verbatim.

- [ ] **Step 4: Run the E2E, Cli and Xterm projects one at a time.** Expected: PASS.

- [ ] **Step 5: Commit** `Address the top-level sessions as root over the control API`.

### Task 6: `new_root_session`, skill, notes, versions

**Files:**
- Modify: `src/AgTerm.Core/Keymap/BuiltinAction.cs:19,50` (after `NewSession`), `KeybindingsCatalog.cs:~120`, `WindowsDefaultChords.cs`, `src/AgTerm.Xterm/SidebarController.cs:489` (new `NewSessionInRoot()`), `src/AgTerm.App/MainWindow.xaml.cs:1252`, `src/AgTerm.App/WindowCommandRouter.cs:38`, `parity/adopted.json`, `plugins/agterm/skills/agterm/SKILL.md`, `reference.md` (:267 and the `session new` / `session move` / `workspace focus` / `workspace flag` / `tree` / Addressing entries), `tests/AgTerm.Cli.Tests/SkillTextTests.cs`, the three plugin manifests, `docs/PLATFORM-NOTES.md`, `docs/upstream/delta-c63e5158-to-v0.51.1.md` section 6, `Directory.Build.props`
- Test: `tests/AgTerm.Core.Tests/Keymap/BuiltinActionTests.cs`, `tests/AgTerm.Xterm.Tests/SidebarControllerTests.cs`, `tests/AgTerm.Cli.Tests/KeymapCommandTests.cs`, `SkillTextTests.cs`

**Interfaces:**
- Produces: `BuiltinAction.NewRootSession` (wire `new_root_session`, no chord, group with `NewSession`, title `New Top-Level Session`); `SidebarController.NewSessionInRoot(string? cwd = null)`, which creates through the same path as `NewSession(Guid workspaceId, string? cwd)` with the root's id and does nothing in a store without a root.

- [ ] **Step 1: Write the failing tests.**
  - `BuiltinActionTests`: `new_root_session` parses, has no default chord upstream or Windows, and is in `parity/adopted.json` `keymapActions` with `078c2829`.
  - `SidebarControllerTests.NewRootSessionCreatesAndSelectsASessionAmongTheTopLevelSessions`: with a named workspace selected, `NewSessionInRoot()` adds a session to the root and selects it.
  - `KeymapCommandTests`: `keymap list` includes `new_root_session` with no chord.
  - `SkillTextTests.Skill_names_the_top_level_sessions_and_the_root_target`: SKILL.md contains `root` as a workspace target and `top-level sessions are not a workspace`; reference.md no longer contains `keep-at-least-one; deleting the last workspace errors`. Update `Active_workspace_rule_follows_the_foreground_create` to upstream's rule text (reference.md Addressing at `078c2829`: "…else the last named workspace, else the top-level sessions.").

- [ ] **Step 2: Run and watch them fail.**

- [ ] **Step 3: Implement.**
  - Router entry `[BuiltinAction.NewRootSession] = Sync(() => true, () => sidebar.NewSessionInRoot())`.
  - Skill text follows upstream's `078c2829` diff of SKILL.md and reference.md, minus `zmx attach` and `session remote new`.
  - PLATFORM-NOTES: under "Upstream features adopted beyond the pin", add top-level sessions (upstream `078c2829`, #1069): `root` target, `tree` `root`, `WorkspaceSnapshot.root`, `new_root_session`, and the out-of-scope remote parts. Under "Upstream behavior adopted beyond the pin", add: `workspace.delete` deletes the last named workspace, and `CurrentWorkspaceId` takes a sole focused workspace while the selection is hidden. Under "Windows-only extensions": `workspace.theme` and `workspace.icon` refuse the root with `top-level sessions are not a workspace`. Also record that an undecodable window file is overwritten at load, as before (see "Which loads save the created root").
  - Delta section 6, first item: `Port: partly (agterm-win #N): wire, tree and snapshot; the sidebar block and Recent Closed follow.`
  - Raise `<Version>` and the plugin version in the three manifests.

- [ ] **Step 4: Run `AgTerm.Core.Tests`, `AgTerm.Cli.Tests`, then build the app** (`dotnet build src/AgTerm.App -p:Platform=x64`). Expected: PASS, no warnings.

- [ ] **Step 5: Commit** `Add the new_root_session action and document the top-level sessions`. End PR (a): cross-review, then open the PR.

---

# PR (b): the sidebar

### Task 7: The root block in the sidebar projection

**Files:**
- Modify: `src/AgTerm.Core/Model/SidebarProjection.cs` (`Project` :82-117, `SessionRow`), `SidebarRow` (same file, :16), `src/AgTerm.App/SidebarView.xaml.cs` (row indent), `src/AgTerm.Xterm/SidebarController.cs:672`
- Test: `tests/AgTerm.Core.Tests/Model/SidebarProjectionTests.cs`, `tests/AgTerm.Xterm.Tests/SidebarRowIndentTests.cs`

**Interfaces:**
- Produces: `SidebarRow.InRoot : bool` (a session row of the root); `SidebarSnapshot.ShownRootId : Guid?` (the root's id when the root is in `VisibleWorkspaces`, tree mode only); `SidebarWorkspaceInfo` gains `bool IsRoot = false`, and its list is in display order with the root first.

- [ ] **Step 1: Write the failing tests.**
  - `TheRootSessionsComeFirstAsUnindentedRows`: tree mode, root with `[a, b]` and `one` with `[c]` → rows `a, b, one, c`; `a` and `b` have `InRoot` true and no `Workspace` row above them.
  - `AnEmptyRootShowsNoRows`.
  - `TheFilterHidesTheRootUnlessItIsAMember`.
  - `TheFlaggedTreeListsFlaggedRootSessionsFirstWithoutAHeader`.
  - `TheFlatFlaggedListDropsTheWorkspaceSuffixForARootSession`: label `name`, not `name : `.
  - `SidebarRowIndentTests.ARootSessionRowIsNotIndented`: a companion of a root session is indented one step.

- [ ] **Step 2: Run and watch them fail.**

- [ ] **Step 3: Implement.** Replace Task 4's interim projection. The view uses `InRoot` to skip the 22 px session indent.

- [ ] **Step 4: Run `AgTerm.Core.Tests` and the filtered `AgTerm.Xterm.Tests`.** Expected: PASS.

- [ ] **Step 5: Commit** `Show the top-level sessions above the workspaces`.

### Task 8: Drag into, out of and within the root

**Files:**
- Modify: `src/AgTerm.Core/Model/SidebarFlattenedDrop.cs` (`SessionSlot` :14, `SessionDrop` :67), `SidebarDropModel.cs`, `src/AgTerm.Xterm/SidebarController.cs:474-481` (workspace drag), `src/AgTerm.App/SidebarView.xaml.cs` (passes `ShownRootId`)
- Test: `tests/AgTerm.Core.Tests/Model/SidebarDropTests.cs`, `SidebarDropModelTests.cs`, `tests/AgTerm.Xterm.Tests/SidebarControllerTests.cs`

**Interfaces:**
- Consumes: `ShownRootId`, `InRoot` (Task 7).
- Produces: `SidebarFlattenedDrop.SessionSlot(IReadOnlyList<SidebarRow> rows, int flatIndex, Guid? shownRoot = null)` and `SessionDrop(..., Guid? shownRoot = null)`. A gap above the first workspace row returns `(shownRoot, number of root parent rows above it)` when `shownRoot` is set. Without it, the old "first workspace at 0" rule applies.

- [ ] **Step 1: Write the failing tests.**
  - `ATopLevelGapDropsIntoTheRootOnlyWithinAShownRootBlock`: a Theory ported from upstream's table (gap 0 or 2 with 2 root rows → root; gap 3 → the workspace; an empty shown root at gap 0 → root; root not shown → the first workspace at 0, as today).
  - `ASessionDroppedIntoTheRootBlockLandsAtItsSlot`: a `Gap(root, 1)` moves the session to root index 1.
  - `ADropOnATopLevelRowNestsNothingAndKeepsTheRoot`: a drop ON a root session row with a root session dragged follows the existing on-session rule; a session from a named workspace dropped between root rows lands in the root.
  - `WorkspaceDragCountsNamedWorkspacesOnly`: with a shown root block of 2 rows, dragging `one` below `two` moves it to named index 1, and the root stays last.
  - `AParentMovesWithItsCompanionsIntoTheRoot`.

- [ ] **Step 2: Run and watch them fail.**

- [ ] **Step 3: Implement.** The workspace drag in `SidebarController` maps over `NamedWorkspaces` and `SidebarDrop.ResolveWorkspace(sourceIndex, NamedWorkspaces.Count, childIndex)`, with the child index offset by the rendered root rows.

- [ ] **Step 4: Run the filtered Core and Xterm tests.** Expected: PASS.

- [ ] **Step 5: Commit** `Drag sessions into and out of the top-level sessions`.

### Task 9: Move to, menus, labels, title bar

**Files:**
- Modify: `src/AgTerm.App/SidebarView.xaml.cs:709-720` (Move to), `:761` (Delete Workspace); `src/AgTerm.App/MainWindow.xaml.cs:1238` (Rename Workspace), `:1241-1242` (Delete Workspace), `:1404` (Collapse Workspace); `src/AgTerm.App/WindowPaletteProjection.cs:335-350`; `src/AgTerm.Core/Keymap/KeybindingsCatalog.cs:144`; `src/AgTerm.Core/Model/AppStore.Naming.cs`; `src/AgTerm.Xterm/TitleBarState.cs:91,135`; the Edit Focused Workspaces list
- Test: `tests/AgTerm.Core.Tests/Ported/AppStoreNameSanitizeTests.cs`, `tests/AgTerm.Xterm.Tests/TitleBarStateTests.cs`, `WindowPaletteProjectionTests.cs`, `SidebarControllerTests.cs`, `SidebarWorkflowTests.cs:896`

**Interfaces:**
- Produces: `AppStore.ListSubtitle(Guid sessionId, string detail) : string` (`"{workspace} · {detail}"`, or `detail` alone when the owner's name is empty); `SidebarSnapshot.IsCurrentWorkspaceRoot : bool`.

- [ ] **Step 1: Write the failing tests.**
  - `ListSubtitleDropsTheWorkspaceForARootSession`.
  - `TitleBarStateTests.ATopLevelSessionShowsNoWorkspaceName`: `WorkspaceName` is null or empty and no separator is drawn.
  - `WindowPaletteProjectionTests.WorkspaceOnlyCommandsDisableOnTheRoot`: a Theory over Rename Workspace, Delete Workspace and Collapse Workspace; disabled while a root session is current.
  - `FocusTitlesNameTheTopLevelSessionsWhenTheyAreTheActiveContainer`: `Focus Top-Level Sessions`, `Add Top-Level Sessions to Focus`.
  - `MoveToListsTheTopLevelSessionsFirst`: `SidebarSnapshot.Workspaces[0]` is the root with label `Top-Level Sessions`, offered for a session in a named workspace.
  - `TheFocusEditorListsTheRootAsTopLevelSessions`, present also when the root is empty.
  - The source test at `SidebarWorkflowTests.cs:896` follows the new Delete Workspace predicate.

- [ ] **Step 2: Run and watch them fail.**

- [ ] **Step 3: Implement.**
  - The GUI predicates add `!IsCurrentWorkspaceRoot`.
  - The Move to item text is `workspace.IsRoot ? ControlWorkspaceNode.RootLabel : workspace.Name`.
  - `TitleBarState` and the flat lists use `ListSubtitle`.

- [ ] **Step 4: Run the filtered tests, then build the app.** Expected: PASS.

- [ ] **Step 5: Commit** `Name the top-level sessions in menus and the title bar`. Raise `<Version>`. Update the delta line to `Port: partly (agterm-win #N, #M): Recent Closed with the root follows.` End PR (b): cross-review, open the PR.

---

# PR (c): Recent Closed, undo and new windows

### Task 10: Close, reopen and undo a top-level session

**Files:**
- Modify: `src/AgTerm.Core/Model/RecentClosed.cs:58-79` (`RecentClosedSession`), `AppStore.RecentClosed.cs:40-60` (reopen), `:240-250` (record), `AppStore.PendingClose.cs` (soft close and undo of a session)
- Test: new `tests/AgTerm.Core.Tests/Ported/RecentClosedRootTests.cs` (header citing upstream `RecentClosedTests.swift` at `078c2829`; fixture `AppStoreFixtures.MakeStoreWithRecentClosed()`, `AppStoreTestFixtures.cs:18`), `tests/AgTerm.Xterm.Tests/LiveRecentClosedControlTests.cs`

**Interfaces:**
- Produces: `RecentClosedSession.Root : bool?` (`[JsonPropertyName("root")]`, written only as `true`, after `companions`).

- [ ] **Step 1: Write the failing tests** (upstream names):
  - `AClosedTopLevelSessionIsMarkedRootAndNamesNoWorkspace`: `Root == true`, and `Subtitle` is null.
  - `ASessionEntryWithoutTheRootFieldDecodesAsNamed`.
  - `AReopenedTopLevelSessionReturnsAmongTheTopLevelSessions`: same window, at its saved index.
  - `ATopLevelEntryReopensAtAnotherStoresRootAndNeverAsANamedWorkspace`: a second store with its own root gets the session in its root; no workspace with an empty name appears.
  - `ATopLevelEntryRestoresNothingInAStoreWithoutARoot`: the restore fails and the store is unchanged.
  - `ABatchCloseOfTopLevelSessionsRecordsRootEntries`.
  - `ASoftClosedTopLevelSessionUndoesBackIntoTheRoot`.
  - `LiveRecentClosedControlTests.ATopLevelSessionReopensInTheFrontmostWindowsRootWhenItsWindowIsClosed`.

- [ ] **Step 2: Run and watch them fail.**

- [ ] **Step 3: Implement.** Upstream order: a lone companion goes under its parent; else `Root == true` goes to this store's root (fails without one); else the saved workspace by id; else a rebuilt shell at `min(WorkspaceIndex, NamedEndIndex)`.

- [ ] **Step 4: Run the filtered Core and Xterm tests.** Expected: PASS.

- [ ] **Step 5: Commit** `Reopen top-level sessions among the top-level sessions`.

### Task 11: A new window from a top-level session

**Files:**
- Modify: `src/AgTerm.Xterm/LiveApplicationHost.cs` (`CreateWindowAsync` :728, `NewWindowAsync` :1541-1570, `CreateWindowHost` :2483), `src/AgTerm.Xterm/LiveWindowHost.cs:87-90` (seed), `docs/PLATFORM-NOTES.md`, `docs/upstream/delta-c63e5158-to-v0.51.1.md`, move this plan to `docs/plans/completed/`
- Test: `tests/AgTerm.Xterm.Tests/LiveWindowControlE2ETests.cs`

**Interfaces:**
- Produces: `LiveWindowHost` constructor parameter `bool seedAtRoot = false`. When seeding, the first home session goes into the root and no "workspace 1" is created. `NewWindowAsync` passes `seedAtRoot: true` when the frontmost window's selected session is in its root. `window.new` and the GUI New Window both go through `NewWindowAsync`, so they agree.

- [ ] **Step 1: Write the failing tests.**
  - `ANewWindowFromATopLevelSessionSeedsItsShellAtTheRoot`: the new window's tree has no named node, and one session in the root.
  - `ANewWindowFromANamedSessionOrNoSourceSeedsWorkspaceOne`.

- [ ] **Step 2: Run and watch them fail.**

- [ ] **Step 3: Implement** as in Interfaces.

- [ ] **Step 4: Run `AgTerm.Xterm.Tests` with the window filter, then the full suites one project at a time.** Expected: PASS.

- [ ] **Step 5: Commit** `Open a new window at the root from a top-level session`. Raise `<Version>`. Set the delta line to `Port: done (agterm-win #N, #M, #K)`. Move the plan with `git mv docs/plans/2027-01-01-top-level-sessions.md docs/plans/completed/`. End PR (c): cross-review, open the PR.
