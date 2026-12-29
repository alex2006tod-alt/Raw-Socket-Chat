#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
UDP_SERVER_DIR="$REPO_ROOT/udp-minimal/server"
PORT="${1:-16000}"

make -C "$UDP_SERVER_DIR"

SERVER_LOG="$(mktemp)"
SERVER_PID=""

cleanup() {
    if [[ -n "${SERVER_PID}" ]] && kill -0 "${SERVER_PID}" 2>/dev/null; then
        kill -TERM "${SERVER_PID}" 2>/dev/null || true
        wait "${SERVER_PID}" 2>/dev/null || true
    fi
    rm -f "${SERVER_LOG}"
}
trap cleanup EXIT

"$UDP_SERVER_DIR/udp_server" "$PORT" >"$SERVER_LOG" 2>&1 &
SERVER_PID=$!

python3 - "$PORT" "$SERVER_PID" <<'PY'
import os
import re
import socket
import sys
import time

port = int(sys.argv[1])
server_pid = int(sys.argv[2])
addr = ("127.0.0.1", port)


def send_and_recv(sock: socket.socket, payload: bytes) -> str:
    sock.sendto(payload, addr)
    data, _ = sock.recvfrom(4096)
    return data.decode("utf-8")


with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
    # Wait until the server is bound and responding to PING
    sock.settimeout(0.2)
    ready = False
    for _ in range(25):
        try:
            os.kill(server_pid, 0)
        except OSError:
            sys.exit("FAIL: udp_server exited prematurely during startup")
        try:
            reply = send_and_recv(sock, b"PING")
            if reply == "PONG":
                ready = True
                break
        except (socket.timeout, ConnectionRefusedError):
            time.sleep(0.05)

    if not ready:
        sys.exit(f"FAIL: udp_server did not respond on 127.0.0.1:{port} in time")

    sock.settimeout(2.0)

    # 1. PING -> PONG
    reply = send_and_recv(sock, b"PING")
    assert reply == "PONG", f"PING expected 'PONG', got {reply!r}"

    # 2. TIME -> TIME YYYY-MM-DD HH:MM:SS
    reply = send_and_recv(sock, b"TIME")
    assert re.fullmatch(r"TIME \d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}", reply), (
        f"TIME reply did not match expected format: {reply!r}"
    )

    # 3. UPPER hello computer networks -> HELLO COMPUTER NETWORKS
    reply = send_and_recv(sock, b"UPPER hello computer networks")
    assert reply == "HELLO COMPUTER NETWORKS", f"UPPER got {reply!r}"

    # 4. REVERSE sockets -> stekcos
    reply = send_and_recv(sock, b"REVERSE sockets")
    assert reply == "stekcos", f"REVERSE got {reply!r}"

    # 5. HELP -> exact help string
    expected_help = "Commands: PING | TIME | UPPER <text> | REVERSE <text>"
    reply = send_and_recv(sock, b"HELP")
    assert reply == expected_help, f"HELP expected {expected_help!r}, got {reply!r}"

    # 6. Invalid command FOOBAR -> starts with ERR Unknown command
    reply = send_and_recv(sock, b"FOOBAR")
    assert reply.startswith("ERR Unknown command"), f"FOOBAR got {reply!r}"

    # 7. Empty datagram b"" -> starts with ERR Empty command
    reply = send_and_recv(sock, b"")
    assert reply.startswith("ERR Empty command"), f"Empty datagram got {reply!r}"

    # 8. Oversized datagram (2048 bytes) -> ERR Datagram too large (max 1023 bytes).
    expected_oversized = "ERR Datagram too large (max 1023 bytes)."
    reply = send_and_recv(sock, b"A" * 2048)
    assert reply == expected_oversized, (
        f"Oversized datagram expected {expected_oversized!r}, got {reply!r}"
    )

print("All 8 UDP server protocol assertions passed.")
PY

kill -TERM "$SERVER_PID"
set +e
wait "$SERVER_PID"
SERVER_EXIT=$?
set -e
SERVER_PID=""

if [[ "$SERVER_EXIT" -ne 0 ]]; then
    echo "FAIL: udp_server exited with status $SERVER_EXIT (expected 0)" >&2
    cat "$SERVER_LOG" >&2
    exit 1
fi

echo "PASS: udp_server shut down cleanly with exit code 0."
