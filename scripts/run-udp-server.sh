#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
UDP_SERVER_DIR="$REPO_ROOT/udp-minimal/server"
PORT="${1:-6000}"

make -C "$UDP_SERVER_DIR"
exec "$UDP_SERVER_DIR/udp_server" "$PORT"
