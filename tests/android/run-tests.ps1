$ErrorActionPreference = "Stop"
& python -B (Join-Path $PSScriptRoot "regression.py") @args
exit $LASTEXITCODE
