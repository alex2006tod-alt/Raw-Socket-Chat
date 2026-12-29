package com.retele.chat;

import java.io.IOException;
import java.net.InetSocketAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.time.LocalTime;
import java.time.format.DateTimeFormatter;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.List;
import java.util.Locale;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.regex.Pattern;

/**
 * Multi-threaded raw TCP Multi-Room Chat & Live Poll Server.
 * Binds to 0.0.0.0 so Windows clients can connect via WSL Ubuntu IP.
 */
public class ChatServer {
    public static final int DEFAULT_PORT = 5000;
    public static final int DEFAULT_HEARTBEAT_TIMEOUT_MS = 30_000;
    public static final String DEFAULT_ROOM = "general";

    private static final List<String> DEFAULT_ROOMS = List.of(DEFAULT_ROOM, "tech", "random");
    private static final int MIN_POLL_OPTIONS = 2;
    private static final int MAX_POLL_OPTIONS = 6;
    private static final Pattern VALID_NAME = Pattern.compile("^[A-Za-z0-9_-]{1,24}$");
    private static final DateTimeFormatter TIME_FMT = DateTimeFormatter.ofPattern("HH:mm:ss");

    private final int port;
    private final int heartbeatTimeoutMs;
    private final ExecutorService executor = Executors.newCachedThreadPool();
    private final ConcurrentHashMap<String, ClientHandler> clientsByKey = new ConcurrentHashMap<>();
    private final ConcurrentHashMap<String, ChatRoom> roomsByKey = new ConcurrentHashMap<>();
    private final AtomicInteger pollIdSequence = new AtomicInteger(1);
    private final AtomicBoolean running = new AtomicBoolean(true);

    private volatile ServerSocket serverSocket;

    public ChatServer(int port) {
        this(port, DEFAULT_HEARTBEAT_TIMEOUT_MS);
    }

    public ChatServer(int port, int heartbeatTimeoutMs) {
        this.port = port;
        this.heartbeatTimeoutMs = heartbeatTimeoutMs;
        for (String room : DEFAULT_ROOMS) {
            roomsByKey.put(room, new ChatRoom(room));
        }
    }

    public int getHeartbeatTimeoutMs() {
        return heartbeatTimeoutMs;
    }

    public int getLocalPort() {
        ServerSocket ss = this.serverSocket;
        return ss != null ? ss.getLocalPort() : port;
    }

    public synchronized void bind() throws IOException {
        if (serverSocket == null) {
            ServerSocket ss = new ServerSocket();
            ss.setReuseAddress(true);
            ss.bind(new InetSocketAddress("0.0.0.0", port));
            serverSocket = ss;
        }
    }

    public void start() throws IOException {
        if (serverSocket == null) {
            bind();
        }

        log("START", "TCP Chat & Poll Server listening on 0.0.0.0:" + getLocalPort());
        log("INFO", "Default rooms ready: " + String.join(", ", DEFAULT_ROOMS));
        log("INFO", "Waiting for client connections...");

        while (running.get()) {
            try {
                Socket clientSocket = serverSocket.accept();
                clientSocket.setTcpNoDelay(true);
                ClientHandler handler = new ClientHandler(clientSocket, this);
                executor.execute(handler);
            } catch (IOException e) {
                if (running.get()) {
                    log("ERROR", "Accept failed: " + e.getMessage());
                }
            }
        }
    }

    public void shutdown() {
        if (!running.compareAndSet(true, false)) {
            return;
        }
        log("STOP", "Shutting down server...");
        for (ClientHandler client : clientsByKey.values()) {
            client.sendLine(Protocol.encode("SYS", now(), "", "Server is shutting down."));
            client.closeQuietly();
        }
        clientsByKey.clear();
        try {
            if (serverSocket != null && !serverSocket.isClosed()) {
                serverSocket.close();
            }
        } catch (IOException ignored) {
        }
        executor.shutdownNow();
    }

    public void handleLogin(ClientHandler handler, String requestedUsername) {
        if (!VALID_NAME.matcher(requestedUsername).matches()) {
            handler.sendError("Invalid username. Use 1-24 letters, digits, '_' or '-'.");
            return;
        }
        String key = requestedUsername.toLowerCase(Locale.ROOT);
        handler.setUsername(requestedUsername);
        if (clientsByKey.putIfAbsent(key, handler) != null) {
            handler.setUsername(null);
            log("AUTH", "Rejected duplicate username '" + requestedUsername + "' from " + handler.getRemoteAddress());
            handler.sendError("Username '" + requestedUsername + "' is already taken.");
            return;
        }

        ChatRoom defaultRoom = roomsByKey.get(DEFAULT_ROOM);
        defaultRoom.addMember(handler);
        handler.setCurrentRoom(defaultRoom);

        log("AUTH", "User '" + requestedUsername + "' logged in from " + handler.getRemoteAddress()
            + " -> #" + defaultRoom.getName());

        handler.sendLine(Protocol.encode("LOGIN_OK", requestedUsername, defaultRoom.getName()));
        sendRoomHistoryToClient(handler, defaultRoom);
        sendRoomPollsToClient(handler, defaultRoom);
        broadcastRoomAndUserLists();
        defaultRoom.broadcast(Protocol.encode("SYS", now(), defaultRoom.getName(),
            requestedUsername + " joined #" + defaultRoom.getName() + "."));
    }

