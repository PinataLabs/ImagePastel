<#
.SYNOPSIS
Fuzzes the JPEG 2000 decoder with SharpFuzz and libFuzzer, or replays saved inputs through the same oracle.

.DESCRIPTION
Publishes ImagePastel.Fuzz into a fresh folder under artifacts/fuzz, instruments PinataLabs.ImagePastel.dll with SharpFuzz, and
runs libfuzzer-dotnet on it. Everything it writes is under the gitignored artifacts/fuzz.

The first run of a target seeds its corpus with the JPEG 2000 fixtures, the regression inputs under
tests/Images/Input/Jpeg2000/fuzz, and the T.803 conformance inputs that tests/Images/Input/Jpeg2000/Conformance/source.json
pins. The conformance inputs are taken from the test cache, or downloaded and checked against their sha256. Their
licence allows conformance testing only, so they stay out of git. -Reseed seeds again.

.EXAMPLE
./tests/ImagePastel.Fuzz/fuzz.ps1 -Target codestream -MaxTotalTime 1200

.EXAMPLE
./tests/ImagePastel.Fuzz/fuzz.ps1 -Target codestream -Replay artifacts/fuzz/artifacts/codestream
#>
[CmdletBinding()]
param(
    [ValidateSet('codestream', 'jp2', 'load')]
    [string] $Target = 'codestream',
    [string] $Replay,
    [int] $MaxTotalTime = 0,
    [int] $Timeout = 10,
    [int] $MaxLength = 65536,
    [switch] $Reseed,
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]] $LibFuzzerArgument
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$LibFuzzerRelease = 'v2025.05.02.0904'
$LibFuzzerSha256 = @{
    'libfuzzer-dotnet-windows.exe' = '17af5b3f6ff4d2c57b44b9a35c13051b570eb66f0557d00015df3832709050bf'
}
$SharpFuzzVersion = '2.3.0'
$MaxSeedBytes = 1MB

function Invoke-Native([string] $File, [string[]] $Arguments) {
    Write-Host "> $File $($Arguments -join ' ')" -ForegroundColor DarkGray
    & $File @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Command failed with exit code ${LASTEXITCODE}: $File" }
}

