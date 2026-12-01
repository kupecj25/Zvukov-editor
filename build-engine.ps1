$ErrorActionPreference = 'Stop'
& python -B "$PSScriptRoot\engine\build.py"
exit $LASTEXITCODE
