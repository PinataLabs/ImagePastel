<#
.SYNOPSIS
Fuzzes the JPEG 2000, CR2, CR3, lossless JPEG and icon decoders with SharpFuzz and libFuzzer, or replays saved inputs through the same oracle.

.DESCRIPTION
Publishes ImagePastel.Fuzz into a fresh folder under artifacts/fuzz, instruments PinataLabs.ImagePastel.dll with SharpFuzz, and
runs libfuzzer-dotnet on it. Everything it writes is under the gitignored artifacts/fuzz.

The targets are codestream, jp2 and load for JPEG 2000, cr2 and cr2-fields for CR2, cr3, lossless-jpeg, and
ico for Windows icons and cursors.

The first run of a target seeds its corpus. -Reseed seeds again.

A JPEG 2000 corpus gets the JPEG 2000 fixtures, the regression inputs under
tests/Images/Input/Jpeg2000/fuzz, and the T.803 conformance inputs that tests/Images/Input/Jpeg2000/Conformance/source.json
pins. The conformance inputs are taken from the test cache, or downloaded and checked against their sha256. Their
licence allows conformance testing only, so they stay out of git.

The cr2 corpus gets files of a few KB that Cr2SeedGenerator makes from the samples in tests/Images/Input/Cr2, whose
10 MB are too much for a fuzzer. An input of cr2-fields is not a file: it names one of those seeds and the bytes to
overwrite in it, so the directories stay whole while their fields change. -Replay writes the CR2 file of each such
input to a folder with the name of the input's folder and "-expanded".

The cr3 corpus gets files of a few tens of KB that Cr3SeedGenerator makes from samples of
tests/Images/Input/Cr3/source.json, which hold every ColorData version of the corpus and HDR PQ, C-RAW and Dual
Pixel files. It adds files that stand for a CRM movie, RAW bursts and the other ColorData layouts. A sample that is not committed is taken from
the test cache, which CR3_CORPUS_DIR can move, or downloaded and checked against its sha256. For the decoder of the
raw mosaic and for development it adds 64x48 images: crops of the samples and patterns, each as lossless RAW and as C-RAW
of codec version 0x100 with one and two tiles, and as C-RAW of version 0x200. The corpus also gets
the regression inputs of tests/Images/Input/Cr3/issues/fuzz. cr3.dict gives libFuzzer the box types, uuids and tags.
Inputs of cr3 are up to 128 KB long, unless -MaxLength says otherwise, so that the regression inputs stay whole.

The lossless-jpeg corpus gets the images in tests/Images/Input/Jpg/lossless. It and the cr2 corpus also get the
regression inputs of their issues/fuzz folder, for lossless-jpeg those with a lossless frame. 

The ico corpus gets small files that IcoSeedGenerator makes, one for each kind of entry. The target also saves each
file that loads, and checks that it comes back the same. It corrects the checksums of the PNG images in an input
before it decodes them.

The CR2, CR3, lossless JPEG and icon targets run with a limit of 2 GB on managed memory.

.EXAMPLE
./tests/ImagePastel.Fuzz/fuzz.ps1 -Target codestream -MaxTotalTime 1200

.EXAMPLE
./tests/ImagePastel.Fuzz/fuzz.ps1 -Target codestream -Replay artifacts/fuzz/artifacts/codestream

.EXAMPLE
./tests/ImagePastel.Fuzz/fuzz.ps1 -Target cr2 -Replay tests/Images/Input/Cr2

