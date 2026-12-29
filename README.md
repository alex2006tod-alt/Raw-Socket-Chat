# Computer Networks — Raw Socket Client-Server Suite (TCP & UDP)

Two independent bidirectional Client-Server applications built strictly with **raw sockets** and **standard libraries only** (zero HTTP, REST, WebSockets, Maven/Gradle, or runtime NuGet dependencies):

1. **`tcp-chat-app/`** — Multi-Room Chat & Live Poll Application (**Java 17+ TCP Server** on Ubuntu WSL + **C# .NET 8 WPF Client** on Windows).
2. **`udp-minimal/`** — Minimalist Utility & Echo Application (**Single-Threaded C POSIX UDP Server** on Ubuntu WSL + **Java UDP CLI Client** on Windows).

---

## Repository Layout

```text
.
├── .github/
│   └── workflows/
│       └── ci.yml                      # GitHub Actions CI (Ubuntu Java/C + Windows .NET WPF)
├── docs/
│   └── images/                         # Demo screenshots & captures (placeholder directory)
├── scripts/
│   ├── run-tcp-server.sh               # Compile & run Java TCP server (Linux/WSL/macOS)
│   ├── run-udp-server.sh               # Build & run C UDP server (Linux/WSL/macOS)
│   └── test-udp-server.sh              # Automated UDP server smoke tests (loopback)
├── tcp-chat-app/
│   ├── server/                         # Java 17+ multi-threaded raw TCP server (Ubuntu WSL)
│   │   ├── src/com/retele/chat/
│   │   │   ├── ChatServer.java
│   │   │   ├── ClientHandler.java
│   │   │   ├── ChatRoom.java
│   │   │   ├── Poll.java
│   │   │   └── Protocol.java
│   │   └── test/com/retele/chat/       # Zero-dependency unit & loopback integration tests
│   │       ├── ProtocolTest.java
│   │       ├── PollTest.java
│   │       └── IntegrationTest.java
│   └── client/                         # C# .NET 8 WPF dark-mode client (Windows / Rider)
│       ├── TcpChatClient.sln
│       ├── TcpChatClient/
│       │   ├── TcpChatClient.csproj
│       │   ├── Networking/             # ChatNetworkClient.cs (heartbeat), Protocol.cs
│       │   ├── Models/
│       │   ├── MainWindow.xaml(.cs)    # Multi-room UI, history, polls, auto-reconnect
│       │   ├── CreateRoomDialog.xaml(.cs)
│       │   └── CreatePollDialog.xaml(.cs)
│       └── TcpChatClient.Tests/        # xUnit protocol & framing parity tests
├── udp-minimal/
│   ├── server/                         # C11 single-threaded POSIX UDP server (Ubuntu WSL)
│   │   ├── udp_server.c
│   │   └── Makefile
│   └── client/                         # Java interactive raw UDP CLI client (Windows / IntelliJ)
│       └── src/com/retele/udp/
│           └── UdpClient.java
├── Makefile                            # Root shortcuts for building, running & testing
├── PROTOCOL.md                         # Full TCP & UDP wire protocol specification
└── README.md
```

---

## Step 1: Ubuntu WSL Prerequisites & IP Address

Open an **Ubuntu WSL** terminal and check your WSL IP address:

```bash
hostname -I
```

Take the first IPv4 address printed (for example `172.24.160.12`). Both servers bind to `0.0.0.0`, so Windows clients can connect directly to this IP.

If `gcc`, `make`, or `javac` are not yet installed inside Ubuntu WSL, install them once:

```bash
sudo apt update && sudo apt install -y build-essential openjdk-17-jdk
```

Navigate to your project folder inside WSL (for example, `/mnt/c/path/to/Retele_proj`):

```bash
cd /mnt/c/path/to/Retele_proj
```

### Quick-Start Commands (Root `Makefile` & Scripts)

From Ubuntu WSL / Linux / macOS:

```bash
make tcp-server     # Compile & launch Java TCP Chat Server on port 5000 (or scripts/run-tcp-server.sh)
make udp-server     # Compile & launch C UDP Utility Server on port 6000 (or scripts/run-udp-server.sh)
make test-java      # Compile & run zero-dependency Java unit + integration tests (java -ea)
make test-udp       # Build C UDP server & run loopback smoke tests (scripts/test-udp-server.sh)
```

From Windows PowerShell (C# WPF client & xUnit tests):

```powershell
dotnet test tcp-chat-app\client\TcpChatClient.sln
dotnet run --project tcp-chat-app\client\TcpChatClient\TcpChatClient.csproj
```

---

## Step 2: Project 1 — TCP Multi-Room Chat & Live Polls

### Wire Protocol Summary

See **[PROTOCOL.md](PROTOCOL.md)** for the complete wire specification, escaping edge cases, validation rules, and concrete frame examples.

Newline-delimited (`\n`) UTF-8 (no BOM) text messages formatted as `COMMAND|arg1|arg2...` with backslash escaping (`\\`, `\|`, `\n`, `\r`) so arbitrary characters never break framing. TCP stream boundaries are handled with `BufferedReader` (Java) and `StreamReader` (C#).

- **Client → Server:** `LOGIN`, `MSG`, `DM`, `CREATE_ROOM`, `JOIN_ROOM`, `LIST_ROOMS`, `LIST_USERS`, `POLL_CREATE`, `POLL_VOTE`, `PING`, `PONG`, `QUIT`
- **Server → Client:** `LOGIN_OK`, `JOIN_OK`, `HISTORY`, `MSG`, `DM`, `SYS`, `ROOM_LIST`, `USER_LIST`, `POLL_UPDATE`, `POLL_VOTED`, `PING`, `PONG`, `ERROR`
- **Room History Replay (`HISTORY`):** Each room retains the last **20** messages in memory and replays them chronologically on `LOGIN` and room-switch `JOIN_ROOM`.
- **Heartbeat (`PING`/`PONG`) & Auto-Reconnect:** The C# client probes after `15 s` idle (`10 s` `PONG` timeout) and performs bounded exponential-backoff auto-reconnect (`1s, 2s, 4s, 8s, 15s`, re-joining the previous room); the Java server probes idle connections after `30 s` and reaps unresponsive half-open sockets.

```mermaid
sequenceDiagram
    participant C as WPF Client (C#)
    participant S as TCP Chat Server (Java)

    C->>S: TCP Connect (0.0.0.0:5000)
    C->>S: LOGIN|alice
    S-->>C: LOGIN_OK|alice|general
    S-->>C: HISTORY|14:20:05|general|bob|Welcome to #general!
    S-->>C: ROOM_LIST|3|general|2|random|0|tech|0
    S-->>C: USER_LIST|2|alice|general|bob|general
    S-->>C: SYS|14:21:10|general|alice joined #general.

    C->>S: MSG|Hello everyone!
    S-->>C: MSG|14:21:18|general|alice|Hello everyone!

    C->>S: POLL_CREATE|Favorite protocol?|TCP|UDP|QUIC
    S-->>C: POLL_UPDATE|1|general|alice|Favorite protocol?|0|3|TCP|0|UDP|0|QUIC|0
    C->>S: POLL_VOTE|1|0
    S-->>C: POLL_VOTED|1|0
    S-->>C: POLL_UPDATE|1|general|alice|Favorite protocol?|1|3|TCP|1|UDP|0|QUIC|0

    Note over C,S: Idle heartbeat (client 15s / server 30s)
    C->>S: PING
    S-->>C: PONG

    C->>S: QUIT
    S-->>C: TCP Close & room disconnect broadcast
```

### 2A. Compile & Start the Java TCP Server (Ubuntu WSL)

Using the root `Makefile` or helper script:

```bash
make tcp-server
# or: bash scripts/run-tcp-server.sh 5000
```

Or manually:

```bash
cd tcp-chat-app/server
mkdir -p out
javac -d out src/com/retele/chat/*.java
java -cp out com.retele.chat.ChatServer 5000
```

> You can also open `tcp-chat-app/server` in **IntelliJ IDEA** (mark `src` as Sources Root if prompted) and run `com.retele.chat.ChatServer`.

### 2B. Run the C# WPF Client on Windows (JetBrains Rider or CLI)

**Option 1 — JetBrains Rider (Recommended):**
1. Open `tcp-chat-app/client/TcpChatClient.sln` in JetBrains Rider.
2. Run the `TcpChatClient` configuration.
3. To demonstrate real-time concurrency, enable **"Allow multiple instances"** in Rider's Run Configuration (or launch additional instances via terminal below) and run 2–3 clients simultaneously with different usernames.

**Option 2 — PowerShell / Terminal (`dotnet run`):**
Open two or more Windows PowerShell terminals and run:

```powershell
cd tcp-chat-app\client\TcpChatClient
dotnet run
```

### 2C. Demo Walkthrough (TCP)
1. In each WPF window, enter the **WSL IP** (from `hostname -I`), Port **`5000`**, and a unique username (e.g., `alice`, `bob`). Try connecting a second client with `alice` to verify duplicate username rejection.
2. Send messages in `#general`, create a new room via **`+ New`**, and switch rooms in the sidebar (observe `HISTORY` replay when entering a room with prior messages).
3. Click any online user in the sidebar to pre-fill `/dm <user> <message>` and send private messages.
4. Click **`+ Create Poll`** (or type `/poll Favorite protocol?|TCP|UDP|QUIC`) and vote from multiple clients to watch vote counts and progress bars update live across all connected clients.

---

## Step 3: Project 2 — Minimalist UDP Utility & Echo App

### 3A. Compile & Start the C UDP Server (Ubuntu WSL)

Using the root `Makefile` or helper script:

```bash
make udp-server
# or: bash scripts/run-udp-server.sh 6000
```

Or inside `udp-minimal/server`:

```bash
cd udp-minimal/server
make
./udp_server 6000
```

Or directly with `gcc` (if `make` is not installed):

```bash
cd udp-minimal/server
gcc -Wall -Wextra -Wpedantic -Werror -std=c11 -O2 -o udp_server udp_server.c
./udp_server 6000
```

### 3B. Compile & Run the Java UDP Client on Windows (IntelliJ IDEA or Terminal)

**Option 1 — IntelliJ IDEA:**
1. Open `udp-minimal/client` in IntelliJ IDEA.
2. Run `com.retele.udp.UdpClient`.

**Option 2 — Windows PowerShell:**

```powershell
cd udp-minimal\client
mkdir -Force out | Out-Null
javac -d out src\com\retele\udp\UdpClient.java
java -cp out com.retele.udp.UdpClient
```

(You can also pass IP and port as arguments: `java -cp out com.retele.udp.UdpClient <WSL_IP> 6000`.)

### 3C. Sample UDP Session

```text
udp> PING
Reply from 172.24.160.12:6000 (RTT: 0.74 ms): PONG
udp> TIME
Reply from 172.24.160.12:6000 (RTT: 0.51 ms): TIME 2026-11-22 11:05:12
udp> UPPER hello computer networks
Reply from 172.24.160.12:6000 (RTT: 0.48 ms): HELLO COMPUTER NETWORKS
udp> REVERSE sockets
Reply from 172.24.160.12:6000 (RTT: 0.44 ms): stekcos
udp> QUIT
```

If the server is stopped or unreachable, the client cleanly reports a **3000 ms timeout** instead of hanging indefinitely.

---

## Step 4: Automated Testing & CI

- **Java TCP Server Tests (zero-dependency, `java -ea`):**
  ```bash
  make test-java
  ```
- **C UDP Server Smoke Tests (loopback):**
  ```bash
  make test-udp
  # or: bash scripts/test-udp-server.sh
  ```
- **C# WPF Client & Protocol Parity Tests (Windows):**
  ```powershell
  dotnet test tcp-chat-app\client\TcpChatClient.sln
  ```
- **Continuous Integration:** [`.github/workflows/ci.yml`](.github/workflows/ci.yml) runs both the Ubuntu Java/C build-and-test suite and the Windows `.NET 8` WPF build-and-test suite automatically on every push and pull request.

---

## Screenshots & Demo

Captures are stored under [`docs/images/`](docs/images/). Add screenshots to that directory using the filenames below and uncomment the Markdown embeds to display them directly here:

- **`docs/images/tcp-chat-demo.png`** — Multi-client WPF dark-mode session showing `#general` / custom rooms, history replay, `/dm` private messages, and live poll progress bars updating across windows.
- **`docs/images/udp-session.png`** — Split-terminal capture of the POSIX C UDP server logs alongside the Java UDP client measuring per-datagram RTT.

<!-- Uncomment after adding captures under docs/images/:
### TCP Multi-Room Chat & Live Polls (WPF Client)
![TCP Chat & Live Poll Demo](docs/images/tcp-chat-demo.png)

### Minimalist UDP Server & Java CLI Client
![UDP Utility Session](docs/images/udp-session.png)
-->
