param([switch]$Check, [switch]$NoEngine, [ValidateSet("win-x64", "win-arm64")][string]$Runtime = "win-x64")
$ErrorActionPreference = 'Stop'
$buildRoot = Join-Path $env:TEMP 'Z18-build'
if ($Check) {
    dotnet run --project "$PSScriptRoot/Studio.Checks" --artifacts-path $buildRoot
    if ($LASTEXITCODE -ne 0) { throw 'Kontrola selhala.' }
    return
}
$out = Join-Path $buildRoot "single/$Runtime"
dotnet publish "$PSScriptRoot/Studio" -c Release -r $Runtime --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false --artifacts-path $buildRoot -o $out
if ($LASTEXITCODE -ne 0) { throw 'Sestavení selhalo.' }
if ($NoEngine) { return }
$payload = Join-Path $PSScriptRoot 'engine/payload/engine.zip'
$manifest = Join-Path $PSScriptRoot 'engine/payload/manifest.json'
if (-not (Test-Path $payload)) { throw 'Chybí engine/payload/engine.zip. Spusťte build-engine.ps1 (Windows x64) nebo použijte -NoEngine.' }
$hash = (Get-FileHash $payload -Algorithm SHA256).Hash.ToLowerInvariant()
if ($hash -ne (Get-Content $manifest -Raw | ConvertFrom-Json).sha256) { throw 'engine.zip neodpovídá manifest.json.' }
$exe = Join-Path $out 'Z18.Studio.exe'
$length = (Get-Item $payload).Length
$bytes = [byte[]]::new(32)
for ($i = 0; $i -lt 32; $i++) { $bytes[$i] = [Convert]::ToByte($hash.Substring($i * 2, 2), 16) }
$target = [IO.File]::Open($exe, 'Append', 'Write')
try {
    $source = [IO.File]::OpenRead($payload)
    try { $source.CopyTo($target) } finally { $source.Dispose() }
    $target.Write($bytes, 0, 32)
    $target.Write([BitConverter]::GetBytes([long]$length), 0, 8)
    $target.Write([Text.Encoding]::ASCII.GetBytes('Z18ENGN1'), 0, 8)
} finally { $target.Dispose() }
Write-Host "Hotovo: $exe ($([math]::Round((Get-Item $exe).Length / 1MB)) MB)"