    public void handleDisconnect(ClientHandler handler) {
        String username = handler.getUsername();
        if (username == null) {
            return;
        }
        String key = username.toLowerCase(Locale.ROOT);
        boolean removed = clientsByKey.remove(key, handler);
        ChatRoom room = handler.getCurrentRoom();
        if (room != null) {
            room.removeMember(handler);
            handler.setCurrentRoom(null);
            if (removed) {
                room.broadcast(Protocol.encode("SYS", now(), room.getName(),
                    username + " disconnected."));
            }
        }
        if (removed) {
            log("LEAVE", "User '" + username + "' left the server.");
            broadcastRoomAndUserLists();
        }
    }

    public void handleRoomMessage(ClientHandler sender, String text) {
        ChatRoom room = sender.getCurrentRoom();
        if (room == null) {
            sender.sendError("You are not in a room.");
            return;
        }
        String timestamp = now();
        room.recordMessage(timestamp, sender.getUsername(), text);
        String packet = Protocol.encode("MSG", timestamp, room.getName(), sender.getUsername(), text);
        room.broadcast(packet);
        log("MSG", "[#" + room.getName() + "] " + sender.getUsername() + ": " + text);
    }

    public void handleDirectMessage(ClientHandler sender, String targetName, String text) {
        ClientHandler target = clientsByKey.get(targetName.toLowerCase(Locale.ROOT));
        if (target == null) {
            sender.sendError("User '" + targetName + "' is not online.");
            return;
        }
        String timestamp = now();
        String packet = Protocol.encode("DM", timestamp, sender.getUsername(), target.getUsername(), text);
        target.sendLine(packet);
        if (target != sender) {
            sender.sendLine(packet);
        }
        log("DM", sender.getUsername() + " -> " + target.getUsername() + ": " + text);
    }

    public void handleCreateRoom(ClientHandler creator, String rawRoomName) {
        String roomName = rawRoomName.toLowerCase(Locale.ROOT);
        if (!VALID_NAME.matcher(roomName).matches()) {
            creator.sendError("Invalid room name. Use 1-24 letters, digits, '_' or '-'.");
            return;
        }
        ChatRoom newRoom = new ChatRoom(roomName);
        ChatRoom existing = roomsByKey.putIfAbsent(roomName, newRoom);
        if (existing != null) {
            creator.sendError("Room '#" + roomName + "' already exists.");
            return;
        }
        log("ROOM", "User '" + creator.getUsername() + "' created room #" + roomName);
        handleJoinRoom(creator, roomName);
    }

    public void handleJoinRoom(ClientHandler client, String rawRoomName) {
        String roomKey = rawRoomName.toLowerCase(Locale.ROOT);
        ChatRoom targetRoom = roomsByKey.get(roomKey);
        if (targetRoom == null) {
            client.sendError("Room '#" + rawRoomName + "' does not exist.");
            return;
        }
        ChatRoom previousRoom = client.getCurrentRoom();
        if (previousRoom == targetRoom) {
            client.sendLine(Protocol.encode("JOIN_OK", targetRoom.getName()));
            sendRoomPollsToClient(client, targetRoom);
            return;
        }

        if (previousRoom != null) {
            previousRoom.removeMember(client);
            previousRoom.broadcast(Protocol.encode("SYS", now(), previousRoom.getName(),
                client.getUsername() + " moved to #" + targetRoom.getName() + "."));
        }

        targetRoom.addMember(client);
        client.setCurrentRoom(targetRoom);

        log("ROOM", "User '" + client.getUsername() + "' joined #" + targetRoom.getName());

        client.sendLine(Protocol.encode("JOIN_OK", targetRoom.getName()));
        sendRoomHistoryToClient(client, targetRoom);
        sendRoomPollsToClient(client, targetRoom);
        broadcastRoomAndUserLists();
        targetRoom.broadcast(Protocol.encode("SYS", now(), targetRoom.getName(),
            client.getUsername() + " joined #" + targetRoom.getName() + "."));
    }

