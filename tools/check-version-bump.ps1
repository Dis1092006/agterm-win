<#
Fails unless the checked-out tree raises the versions above the tip of the base branch.

Every PR raises <Version> in Directory.Build.props. A PR that changes the agent skill also raises the
plugin version in plugins/agterm/.claude-plugin/plugin.json (SkillTextTests keeps the other two plugin
manifests equal to it). The comparison is against the current tip of the base branch, not the merge
base: two open PRs that pick the same number then cannot both pass.

The skill check diffs the checked-out tree against the base tip, so run it on a tree that already
contains the base: CI checks out the PR merged into its base. On a branch behind its base, the base's
own skill changes count as the branch's.

Usage: pwsh -File tools/check-version-bump.ps1 -Base origin/main
#>
param(
    [Parameter(Mandatory)] [string] $Base
)

$ErrorActionPreference = 'Stop'

function Get-BaseText([string] $path) {
    $text = git show "${Base}:$path" 2>$null
    if ($LASTEXITCODE -ne 0) { return $null }
    $text -join "`n"
}

function Get-AppVersion([string] $text) {
    if ($text -notmatch '<Version>\s*([^<\s]+)\s*</Version>') { throw "no <Version> in Directory.Build.props" }
    [version] $Matches[1]
}

function Get-PluginVersion([string] $text) {
    [version] ($text | ConvertFrom-Json).version
}

function Test-Raised([string] $path, [scriptblock] $read, [string] $what) {
    $baseText = Get-BaseText $path
    if ($null -eq $baseText) { return $true }
    $before = & $read $baseText
    $after = & $read (Get-Content -Raw $path)
    if ($after -gt $before) {
        Write-Host "$path`: $what $after > $before on $Base"
        return $true
    }
    Write-Host "$path`: $what is $after, $Base has $before. Raise it above $before."
    $false
}

$failed = $false

if (-not (Test-Raised 'Directory.Build.props' ${function:Get-AppVersion} 'app version')) { $failed = $true }

$skillChanges = git diff --name-only $Base -- 'plugins/agterm/skills'
if ($LASTEXITCODE -ne 0) { throw "git diff against $Base failed" }
if ($skillChanges) {
    if (-not (Test-Raised 'plugins/agterm/.claude-plugin/plugin.json' ${function:Get-PluginVersion} 'plugin version')) { $failed = $true }
}

if ($failed) { exit 1 }
