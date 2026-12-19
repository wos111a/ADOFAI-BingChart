#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
exec pwsh -NoProfile -File ./deploy.ps1 "$@"