    public void handleCreatePoll(ClientHandler creator, String question, List<String> options) {
        ChatRoom room = creator.getCurrentRoom();
        if (room == null) {
            creator.sendError("Join a room before creating a poll.");
            return;
        }
        if (question == null || question.isBlank()) {
            creator.sendError("Poll question cannot be empty.");
            return;
        }
        if (options.size() < MIN_POLL_OPTIONS || options.size() > MAX_POLL_OPTIONS) {
            creator.sendError("A poll must have between " + MIN_POLL_OPTIONS + " and " + MAX_POLL_OPTIONS + " options.");
            return;
        }

        int pollId = pollIdSequence.getAndIncrement();
        Poll poll = new Poll(pollId, room.getName(), creator.getUsername(), question, options);
        room.addPoll(poll);

        log("POLL", "Poll #" + pollId + " created by " + creator.getUsername()
            + " in #" + room.getName() + ": \"" + question + "\" (" + options.size() + " options)");

        room.broadcast(poll.toUpdatePacket());
        room.broadcast(Protocol.encode("SYS", now(), room.getName(),
            creator.getUsername() + " started Poll #" + pollId + ": " + question));
    }

    public void handleVotePoll(ClientHandler voter, int pollId, int optionIndex) {
        ChatRoom room = voter.getCurrentRoom();
        if (room == null) {
            voter.sendError("You are not in a room.");
            return;
        }
        Poll poll = room.getPoll(pollId);
        if (poll == null) {
            voter.sendError("Poll #" + pollId + " was not found in #" + room.getName() + ".");
            return;
        }
        if (!poll.castVote(voter.getUsername(), optionIndex)) {
            voter.sendError("Invalid option index for Poll #" + pollId + ".");
            return;
        }

        log("POLL", "User '" + voter.getUsername() + "' voted option " + optionIndex + " on Poll #" + pollId);
        voter.sendLine(Protocol.encode("POLL_VOTED", String.valueOf(pollId), String.valueOf(optionIndex)));
        room.broadcast(poll.toUpdatePacket());
    }

    private void sendRoomHistoryToClient(ClientHandler client, ChatRoom room) {
        for (ChatRoom.HistoryEntry entry : room.getHistorySnapshot()) {
            client.sendLine(Protocol.encode(
                "HISTORY", entry.timestamp(), room.getName(), entry.sender(), entry.text()));
        }
    }

    private void sendRoomPollsToClient(ClientHandler client, ChatRoom room) {
        for (Poll poll : room.getPollsSnapshot()) {
            client.sendLine(poll.toUpdatePacket());
            Integer existingVote = poll.getUserVote(client.getUsername());
            if (existingVote != null) {
                client.sendLine(Protocol.encode("POLL_VOTED",
                    String.valueOf(poll.getId()), String.valueOf(existingVote)));
            }
        }
    }

    public void broadcastRoomAndUserLists() {
        String roomPacket = buildRoomListPacket();
        String userPacket = buildUserListPacket();
        for (ClientHandler client : clientsByKey.values()) {
            client.sendLine(roomPacket);
            client.sendLine(userPacket);
        }
    }

    public String buildRoomListPacket() {
        List<ChatRoom> sortedRooms = new ArrayList<>(roomsByKey.values());
        sortedRooms.sort(Comparator.comparing(ChatRoom::getName));

        List<String> fields = new ArrayList<>(2 + sortedRooms.size() * 2);
        fields.add("ROOM_LIST");
        fields.add(String.valueOf(sortedRooms.size()));
        for (ChatRoom room : sortedRooms) {
            fields.add(room.getName());
            fields.add(String.valueOf(room.getMemberCount()));
        }
        return Protocol.encode(fields);
    }

    public String buildUserListPacket() {
        List<ClientHandler> sortedUsers = new ArrayList<>();
        for (ClientHandler user : clientsByKey.values()) {
            if (user.getUsername() != null) {
                sortedUsers.add(user);
            }
        }
        sortedUsers.sort(Comparator.comparing(c -> c.getUsername().toLowerCase(Locale.ROOT)));

        List<String> fields = new ArrayList<>(2 + sortedUsers.size() * 2);
        fields.add("USER_LIST");
        fields.add(String.valueOf(sortedUsers.size()));
        for (ClientHandler user : sortedUsers) {
            ChatRoom room = user.getCurrentRoom();
            fields.add(user.getUsername());
            fields.add(room != null ? room.getName() : "");
        }
        return Protocol.encode(fields);
    }

    public String now() {
        return LocalTime.now().format(TIME_FMT);
    }

    public void log(String level, String message) {
        System.out.printf("[%s] [%-5s] %s%n", now(), level, message);
    }

    private static int parsePort(String raw) {
        try {
            int parsed = Integer.parseInt(raw.trim());
            if (parsed >= 1 && parsed <= 65535) {
                return parsed;
            }
        } catch (NumberFormatException ignored) {
        }
        System.err.println("Invalid port: " + raw + ". Using default " + DEFAULT_PORT);
        return DEFAULT_PORT;
    }

    public static void main(String[] args) {
        int port = args.length >= 1 ? parsePort(args[0]) : DEFAULT_PORT;
        ChatServer server = new ChatServer(port);
        Runtime.getRuntime().addShutdownHook(new Thread(server::shutdown, "server-shutdown"));
        try {
            server.start();
        } catch (IOException e) {
            System.err.println("Failed to start server on port " + port + ": " + e.getMessage());
            System.exit(1);
        }
    }
}
