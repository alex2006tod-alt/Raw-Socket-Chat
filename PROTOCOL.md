# Wire Protocol Specification

This document specifies the custom raw-socket wire protocols used by both suites in this repository:

1. **[TCP Multi-Room Chat & Live Poll Protocol](#1-tcp-multi-room-chat--live-poll-protocol)** (`tcp-chat-app/`)
2. **[UDP Minimal Utility Protocol](#2-udp-minimal-utility-protocol)** (`udp-minimal/`)

All details below match the reference implementations in `Protocol.java`, `ClientHandler.java`, `ChatServer.java`, `ChatRoom.java`, `Poll.java`, `Protocol.cs`, `ChatNetworkClient.cs`, `MainWindow.xaml.cs`, `udp_server.c`, and `UdpClient.java`.

---

## 1. TCP Multi-Room Chat & Live Poll Protocol

### 1.1 Transport, Encoding & Framing

| Property | Specification |
| --- | --- |
| **Transport** | Raw IPv4 TCP (`ServerSocket` / `Socket` on server; `TcpClient` / `NetworkStream` on client) |
| **Default Port** | `5000` (server binds to `0.0.0.0:<port>` with `SO_REUSEADDR = true`) |
| **Low-Latency Flag** | `TCP_NODELAY = true` enabled on both server and client sockets |
| **Character Encoding** | **UTF-8 without BOM** (`StandardCharsets.UTF_8` in Java; `UTF8Encoding(false)` in C#) |
| **Frame Delimiter** | Single LF (`\n`, `0x0A`). Readers (`BufferedReader.readLine` / `StreamReader.ReadLineAsync`) also tolerate `\r\n`. |
| **Field Delimiter** | Pipe character (`\|`, `0x7C`): `COMMAND\|arg1\|arg2\|...\n` |
| **Empty Lines** | Blank frames (`""`) are silently ignored by both peers. |
| **Command Casing** | Command keyword (field `0`) is matched **case-insensitively** on receipt (`LOGIN` == `login`); canonical wire output is uppercase. |
| **Timestamps** | Server local wall-clock time formatted as `HH:mm:ss` (24-hour clock). |

---

### 1.2 Escaping & Decoding Rules

Because `|` delimits fields and `\n` / `\r` delimit frames, every field value is escaped before joining with `|` and unescaped during decoding. Both the Java server (`Protocol.java`) and C# client (`Protocol.cs`) implement identical rules:

| Raw Character | Unicode | Escaped Wire Sequence |
| --- | --- | --- |
| `\` (backslash) | `U+005C` | `\\` |
| `\|` (pipe) | `U+007C` | `\|` |
| `\n` (line feed) | `U+000A` | `\n` (two ASCII characters: `\` + `n`) |
| `\r` (carriage return) | `U+000D` | `\r` (two ASCII characters: `\` + `r`) |
| `null` field (on encode) | — | `""` (empty string) |
| Any other UTF-8 character | — | Emitted unchanged |

#### Decoding Edge Cases (`Protocol.decode` / `Protocol.Decode`)

- **`null` input:** Returns an empty field list `[]`.
- **Empty string `""`:** Returns a single empty field `[""]`.
- **Trailing unescaped pipe (`A|`):** Preserves the trailing empty field as `["A", ""]`.
- **Escaped pipe (`A\|B`):** Treated as a literal `|` inside the current field (`["A|B"]`), not as a delimiter.
- **Unknown escape sequence (`\x`, where `x` is not `\`, `|`, `n`, or `r`):** Preserved literally as `\x` (both backslash and character are appended).
- **Dangling trailing backslash (`foo\`):** Preserved literally as a trailing backslash (`["foo\\"]`).

---

### 1.3 Naming, Rooms & Authentication Rules

- **Default Rooms:** Created automatically on server startup: `general` (default room assigned on login), `tech`, and `random`.
- **Identifier Regex (`VALID_NAME`):** `^[A-Za-z0-9_-]{1,24}$` (1 to 24 ASCII letters, digits, underscores, or hyphens). Applies to both usernames and room names.
- **Case Handling:**
  - **Usernames:** Uniqueness and lookups are **case-insensitive** (`Alice` and `alice` collide), while the original requested casing is preserved in broadcasts and `LOGIN_OK`.
  - **Room names:** Normalized to **lowercase** (`Locale.ROOT`) on creation and join.
- **Authentication Gate:**
  - `PING`, `PONG`, and `QUIT` are accepted **both before and after** `LOGIN`.
  - Any other command sent before `LOGIN` returns `ERROR|Please log in first using LOGIN|<username>.`.
  - Sending `LOGIN` after already authenticating returns `ERROR|Already logged in as <username>.`.
  - Unrecognized commands return `ERROR|Unknown command: <COMMAND>`.

---

### 1.4 Client → Server Commands

| Command | Wire Format | Auth | Validation & Behavior |
| --- | --- | --- | --- |
| `LOGIN` | `LOGIN\|<username>` | Must be unauthenticated | `<username>` (trimmed) must be non-empty, match `^[A-Za-z0-9_-]{1,24}$`, and be unused (case-insensitive). Places user in `#general`, replies with `LOGIN_OK`, replays up to 20 `HISTORY` frames and room polls (`POLL_UPDATE` / `POLL_VOTED`), broadcasts `ROOM_LIST` + `USER_LIST` to all users, and broadcasts `SYS` join notice to `#general`. |
| `MSG` | `MSG\|<text>` | Yes | Requires `fields.size() >= 2` and non-blank `<text>` (blank/missing text is ignored). Preserves original untrimmed `<text>`. Appends to room history (cap 20) and broadcasts `MSG` to all members in the sender's current room. |
| `DM` | `DM\|<targetUser>\|<text>` | Yes | Requires `fields.size() >= 3` and non-blank `<targetUser>` and `<text>` (else `ERROR\|Usage: /dm <username> <message>`). Target is looked up case-insensitively (`ERROR\|User '<target>' is not online.` if absent). Delivers `DM` to target and echoes to sender (once if self-DM). Not added to room history. |
| `CREATE_ROOM` | `CREATE_ROOM\|<roomName>` | Yes | Trimmed `<roomName>` required; lowercased; must match `^[A-Za-z0-9_-]{1,24}$` and not already exist. Creates the room and immediately joins the creator (emitting the `JOIN_ROOM` flow). |
| `JOIN_ROOM` | `JOIN_ROOM\|<roomName>` | Yes | Trimmed `<roomName>` required; lowercased; room must exist. If **switching rooms**: notifies previous room via `SYS`, moves user, sends `JOIN_OK`, replays up to 20 `HISTORY` frames, replays room polls (`POLL_UPDATE` + `POLL_VOTED`), broadcasts `ROOM_LIST` + `USER_LIST`, and broadcasts `SYS` join notice to target room. If **already in `<roomName>`**: sends `JOIN_OK` and replays room polls only (no `HISTORY` or `SYS`). |
| `LIST_ROOMS` | `LIST_ROOMS` | Yes | Replies to the requester with a single `ROOM_LIST` frame. |
| `LIST_USERS` | `LIST_USERS` | Yes | Replies to the requester with a single `USER_LIST` frame. |
| `POLL_CREATE` | `POLL_CREATE\|<question>\|<opt0>\|<opt1>[\|<opt2>...<opt5>]` | Yes | Requires at least 4 fields (`question` + 2 options). Question and options are trimmed; empty options are skipped. Question must be non-blank; non-empty option count must be **2–6** inclusive. Assigns sequential `pollId` (starting at `1`), stores poll in current room, and broadcasts `POLL_UPDATE` + `SYS` announcement to the room. |
| `POLL_VOTE` | `POLL_VOTE\|<pollId>\|<optionIndex>` | Yes | Requires `fields.size() >= 3`; both arguments must be integers. `<optionIndex>` is **0-based** (`0 .. optionCount - 1`). Poll must exist in the voter's current room. One vote per username (case-insensitive); re-voting changes the user's choice. Sends `POLL_VOTED` to voter and broadcasts updated `POLL_UPDATE` to the room. |
| `PING` | `PING` | Any | Heartbeat probe. Server immediately replies with `PONG` and clears its `awaitingPong` state. |
| `PONG` | `PONG` | Any | Heartbeat acknowledgment. Resets server `awaitingPong` state; produces no reply. |
| `QUIT` | `QUIT` | Any | Gracefully terminates the session. Server removes user, notifies current room via `SYS`, broadcasts updated `ROOM_LIST` + `USER_LIST`, and closes the TCP socket. |

---

### 1.5 Server → Client Frames

| Frame | Exact Field Layout | Description |
| --- | --- | --- |
| `LOGIN_OK` | `LOGIN_OK\|<username>\|<room>` | Confirms authentication (`[1]` = canonical username, `[2]` = initial room `general`). |
| `JOIN_OK` | `JOIN_OK\|<room>` | Confirms active room switch (`[1]` = lowercase room name). |
| `HISTORY` | `HISTORY\|<ts>\|<room>\|<sender>\|<text>` | Replayed room message (`[1]` = `HH:mm:ss`, `[2]` = room, `[3]` = sender, `[4]` = text). Sent chronologically (oldest → newest). |
| `MSG` | `MSG\|<ts>\|<room>\|<sender>\|<text>` | Live room message broadcast (`[1]` = `HH:mm:ss`, `[2]` = room, `[3]` = sender, `[4]` = text). |
| `DM` | `DM\|<ts>\|<sender>\|<target>\|<text>` | Direct message delivered to both sender and recipient (`[1]` = `HH:mm:ss`, `[2]` = sender, `[3]` = target, `[4]` = text). |
| `SYS` | `SYS\|<ts>\|<room>\|<text>` | System notification (`[1]` = `HH:mm:ss`, `[2]` = room name or `""` for server-wide notices like shutdown, `[3]` = message). |
| `ROOM_LIST` | `ROOM_LIST\|<count>\|<room0>\|<members0>\|<room1>\|<members1>\|...` | Full room directory sorted alphabetically (`[1]` = room count, followed by `<count>` `(name, memberCount)` pairs). |
| `USER_LIST` | `USER_LIST\|<count>\|<user0>\|<room0>\|<user1>\|<room1>\|...` | Full online user list sorted case-insensitively (`[1]` = user count, followed by `<count>` `(username, currentRoom)` pairs). |
| `POLL_UPDATE` | `POLL_UPDATE\|<pollId>\|<room>\|<creator>\|<question>\|<totalVotes>\|<optCount>\|<opt0>\|<votes0>\|...` | Full poll snapshot (`[1]` = id, `[2]` = room, `[3]` = creator, `[4]` = question, `[5]` = total votes, `[6]` = option count, followed by `<optCount>` `(optionText, voteCount)` pairs). |
| `POLL_VOTED` | `POLL_VOTED\|<pollId>\|<optionIndex>` | Confirms the receiving client's active 0-based vote (`[1]` = poll id, `[2]` = option index). Sent on vote and replayed when re-entering a room containing polls the user previously voted in. |
| `PING` | `PING` | Server-initiated liveness probe after idle timeout. Client must respond with `PONG`. |
| `PONG` | `PONG` | Server reply to a client-initiated `PING`. |
| `ERROR` | `ERROR\|<message>` | Human-readable error explanation (`[1]` = error text). |

---

### 1.6 Heartbeat, Half-Open Detection & Bounded Auto-Reconnect

Raw TCP does not immediately report silently dropped peers (cable pull, VM/WSL suspend, firewall drop). Both endpoints implement complementary application-layer heartbeats:

#### Server-Side (`ChatServer.java` / `ClientHandler.java`)
- **Idle timeout:** `DEFAULT_HEARTBEAT_TIMEOUT_MS = 30_000` (30 s), enforced with `socket.setSoTimeout(heartbeatTimeoutMs)` (configurable via constructor; disabled when `<= 0`).
- **Two-strike liveness check:**
  1. When `readLine()` throws `SocketTimeoutException` after **30 s** of silence and `awaitingPong` is `false`, the server sets `awaitingPong = true` and transmits `PING\n`.
  2. Any incoming line from the client (normally `PONG`, or any valid traffic) resets `awaitingPong = false`.
  3. If a second consecutive `SocketTimeoutException` occurs (**another 30 s** with no traffic — ~60 s total silence), the server logs a heartbeat timeout, exits the read loop, runs disconnect cleanup, and closes the socket.
- Any incoming client `PING` is answered immediately with `PONG`.

#### Client-Side (`ChatNetworkClient.cs`)
- **Idle probe interval:** `DefaultHeartbeatIntervalMs = 15_000` (15 s since the last received line of any kind; minimum clamped to `1_000 ms`).
- **`PONG` wait timeout:** `DefaultPongTimeoutMs = 10_000` (10 s; minimum clamped to `1_000 ms`).
- **Loop behavior:**
  - `ReceiveLoopAsync` updates `_lastReceivedTickMs` on every received line. Incoming `PING` frames are answered immediately with `PONG`, and both `PING` and `PONG` are handled internally (not emitted to the UI `LineReceived` event).
  - Once `15 s` elapse without receiving any frame from the server, `HeartbeatLoopAsync` sends `PING` (bounding the write itself to `10 s`) and waits up to `10 s` for `_lastReceivedTickMs` to advance past the `PING` send timestamp.
  - If the write stalls or no reply arrives within `10 s`, the client tears down the socket and fires `Disconnected("Connection lost (heartbeat timeout).")`.
- Because a healthy client probes every **15 s**, normal connections naturally keep the server's **30 s** idle timer satisfied while still detecting half-open links within **~25 s** on the client and **~60 s** on the server.

#### WPF Client Bounded Auto-Reconnect (`MainWindow.xaml.cs`)
- When an authenticated session drops unexpectedly (i.e., not a user-initiated `QUIT`/Disconnect, window close, or login rejection):
  - The client executes up to **5 automatic reconnect attempts** with bounded exponential backoff delays: **`1 s`, `2 s`, `4 s`, `8 s`, `15 s`**.
  - Each attempt opens a new TCP connection (`5 s` connect timeout), sends `LOGIN|<lastUsername>`, and waits up to `5 s` for `LOGIN_OK`.
  - After receiving `LOGIN_OK`, if the user was previously in a room other than `#general`, the client automatically sends `JOIN_ROOM|<lastRoom>` to restore room context (receiving replayed `HISTORY` and active room polls).
  - Auto-reconnect aborts immediately if the server rejects `LOGIN` with `ERROR` (for example, if another client claimed the username) or if the user cancels reconnection.
  - After 5 failed attempts, auto-reconnect stops and prompts the user to click **Connect** manually.

---

### 1.7 In-Memory Room History Replay

- Each `ChatRoom` maintains a thread-safe bounded FIFO buffer (`ArrayDeque<HistoryEntry>`) storing the **last 20** room `MSG` entries (`ChatRoom.MAX_HISTORY = 20`).
- **Scope:** Only room `MSG` messages (`timestamp`, `sender`, `text`) are recorded. `DM`, `SYS`, and `POLL_UPDATE` frames are excluded from the history buffer (polls are stored in a separate per-room map and synced via `POLL_UPDATE` / `POLL_VOTED`).
- **Persistence:** Strictly in-memory; history starts empty on server restart.
- **Replay triggers:**
  1. **`LOGIN`:** Immediately after `LOGIN_OK|<username>|general` and before room polls and the `SYS` join notice.
  2. **`JOIN_ROOM` (room switch):** Immediately after `JOIN_OK|<room>` and before room polls and the `SYS` join notice when moving from a different room. (Re-joining the room you are already in sends `JOIN_OK` and room polls without re-sending `HISTORY`.)
- **Ordering:** Entries are sent chronologically from oldest to newest as `HISTORY|<ts>|<room>|<sender>|<text>` frames so clients can visually distinguish history from live `MSG` traffic.

---

### 1.8 Concrete Wire-Level Example Session

Arrows indicate direction (`C -> S` = Client to Server, `S -> C` = Server to Client). Every line ends with `\n`.

```text
# 1. Login & initial room synchronization (with history replay)
C -> S: LOGIN|alice
S -> C: LOGIN_OK|alice|general
S -> C: HISTORY|14:20:05|general|bob|Welcome to #general!
S -> C: ROOM_LIST|3|general|2|random|0|tech|0
S -> C: USER_LIST|2|alice|general|bob|general
S -> C: SYS|14:21:10|general|alice joined #general.

# 2. Sending a message containing literal pipe '|', backslash '\', and newline '\n'
#    Raw message text: Path is C:\logs\net | line 1
#                      line 2
C -> S: MSG|Path is C:\\logs\\net \| line 1\nline 2
S -> C: MSG|14:21:18|general|alice|Path is C:\\logs\\net \| line 1\nline 2

# 3. Direct message
C -> S: DM|bob|Hey bob, check #tech!
S -> C: DM|14:21:25|alice|bob|Hey bob, check #tech!

# 4. Creating & voting on a live poll (0-based option index: 0 = TCP, 1 = UDP, 2 = QUIC)
C -> S: POLL_CREATE|Favorite transport?|TCP|UDP|QUIC
S -> C: POLL_UPDATE|1|general|alice|Favorite transport?|0|3|TCP|0|UDP|0|QUIC|0
S -> C: SYS|14:21:40|general|alice started Poll #1: Favorite transport?
C -> S: POLL_VOTE|1|0
S -> C: POLL_VOTED|1|0
S -> C: POLL_UPDATE|1|general|alice|Favorite transport?|1|3|TCP|1|UDP|0|QUIC|0

# 5. Switching rooms (replays target room history & polls)
C -> S: JOIN_ROOM|tech
S -> C: JOIN_OK|tech
S -> C: HISTORY|14:10:02|tech|bob|Testing raw sockets on WSL.
S -> C: ROOM_LIST|3|general|1|random|0|tech|1
S -> C: USER_LIST|2|alice|tech|bob|general
S -> C: SYS|14:22:01|tech|alice joined #tech.

# 6. Idle heartbeat exchange
C -> S: PING
S -> C: PONG

# 7. Graceful disconnect
C -> S: QUIT
```

---

## 2. UDP Minimal Utility Protocol

Implemented by the single-threaded POSIX C11 server (`udp-minimal/server/udp_server.c`) and the Java `DatagramSocket` CLI client (`udp-minimal/client/src/com/retele/udp/UdpClient.java`).

### 2.1 Transport & Datagram Validation

| Property | Specification |
| --- | --- |
| **Transport** | Raw IPv4 UDP (`AF_INET`, `SOCK_DGRAM`), default port `6000` (binds `0.0.0.0:<port>`, `SO_REUSEADDR = 1`) |
| **Framing** | Stateless request/response: **1 request datagram → 1 reply datagram** |
| **Encoding** | UTF-8 / ASCII text; server strips trailing `\r` and `\n` and skips leading ASCII whitespace |
| **Max Request Size** | **`1023` bytes** (`BUFFER_SIZE = 1024`, NUL-terminated; oversized packets detected via `recvfrom(..., MSG_TRUNC)`) |
| **Client Timeout** | `3000 ms` (`SO_TIMEOUT = 3000`) with per-request RTT measurement in milliseconds |
| **Graceful Shutdown** | Server handles `SIGINT` and `SIGTERM` via `sigaction` without `SA_RESTART` so `recvfrom()` unblocks cleanly |

### 2.2 Commands & Replies

Command keywords are matched **case-insensitively** and separated from arguments by ASCII whitespace.

| Request Datagram | Reply Datagram | Notes |
| --- | --- | --- |
| `PING` | `PONG` | Connectivity & RTT check |
| `TIME` | `TIME YYYY-MM-DD HH:MM:SS` | Server local date/time |
| `UPPER <text>` | `<TEXT>` | ASCII uppercase transform (up to 1023 bytes) |
| `REVERSE <text>` | `<txet>` | Byte-order reversal (up to 1023 bytes) |
| `HELP` | `Commands: PING \| TIME \| UPPER <text> \| REVERSE <text>` | Lists supported commands |

> The Java CLI client also recognizes `QUIT` / `EXIT` locally to close the client without sending a datagram.

### 2.3 Error Replies

| Condition | Exact Server Reply |
| --- | --- |
| `0`-byte datagram or whitespace-only payload | `ERR Empty command. Try: PING, TIME, UPPER <text>, REVERSE <text>` |
| Datagram length `>= 1024` bytes | `ERR Datagram too large (max 1023 bytes).` |
| Datagram contains an embedded NUL byte (`0x00`) | `ERR Invalid datagram (embedded NUL byte not allowed).` |
| `UPPER` without `<text>` | `ERR Usage: UPPER <text>` |
| `REVERSE` without `<text>` | `ERR Usage: REVERSE <text>` |
| Any unrecognized command | `ERR Unknown command '<up to 64 chars>'. Supported: PING, TIME, UPPER <text>, REVERSE <text>` |
