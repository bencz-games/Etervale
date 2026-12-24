$ErrorActionPreference = 'Stop'
& py -3 (Join-Path $PSScriptRoot 'build_native.py') @args
exit $LASTEXITCODE
