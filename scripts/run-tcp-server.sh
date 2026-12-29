#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
SERVER_DIR="$REPO_ROOT/tcp-chat-app/server"
OUT_DIR="$SERVER_DIR/out"
PORT="${1:-5000}"

mkdir -p "$OUT_DIR"
javac -d "$OUT_DIR" "$SERVER_DIR"/src/com/retele/chat/*.java
exec java -cp "$OUT_DIR" com.retele.chat.ChatServer "$PORT"
