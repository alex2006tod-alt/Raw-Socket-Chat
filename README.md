# Computer Networks — Raw Socket Client-Server Suite (TCP & UDP)

Two independent bidirectional Client-Server applications built strictly with **raw sockets** and **standard libraries only** (zero HTTP, REST, WebSockets, Maven/Gradle, or NuGet dependencies):

1. **`tcp-chat-app/`** — Multi-Room Chat & Live Poll Application (**Java 17+ TCP Server** on Ubuntu WSL + **C# .NET 8 WPF Client** on Windows).
2. **`udp-minimal/`** — Minimalist Utility & Echo Application (**Single-Threaded C POSIX UDP Server** on Ubuntu WSL + **Java UDP CLI Client** on Windows).

---

## Repository Layout

```text
.
├── tcp-chat-app/
│   ├── server/                         # Java 17+ multi-threaded raw TCP server (Ubuntu WSL)
│   │   └── src/com/retele/chat/
│   │       ├── ChatServer.java
│   │       ├── ClientHandler.java
│   │       ├── ChatRoom.java
│   │       ├── Poll.java
│   │       └── Protocol.java
│   └── client/                         # C# .NET 8 WPF dark-mode client (Windows / Rider)
│       ├── TcpChatClient.sln
│       └── TcpChatClient/
│           ├── TcpChatClient.csproj
│           ├── Networking/
│           ├── Models/
│           ├── MainWindow.xaml(.cs)
│           ├── CreateRoomDialog.xaml(.cs)
│           └── CreatePollDialog.xaml(.cs)
├── udp-minimal/
│   ├── server/                         # C single-threaded POSIX UDP server (Ubuntu WSL)
│   │   ├── udp_server.c
│   │   └── Makefile
│   └── client/                         # Java interactive raw UDP CLI client (Windows / IntelliJ)
│       └── src/com/retele/udp/
│           └── UdpClient.java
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

---

## Step 2: Project 1 — TCP Multi-Room Chat & Live Polls

### Wire Protocol Summary
Newline-delimited (`\n`) UTF-8 text messages formatted as `COMMAND|arg1|arg2...` with backslash escaping (`\\`, `\|`, `\n`, `\r`) so arbitrary characters never break framing. TCP stream boundaries are handled with `BufferedReader` (Java) and `StreamReader` (C#).

Key commands:
- Client → Server: `LOGIN`, `MSG`, `DM`, `CREATE_ROOM`, `JOIN_ROOM`, `LIST_ROOMS`, `LIST_USERS`, `POLL_CREATE`, `POLL_VOTE`, `QUIT`
- Server → Client: `LOGIN_OK`, `JOIN_OK`, `ROOM_LIST`, `USER_LIST`, `MSG`, `DM`, `SYS`, `POLL_UPDATE`, `POLL_VOTED`, `ERROR`

### 2A. Compile & Start the Java TCP Server (Ubuntu WSL)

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
2. Send messages in `#general`, create a new room via **`+ New`**, and switch rooms in the sidebar.
3. Click any online user in the sidebar to pre-fill `/dm <user> <message>` and send private messages.
4. Click **`+ Create Poll`** (or type `/poll Favorite protocol?|TCP|UDP|QUIC`) and vote from multiple clients to watch vote counts and progress bars update live across all connected clients.

---

## Step 3: Project 2 — Minimalist UDP Utility & Echo App

### 3A. Compile & Start the C UDP Server (Ubuntu WSL)

Using `make`:

```bash
cd udp-minimal/server
make
./udp_server 6000
```

Or directly with `gcc` (if `make` is not installed):

```bash
cd udp-minimal/server
gcc -Wall -Wextra -Wpedantic -std=c11 -O2 -o udp_server udp_server.c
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
