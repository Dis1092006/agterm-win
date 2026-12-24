<#
Checks the .NET runtime parts of the notices against a published folder. The runtime, msquic.dll and the
Windows SDK projections come from whatever SDK setup-dotnet installs (global.json rolls forward), so
their versions are known only after the publish. Run it right after publish.proj, from the repository root.

A failure means: copy the new license files, update the versions in THIRD-PARTY-NOTICES.md, commit.
#>
param(
    [Parameter(Mandatory)] [string] $AppDir
)

$ErrorActionPreference = 'Stop'

$failures = [System.Collections.Generic.List[string]]::new()
$notices = Get-Content -Raw 'THIRD-PARTY-NOTICES.md'

$runtimeConfig = Get-Content -Raw (Join-Path $AppDir 'agterm-win.runtimeconfig.json') | ConvertFrom-Json
$runtime = @($runtimeConfig.runtimeOptions.includedFrameworks | Where-Object name -eq 'Microsoft.NETCore.App')[0].version
if (-not $runtime) { throw "no Microsoft.NETCore.App in $AppDir\agterm-win.runtimeconfig.json" }

$assets = Get-Content -Raw 'artifacts\obj\AgTerm.App\project.assets.json' | ConvertFrom-Json
$packages = $assets.project.restore.packagesPath
$downloads = @($assets.project.frameworks.PSObject.Properties.Value | ForEach-Object { $_.downloadDependencies })
$sdkRef = @($downloads | Where-Object name -eq 'Microsoft.Windows.SDK.NET.Ref')[0].version -replace '[\[\]]', '' -replace ',.*$', ''
$rid = ((Get-Content -Raw (Join-Path $AppDir 'agterm-win.deps.json') | ConvertFrom-Json).runtimeTarget.name -split '/')[1]
$runtimePack = "Microsoft.NETCore.App.Runtime.$rid"
if (-not $sdkRef) { throw 'no Microsoft.Windows.SDK.NET.Ref in the downloadDependencies of the app' }

$packDir = Join-Path $packages "$($runtimePack.ToLowerInvariant())\$runtime"
foreach ($pair in @(@('dotnet-runtime-LICENSE.txt', 'LICENSE.TXT'), @('dotnet-runtime-THIRD-PARTY-NOTICES.txt', 'THIRD-PARTY-NOTICES.TXT'))) {
    $copy = [IO.File]::ReadAllBytes((Join-Path 'licenses' $pair[0]))
    $source = [IO.File]::ReadAllBytes((Join-Path $packDir $pair[1]))
    if (-not [Linq.Enumerable]::SequenceEqual($copy, $source)) { $failures.Add("licenses\$($pair[0]) differs from runtime $runtime") }
}

$msquic = ((Get-Item (Join-Path $AppDir 'msquic.dll')).VersionInfo.ProductVersion -split '[.+-]')[0..2] -join '.'

foreach ($named in @(@('runtime', $runtime), @('msquic.dll', $msquic), @('Microsoft.Windows.SDK.NET.Ref', $sdkRef))) {
    # a whole version, so runtime 10.0.26 is not found inside 10.0.26100.57
    if (-not [regex]::IsMatch($notices, '(?<![\d.])' + [regex]::Escape($named[1]) + '(?![\d.]*\d)')) { $failures.Add("THIRD-PARTY-NOTICES.md does not name $($named[0]) $($named[1])") }
}

if ($failures.Count) {
    $failures | ForEach-Object { Write-Error $_ -ErrorAction Continue }
    exit 1
}
"notices match runtime $runtime, msquic.dll $msquic, Microsoft.Windows.SDK.NET.Ref $sdkRef"
