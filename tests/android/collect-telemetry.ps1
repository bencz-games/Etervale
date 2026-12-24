$ErrorActionPreference = "Stop"
& python -B (Join-Path $PSScriptRoot "collect_telemetry.py") @args
exit $LASTEXITCODE
