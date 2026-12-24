$ErrorActionPreference = 'Stop'
& py -3 -B (Join-Path $PSScriptRoot 'build_apk.py') @args
exit $LASTEXITCODE
