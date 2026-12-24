<#
Prints the app version from Directory.Build.props in the current directory.

With -Tag it also fails unless the tag is "v" plus that version. The release workflow runs it on a tag
push: the zips are named after the version, and the version stamped into the exes must be the one the
tag says.

Usage: pwsh -File tools/get-release-version.ps1 [-Tag v0.2.0]
#>
param(
    [string] $Tag = ''
)

$ErrorActionPreference = 'Stop'

$props = Get-Content -Raw 'Directory.Build.props'
if ($props -notmatch '<Version>\s*([^<\s]+)\s*</Version>') { throw 'no <Version> in Directory.Build.props' }
$version = $Matches[1]

if ($Tag -and $Tag -ne "v$version") {
    [Console]::Error.WriteLine("tag $Tag does not match <Version> $version in Directory.Build.props")
    exit 1
}

$version
