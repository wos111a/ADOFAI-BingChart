#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
exec pwsh -NoProfile -File ./verify.ps1 -Mode All -Repeat 5 -CheckInstall
