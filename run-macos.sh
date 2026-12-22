#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export PATH="$DOTNET_ROOT:$PATH"

MODE="${1:-client}"
if [[ "$MODE" == "manager" ]]; then
  shift || true
  exec "$SCRIPT_DIR/Skua.Manager.Avalonia/bin/Release/net10.0/VibeSkua.Manager" "$@"
else
  if [[ "$MODE" == "client" ]]; then
    shift || true
  fi
  exec "$SCRIPT_DIR/Skua.App.Avalonia/bin/Release/net10.0/VibeSkua" "$@"
fi
