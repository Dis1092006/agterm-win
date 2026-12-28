<#
Checks a release zip before it is uploaded: every entry unpacks into one agterm-win folder, and both exes
are built for the zip's architecture. The start check cannot see a wrong platform on the ARM64 runner,
because an x64 exe starts there under emulation.
#>
param(
    [Parameter(Mandatory)] [string] $Zip,
    [Parameter(Mandatory)] [ValidateSet('x64', 'arm64')] [string] $Arch
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$machines = @{ [uint16]0x8664 = 'x64'; [uint16]0xAA64 = 'arm64'; [uint16]0x014C = 'x86' }

function Get-PeMachine([byte[]] $bytes) {
    if ($bytes.Length -lt 0x40 -or $bytes[0] -ne 0x4D -or $bytes[1] -ne 0x5A) { return $null }
    $offset = [BitConverter]::ToInt32($bytes, 0x3C)
    if ($offset -lt 0 -or $offset + 6 -gt $bytes.Length) { return $null }
    if ([BitConverter]::ToUInt32($bytes, $offset) -ne 0x00004550) { return $null }
    return [BitConverter]::ToUInt16($bytes, $offset + 4)
}

function Read-Entry($entry) {
    $stream = $entry.Open()
    try {
        $memory = [System.IO.MemoryStream]::new()
        $stream.CopyTo($memory)
        return , $memory.ToArray()
    } finally {
        $stream.Dispose()
    }
}

$failures = [System.Collections.Generic.List[string]]::new()
$archive = [System.IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Zip).Path)
try {
    $count = $archive.Entries.Count
    $entries = @{}
    foreach ($entry in $archive.Entries) {
        $name = $entry.FullName -replace '\\', '/'
        if (-not $name.StartsWith('agterm-win/')) { $failures.Add("not under agterm-win/: $name") }
        $entries[$name] = $entry
    }

    foreach ($exe in 'agterm-win/agterm-win.exe', 'agterm-win/agtermctl.exe') {
        if (-not $entries.ContainsKey($exe)) { $failures.Add("missing: $exe"); continue }
        $machine = Get-PeMachine (Read-Entry $entries[$exe])
        if ($null -eq $machine) { $failures.Add("$exe is not a PE file"); continue }
        $built = if ($machines.ContainsKey($machine)) { $machines[$machine] } else { '0x{0:X4}' -f $machine }
        if ($built -ne $Arch) { $failures.Add("$exe is built for $built, not $Arch") }
    }
} finally {
    $archive.Dispose()
}

if ($failures.Count -gt 0) {
    $failures | ForEach-Object { [Console]::Error.WriteLine("$Zip`: $_") }
    exit 1
}
"$Zip`: $count entries under agterm-win/, both exes built for $Arch"
