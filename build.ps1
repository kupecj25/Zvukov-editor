param([switch]$Check, [string]$Runtime = "win-arm64")
$ErrorActionPreference = 'Stop'
$buildRoot = Join-Path $env:TEMP 'Z18-build'
if ($Check) {
    dotnet run --project "$PSScriptRoot/Studio.Checks" --artifacts-path $buildRoot
} else {
    dotnet publish "$PSScriptRoot/Studio" -c Release -r $Runtime --self-contained true --artifacts-path $buildRoot -o (Join-Path $buildRoot $Runtime)
}
if ($LASTEXITCODE -ne 0) { throw 'Sestavení nebo kontrola selhala.' }
