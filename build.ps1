#Requires -Version 7
<#
.SYNOPSIS
    Builds, tests, and publishes Converge.

.DESCRIPTION
    Publishes the Converge desktop application as a self-contained single file.
    Output lands under artifacts/publish/<runtime>/.

.PARAMETER Runtime
    One runtime identifier to publish for. Defaults to the machine you are on.

.PARAMETER All
    Publish for every supported runtime instead of just one.

.PARAMETER Configuration
    Debug or Release. Defaults to Release.

.PARAMETER SkipTests
    Publish without running the test suite first. Off by default, because a
    binary that has not been tested is not worth the disk space.

.EXAMPLE
    ./build.ps1
    Tests, then publishes for this machine's runtime.

.EXAMPLE
    ./build.ps1 -All
    Tests, then publishes for all five supported runtimes.

.EXAMPLE
    ./build.ps1 -Runtime linux-arm64 -SkipTests
#>
[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64')]
    [string] $Runtime,

    [switch] $All,

    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',

    [switch] $SkipTests
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = $PSScriptRoot
$solution = Join-Path $root 'Converge.slnx'
$publishRoot = Join-Path $root 'artifacts/publish'

$supported = @('win-x64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64')

# The one publishable project. Converge.Data is a library and rides along inside it.
$project = Join-Path $root 'src/Converge/Converge.csproj'

function Get-HostRuntime {
    if ($IsWindows) { $os = 'win' } elseif ($IsLinux) { $os = 'linux' } elseif ($IsMacOS) { $os = 'osx' } else { throw 'Unrecognised operating system.' }
    $arch = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant()
    switch ($arch) {
        'x64'   { $cpu = 'x64' }
        'arm64' { $cpu = 'arm64' }
        default { throw "Unsupported architecture: $arch" }
    }
    "$os-$cpu"
}

if ($All) {
    $runtimes = $supported
}
elseif ($Runtime) {
    $runtimes = @($Runtime)
}
else {
    $runtimes = @(Get-HostRuntime)
    if ($supported -notcontains $runtimes[0]) { throw "This machine's runtime ($runtimes) is not a supported target. Use -Runtime." }
    Write-Host "No runtime given, using this machine's: $runtimes" -ForegroundColor DarkGray
}

Write-Host "Building $Configuration" -ForegroundColor Cyan
dotnet build $solution -c $Configuration --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

if (-not $SkipTests) {
    # No test project exists yet. Once tests/ holds one, this runs it and a
    # failure stops the publish.
    if (Get-ChildItem (Join-Path $root 'tests') -Filter *.csproj -Recurse -ErrorAction SilentlyContinue) {
        Write-Host 'Running tests' -ForegroundColor Cyan
        # No --nologo here: dotnet test forwards unknown options to the test app, and
        # Microsoft.Testing.Platform rejects it and runs zero tests.
        dotnet test $solution -c $Configuration --no-build
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed. Nothing published.' }
    }
    else {
        Write-Host 'No test projects under tests/ - nothing to run.' -ForegroundColor Yellow
    }
}

foreach ($rid in $runtimes) {
    $out = Join-Path $publishRoot $rid
    Write-Host "Publishing $rid --> $out" -ForegroundColor Cyan

    # Self-contained, single file, and trimmed come from Directory.Build.props,
    # which applies them whenever a runtime identifier is named.
    dotnet publish $project `
        -c $Configuration `
        -r $rid `
        -o $out `
        --nologo
    if ($LASTEXITCODE -ne 0) { throw "Publish failed on $rid." }
}

Write-Host ''
Write-Host 'Done. Output:' -ForegroundColor Green
foreach ($rid in $runtimes) { Write-Host "  $(Join-Path $publishRoot $rid)" }
