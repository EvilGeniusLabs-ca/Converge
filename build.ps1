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

.PARAMETER Package
    Also build the downloads into artifacts/packages/ (zip, tar.gz; .app and .dmg
    on a Mac). Runs the bash scripts in packaging/, through Git Bash on Windows.
    The folder starts empty, so one run makes one complete set.

.PARAMETER Sign
    Sign the release. Release builds only. The Windows exe gets Authenticode with the
    EvilGeniusLabs.ca certificate, after publish and before packaging
    (packaging/sign-windows.sh, bash: credentials and jsign). With -Package, also
    SHA256SUMS and SHA256SUMS.asc over the downloads, signed with the EvilGeniusLabs.ca
    GPG key (packaging/checksums.sh).

.PARAMETER NoChecksums
    With -Sign, skip SHA256SUMS (CI build jobs: the release job sums every platform's
    files at once).

.EXAMPLE
    ./build.ps1
    Tests, then publishes for this machine's runtime.

.EXAMPLE
    ./build.ps1 -All
    Tests, then publishes for all five supported runtimes.

.EXAMPLE
    ./build.ps1 -Runtime linux-arm64 -SkipTests

.EXAMPLE
    ./build.ps1 -Runtime win-x64 -Sign -Package
    A signed Windows release and its zip.
#>
[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64')]
    [string] $Runtime,

    [switch] $All,

    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',

    [switch] $SkipTests,

    [switch] $Package,

    [switch] $Sign,

    [switch] $NoChecksums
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

# Packaging and signing are bash scripts (packaging/), so there is one copy of each.
# On Windows that means Git Bash, found beside git.exe; never the bash.exe in
# System32, which is WSL's and runs in a different file system.
function Get-Bash {
    if (-not $IsWindows) { return (Get-Command bash -ErrorAction Stop).Source }
    $git = Get-Command git -ErrorAction SilentlyContinue
    if ($git) {
        $candidate = Join-Path (Split-Path (Split-Path $git.Source)) 'bin/bash.exe'
        if (Test-Path $candidate) { return $candidate }
    }
    throw 'Git Bash not found. -Package and -Sign need Git for Windows.'
}

function Invoke-BashScript([string] $script, [string[]] $arguments) {
    $bash = Get-Bash
    # Git Bash takes forward slashes in Windows paths.
    $paths = @($script) + $arguments | ForEach-Object { $_ -replace '\\', '/' }
    & $bash @paths
    if ($LASTEXITCODE -ne 0) { throw "$(Split-Path $script -Leaf) failed." }
}

# Only release builds are signed, never development builds.
if ($Sign -and $Configuration -ne 'Release') { throw '-Sign is for release builds only; drop -Configuration Debug.' }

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
        dotnet test --solution $solution -c $Configuration --no-build
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed. Nothing published.' }
    }
    else {
        Write-Host 'No test projects under tests/ - nothing to run.' -ForegroundColor Yellow
    }
}

$packages = Join-Path $root 'artifacts/packages'
if ($Package -and (Test-Path $packages)) { Remove-Item $packages -Recurse -Force }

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

    # Sign before packaging, so the exe inside the zip is the signed one.
    if ($Sign -and $rid -like 'win-*') {
        Invoke-BashScript (Join-Path $root 'packaging/sign-windows.sh') @($out)
    }

    if ($Package) {
        if ($rid -like 'osx-*' -and $IsMacOS) {
            Invoke-BashScript (Join-Path $root 'packaging/pack-macapp.sh') @($out)
        }
        Invoke-BashScript (Join-Path $root 'packaging/package-platform.sh') @($rid, $out)
    }
}

# Last, so the sums cover every download this run made, signed exes included.
if ($Sign -and -not $NoChecksums) {
    if ($Package) {
        Write-Host 'Writing and signing SHA256SUMS' -ForegroundColor Cyan
        Invoke-BashScript (Join-Path $root 'packaging/checksums.sh') @($packages)
    }
    else {
        Write-Host 'No SHA256SUMS: it covers the downloads, so it needs -Package.' -ForegroundColor Yellow
    }
}

Write-Host ''
Write-Host 'Done. Output:' -ForegroundColor Green
foreach ($rid in $runtimes) { Write-Host "  $(Join-Path $publishRoot $rid)" }
if ($Package) { Write-Host "  $(Join-Path $root 'artifacts/packages')" }