function Get-Sha256([string] $Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$workRoot = Join-Path $repoRoot 'artifacts/fuzz'
$publishRoot = Join-Path $workRoot "publish/$Target"
$toolsRoot = Join-Path $workRoot 'tools'
$artifacts = Join-Path $workRoot "artifacts/$Target"
$corpus = Join-Path $workRoot "corpus/$Target"
New-Item -ItemType Directory -Force -Path $toolsRoot, $artifacts, $corpus | Out-Null

# SharpFuzz rewrites PinataLabs.ImagePastel.dll in place, so a rerun must never instrument an instrumented build.
if (Test-Path -LiteralPath $publishRoot) { Remove-Item -LiteralPath $publishRoot -Recurse -Force }
Invoke-Native 'dotnet' @('publish', (Join-Path $PSScriptRoot 'ImagePastel.Fuzz.csproj'), '-c', 'Release', '-f', 'net10.0', '--output', $publishRoot, '--no-self-contained')

$harness = Join-Path $publishRoot ($IsWindows ? 'ImagePastel.Fuzz.exe' : 'ImagePastel.Fuzz')
$env:IMAGEPASTEL_FUZZ_TARGET = $Target

# Replay runs the harness uninstrumented: an instrumented build reports coverage to a libFuzzer that is not there.
if ($Replay) {
    $env:IMAGEPASTEL_FUZZ_REPLAY = [IO.Path]::GetFullPath($Replay, $repoRoot)
    try { & $harness; exit $LASTEXITCODE }
    finally { Remove-Item Env:\IMAGEPASTEL_FUZZ_REPLAY -ErrorAction SilentlyContinue }
}

$libFuzzerName = $IsWindows ? 'libfuzzer-dotnet-windows.exe' : 'libfuzzer-dotnet-ubuntu'
$libFuzzer = Join-Path $toolsRoot $libFuzzerName
if (-not (Test-Path -LiteralPath $libFuzzer -PathType Leaf)) {
    $url = "https://github.com/Metalnem/libfuzzer-dotnet/releases/download/$LibFuzzerRelease/$libFuzzerName"
    if (-not $LibFuzzerSha256.ContainsKey($libFuzzerName)) {
        throw "No sha256 is pinned for $libFuzzerName. Download it from $url, check it, and place it at $libFuzzer."
    }

    Invoke-WebRequest -Uri $url -OutFile "$libFuzzer.tmp"
    if ((Get-Sha256 "$libFuzzer.tmp") -ne $LibFuzzerSha256[$libFuzzerName]) {
        Remove-Item -LiteralPath "$libFuzzer.tmp"
        throw "$url does not match its pinned sha256."
    }

    Move-Item -LiteralPath "$libFuzzer.tmp" -Destination $libFuzzer
    if (-not $IsWindows) { chmod +x $libFuzzer }
}

$sharpFuzz = Join-Path $toolsRoot ($IsWindows ? 'sharpfuzz.exe' : 'sharpfuzz')
if (-not (Test-Path -LiteralPath $sharpFuzz -PathType Leaf)) {
    Invoke-Native 'dotnet' @('tool', 'install', 'SharpFuzz.CommandLine', '--tool-path', $toolsRoot, '--version', $SharpFuzzVersion)
}

Invoke-Native $sharpFuzz @((Join-Path $publishRoot 'PinataLabs.ImagePastel.dll'))

if ($Reseed -or @(Get-ChildItem -LiteralPath $corpus -File).Count -eq 0) {
    $extensions = @{ codestream = @('.j2k', '.j2c'); jp2 = @('.jp2'); load = @('.j2k', '.j2c', '.jp2') }[$Target]
    $inputs = Join-Path $repoRoot 'tests/Images/Input/Jpeg2000'
    Get-ChildItem -LiteralPath $inputs -File | Where-Object { $extensions -contains $_.Extension } | Copy-Item -Destination $corpus
    $regressions = Join-Path $inputs 'fuzz'
    if (Test-Path -LiteralPath $regressions) { Get-ChildItem -LiteralPath $regressions -File | Copy-Item -Destination $corpus }

    $source = Get-Content -Raw (Join-Path $inputs 'Conformance/source.json') | ConvertFrom-Json
    $cache = Join-Path $repoRoot 'tests/Images/External/Jpeg2000/.cache'
    foreach ($file in $source.files.PSObject.Properties) {
        $name = Split-Path -Leaf $file.Name
        if (-not $file.Name.StartsWith('input/conformance/') -or $extensions -notcontains [IO.Path]::GetExtension($name)) { continue }

        $cached = Join-Path $cache "$($file.Value)/$name"
        if (-not (Test-Path -LiteralPath $cached)) {
            New-Item -ItemType Directory -Force -Path (Split-Path $cached) | Out-Null
            $url = $source.fileUrl.Replace('{commit}', $source.commit).Replace('{path}', $file.Name)
            Invoke-WebRequest -Uri $url -OutFile "$cached.tmp"
            if ((Get-Sha256 "$cached.tmp") -ne $file.Value) {
                Remove-Item -LiteralPath "$cached.tmp"
                throw "$url does not match its pinned sha256."
            }

            Move-Item -LiteralPath "$cached.tmp" -Destination $cached
        }

        # A seed of several megabytes decodes for seconds; libFuzzer reads its first -max_len bytes in any case.
        if ((Get-Item -LiteralPath $cached).Length -le $MaxSeedBytes) {
            Copy-Item -LiteralPath $cached -Destination (Join-Path $corpus "conformance_$name")
        }
    }

    Write-Host "Seeded $(@(Get-ChildItem -LiteralPath $corpus -File).Count) inputs into $corpus"
}

$arguments = @("--target_path=$harness", "-timeout=$Timeout", "-max_len=$MaxLength",
    "-artifact_prefix=$artifacts$([IO.Path]::DirectorySeparatorChar)")
if ($MaxTotalTime -gt 0) { $arguments += "-max_total_time=$MaxTotalTime" }
if ($LibFuzzerArgument) { $arguments += $LibFuzzerArgument }
$arguments += $corpus

if ($MaxTotalTime -le 0) { Invoke-Native $libFuzzer $arguments; return }

# If the harness dies at startup, libFuzzer waits for it forever and ignores -max_total_time.
$grace = 120
$process = Start-Process -FilePath $libFuzzer -ArgumentList $arguments -NoNewWindow -PassThru
if (-not $process.WaitForExit(($MaxTotalTime + $grace) * 1000)) {
    try { $process.Kill($true) } catch { Write-Warning $_.Exception.Message }
    throw "libFuzzer overran -max_total_time ($MaxTotalTime s) by more than $grace s and was killed. The harness most likely failed at startup; replay the corpus to see why: ./tests/ImagePastel.Fuzz/fuzz.ps1 -Target $Target -Replay $corpus"
}

if ($process.ExitCode -ne 0) {
    throw "libFuzzer exited $($process.ExitCode). It most likely wrote a crash input to $artifacts; replay it: ./tests/ImagePastel.Fuzz/fuzz.ps1 -Target $Target -Replay $artifacts"
}
