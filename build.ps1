param([switch]$Check, [ValidateSet("win-x64", "win-arm64")][string]$Runtime = "win-x64")
$ErrorActionPreference = 'Stop'
$buildRoot = Join-Path $env:TEMP 'Z18-build'
if ($Check) {
    dotnet run --project "$PSScriptRoot/Studio.Checks" --artifacts-path $buildRoot
} else {
    dotnet publish "$PSScriptRoot/Studio" -c Release -r $Runtime --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false --artifacts-path $buildRoot -o (Join-Path $buildRoot "single/$Runtime")
}
if ($LASTEXITCODE -ne 0) { throw 'Sestavení nebo kontrola selhala.' }