.EXAMPLE
./tests/ImagePastel.Fuzz/fuzz.ps1 -Target cr3 -MaxTotalTime 3600 -jobs=8 -workers=8
#>
[CmdletBinding()]
param(
    [ValidateSet('codestream', 'jp2', 'load', 'cr2', 'cr2-fields', 'lossless-jpeg', 'ico', 'cr3')]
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

# Between them these have ColorData versions 16, 17, 18, 32, 33, 48, 64 and 65. The first is also the one that the
# synthetic seeds are made from.
$Cr3SeedSamples = @('eos-r6-craw', 'eos-r6-raw', 'eos-r-raw', 'eos-r-craw', 'eos-m50-craw', 'powershot-sx70-hs-craw',
    'eos-1d-x-mark-iii-craw', 'eos-r8-hdr-craw', 'eos-r5-mark-ii-craw', 'powershot-v1-craw', 'eos-r-dpr-craw')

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
$heapLimit = $Target -in 'cr2', 'cr2-fields', 'lossless-jpeg', 'ico', 'cr3' ? '0x80000000' : $env:DOTNET_GCHeapHardLimit
$callerHeapLimit = $env:DOTNET_GCHeapHardLimit
if ($Target -eq 'cr2-fields' -and -not $PSBoundParameters.ContainsKey('MaxLength')) { $MaxLength = 256 }
# libFuzzer cuts a longer seed, and the longest regression input of cr3 has 72,272 bytes.
if ($Target -eq 'cr3' -and -not $PSBoundParameters.ContainsKey('MaxLength')) { $MaxLength = 128KB }

# These run the harness, so they come before the instrumentation too.
$samples = Join-Path $repoRoot 'tests/Images/Input/Cr2'
if ($Target -eq 'cr2-fields') { Invoke-Native $harness @('seed-cr2', $samples, (Join-Path $publishRoot 'cr2-templates')) }
$needsSeeds = -not $Replay -and ($Reseed -or @(Get-ChildItem -LiteralPath $corpus -File).Count -eq 0)
if ($needsSeeds -and $Target -eq 'cr2') { Invoke-Native $harness @('seed-cr2', $samples, $corpus) }
if ($needsSeeds -and $Target -eq 'cr2-fields') { Invoke-Native $harness @('seed-cr2-fields', $corpus) }
if ($needsSeeds -and $Target -eq 'ico') { Invoke-Native $harness @('seed-ico', $corpus) }
if ($needsSeeds -and $Target -eq 'cr3') {
    $inputs = Join-Path $repoRoot 'tests/Images/Input/Cr3'
    $cache = $env:CR3_CORPUS_DIR ? $env:CR3_CORPUS_DIR : (Join-Path $repoRoot 'tests/Images/External/Cr3/.cache')
    $manifest = (Get-Content -Raw (Join-Path $inputs 'source.json') | ConvertFrom-Json).samples
    $files = foreach ($id in $Cr3SeedSamples) {
        $sample = $manifest | Where-Object id -EQ $id
        if ($sample.tier -eq 'Committed') {
            $file = Join-Path $inputs $sample.fileName
            if ((Get-Sha256 $file) -ne $sample.sha256) { throw "$file does not match its sha256. Run 'git lfs pull'." }
            $file
            continue
        }

        $cached = Join-Path $cache "$($sample.sha256)/$($sample.fileName)"
        if (-not (Test-Path -LiteralPath $cached)) {
            New-Item -ItemType Directory -Force -Path (Split-Path $cached) | Out-Null
            Invoke-WebRequest -Uri $sample.url -OutFile "$cached.tmp"
            if ((Get-Sha256 "$cached.tmp") -ne $sample.sha256) {
                Remove-Item -LiteralPath "$cached.tmp"
                throw "$($sample.url) does not match its pinned sha256."
            }

            Move-Item -LiteralPath "$cached.tmp" -Destination $cached
        }

        $cached
    }

    Invoke-Native $harness (@('seed-cr3', $corpus) + $files)
    $regressions = Join-Path $inputs 'issues/fuzz'
    if (Test-Path -LiteralPath $regressions) { Get-ChildItem -LiteralPath $regressions -File | Copy-Item -Destination $corpus }
}
if ($needsSeeds -and $Target -in 'cr2', 'lossless-jpeg') {
    $inputs = Join-Path $repoRoot 'tests/Images/Input'
    $regressions = Join-Path $inputs ($Target -eq 'cr2' ? 'Cr2/issues/fuzz' : 'Jpg/issues/fuzz')
    if (Test-Path -LiteralPath $regressions) {
        # Most of the JPEG regressions have no lossless frame (SOF3), and would draw the fuzzer to the DCT decoder.
        Get-ChildItem -LiteralPath $regressions -File |
            Where-Object { $Target -eq 'cr2' -or [Convert]::ToHexString([IO.File]::ReadAllBytes($_.FullName)).Contains('FFC3') } |
            Copy-Item -Destination $corpus
    }

    if ($Target -eq 'lossless-jpeg') {
        $images = @(Get-ChildItem -LiteralPath (Join-Path $inputs 'Jpg/lossless') -File -Filter '*.jpg')
        $pointer = $images | Where-Object { [IO.File]::ReadAllBytes($_.FullName)[0] -ne 0xFF } | Select-Object -First 1
        if ($pointer) { throw "$($pointer.FullName) is not a JPEG. Run 'git lfs pull'." }
        $images | Copy-Item -Destination $corpus
    }

    Write-Host "Seeded $(@(Get-ChildItem -LiteralPath $corpus -File).Count) inputs into $corpus"
}

# Replay runs the harness uninstrumented: an instrumented build reports coverage to a libFuzzer that is not there.
if ($Replay) {
    $env:IMAGEPASTEL_FUZZ_REPLAY = [IO.Path]::GetFullPath($Replay, $repoRoot)
    $env:DOTNET_GCHeapHardLimit = $heapLimit
    try { & $harness; exit $LASTEXITCODE }
    finally {
        Remove-Item Env:\IMAGEPASTEL_FUZZ_REPLAY -ErrorAction SilentlyContinue
        $env:DOTNET_GCHeapHardLimit = $callerHeapLimit
    }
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

if ($needsSeeds -and $Target -in 'codestream', 'jp2', 'load') {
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

        if ((Get-Item -LiteralPath $cached).Length -le $MaxSeedBytes) {
            Copy-Item -LiteralPath $cached -Destination (Join-Path $corpus "conformance_$name")
        }
    }

    Write-Host "Seeded $(@(Get-ChildItem -LiteralPath $corpus -File).Count) inputs into $corpus"
}

$arguments = @("--target_path=$harness", "-timeout=$Timeout", "-max_len=$MaxLength",
    "-artifact_prefix=$artifacts$([IO.Path]::DirectorySeparatorChar)")
if ($MaxTotalTime -gt 0) { $arguments += "-max_total_time=$MaxTotalTime" }

# Several mutations in one step nearly always break an offset of the CR2 container.
if ($Target -eq 'cr2') { $arguments += '-mutate_depth=1' }
if ($Target -eq 'cr3') { $arguments += "-dict=$(Join-Path $PSScriptRoot 'cr3.dict')" }
if ($LibFuzzerArgument) { $arguments += $LibFuzzerArgument }
$arguments += $corpus

$env:DOTNET_GCHeapHardLimit = $heapLimit
try {
    if ($MaxTotalTime -le 0) { Invoke-Native $libFuzzer $arguments; return }

    # If the harness dies at startup, libFuzzer waits for it forever and ignores -max_total_time.
    $grace = 120
    # libFuzzer writes the logs of -jobs to its working directory. A relative path in LibFuzzerArgument starts there.
    $logs = Join-Path $workRoot "logs/$Target"
    New-Item -ItemType Directory -Force -Path $logs | Out-Null
    $process = Start-Process -FilePath $libFuzzer -ArgumentList $arguments -WorkingDirectory $logs -NoNewWindow -PassThru
    if (-not $process.WaitForExit(($MaxTotalTime + $grace) * 1000)) {
        try { $process.Kill($true) } catch { Write-Warning $_.Exception.Message }
        throw "libFuzzer overran -max_total_time ($MaxTotalTime s) by more than $grace s and was killed. The harness most likely failed at startup; replay the corpus to see why: ./tests/ImagePastel.Fuzz/fuzz.ps1 -Target $Target -Replay $corpus"
    }

    if ($process.ExitCode -ne 0) {
        throw "libFuzzer exited $($process.ExitCode). It most likely wrote a crash input to $artifacts; replay it: ./tests/ImagePastel.Fuzz/fuzz.ps1 -Target $Target -Replay $artifacts"
    }
}
finally { $env:DOTNET_GCHeapHardLimit = $callerHeapLimit }
