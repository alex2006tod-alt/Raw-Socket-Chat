package com.retele.chat;

import java.io.BufferedReader;
import java.io.BufferedWriter;
import java.io.IOException;
import java.io.InputStreamReader;
import java.io.OutputStreamWriter;
import java.net.Socket;
import java.net.SocketTimeoutException;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;

/**
 * Handles a single client TCP connection on its own worker thread.
 * Uses BufferedReader for reliable newline-framed TCP message reading.
 */
public class ClientHandler implements Runnable {
    private final Socket socket;
    private final ChatServer server;
    private final String remoteAddress;
    private final Object writeLock = new Object();

    private BufferedWriter out;
    private volatile String username;
    private volatile ChatRoom currentRoom;
    private volatile boolean closed = false;

    public ClientHandler(Socket socket, ChatServer server) {
        this.socket = socket;
        this.server = server;
        this.remoteAddress = socket.getInetAddress().getHostAddress() + ":" + socket.getPort();
    }

    public String getUsername() {
        return username;
    }

    void setUsername(String username) {
        this.username = username;
    }

    public String getRemoteAddress() {
        return remoteAddress;
    }

    public ChatRoom getCurrentRoom() {
        return currentRoom;
    }

    void setCurrentRoom(ChatRoom room) {
        this.currentRoom = room;
    }

    public void sendLine(String line) {
        if (closed) {
            return;
        }
        synchronized (writeLock) {
            if (closed || out == null) {
                return;
            }
            try {
                out.write(line);
                out.write('\n');
                out.flush();
            } catch (IOException e) {
                server.log("WARN", "Send failed to " + describeClient() + ": " + e.getMessage());
                closeQuietly();
            }
        }
    }

    public void sendError(String message) {
        sendLine(Protocol.encode("ERROR", message));
    }

    private String describeClient() {
        return username != null ? (username + "@" + remoteAddress) : remoteAddress;
    }

    @Override
    public void run() {
        server.log("CONN", "Accepted TCP connection from " + remoteAddress);
        try (
            BufferedReader in = new BufferedReader(
                new InputStreamReader(socket.getInputStream(), StandardCharsets.UTF_8));
            BufferedWriter writer = new BufferedWriter(
                new OutputStreamWriter(socket.getOutputStream(), StandardCharsets.UTF_8))
        ) {
            synchronized (writeLock) {
                this.out = writer;
            }

            int heartbeatTimeoutMs = server.getHeartbeatTimeoutMs();
            if (heartbeatTimeoutMs > 0) {
                socket.setSoTimeout(heartbeatTimeoutMs);
            }

            boolean awaitingPong = false;
            while (!closed) {
                String rawLine;
                try {
                    rawLine = in.readLine();
                } catch (SocketTimeoutException e) {
                    if (!awaitingPong) {
                        awaitingPong = true;
                        sendLine("PING");
                        continue;
                    }
                    server.log("WARN", "Heartbeat timeout for " + describeClient() + "; closing connection.");
                    break;
                }
                if (rawLine == null) {
                    break;
                }
                awaitingPong = false;
                if (rawLine.isEmpty()) {
                    continue;
                }
                handleLine(rawLine);
            }
        } catch (IOException e) {
            if (!closed) {
                server.log("INFO", "Connection lost for " + describeClient() + ": " + e.getMessage());
            }
        } finally {
            server.handleDisconnect(this);
            closeQuietly();
            server.log("DISC", "Closed connection for " + describeClient());
        }
    }

    private void handleLine(String rawLine) {
        List<String> fields = Protocol.decode(rawLine);
        if (fields.isEmpty()) {
            return;
        }
        String command = fields.get(0).trim().toUpperCase(Locale.ROOT);

        if ("PING".equals(command)) {
            sendLine("PONG");
            return;
        }
        if ("PONG".equals(command)) {
            return;
        }
        if ("QUIT".equals(command)) {
            closed = true;
            return;
        }

        if (username == null) {
            handleUnauthenticatedCommand(command, fields);
            return;
        }

        switch (command) {
            case "MSG" -> {
                if (fields.size() >= 2 && !fields.get(1).trim().isEmpty()) {
                    server.handleRoomMessage(this, fields.get(1));
                }
            }
            case "DM" -> {
                if (fields.size() < 3 || fields.get(1).trim().isEmpty() || fields.get(2).trim().isEmpty()) {
                    sendError("Usage: /dm <username> <message>");
                    return;
                }
                server.handleDirectMessage(this, fields.get(1).trim(), fields.get(2));
            }
            case "CREATE_ROOM" -> {
                String roomName = trimmedArg(fields, 1);
                if (roomName.isEmpty()) {
                    sendError("Room name is required.");
                    return;
                }
                server.handleCreateRoom(this, roomName);
            }
            case "JOIN_ROOM" -> {
                String roomName = trimmedArg(fields, 1);
                if (roomName.isEmpty()) {
                    sendError("Room name is required.");
                    return;
                }
                server.handleJoinRoom(this, roomName);
            }
            case "LIST_ROOMS" -> sendLine(server.buildRoomListPacket());
            case "LIST_USERS" -> sendLine(server.buildUserListPacket());
            case "POLL_CREATE" -> handlePollCreate(fields);
            case "POLL_VOTE" -> handlePollVote(fields);
            case "LOGIN" -> sendError("Already logged in as " + username + ".");
            default -> sendError("Unknown command: " + command);
        }
    }

    private void handleUnauthenticatedCommand(String command, List<String> fields) {
        if (!"LOGIN".equals(command)) {
            sendError("Please log in first using LOGIN|<username>.");
            return;
        }
        String requested = trimmedArg(fields, 1);
        if (requested.isEmpty()) {
            sendError("Username is required.");
            return;
        }
        server.handleLogin(this, requested);
    }

    private void handlePollCreate(List<String> fields) {
        if (fields.size() < 4) {
            sendError("A poll needs a question and at least 2 options.");
            return;
        }
        String question = fields.get(1).trim();
        List<String> options = new ArrayList<>();
        for (int i = 2; i < fields.size(); i++) {
            String opt = fields.get(i).trim();
            if (!opt.isEmpty()) {
                options.add(opt);
            }
        }
        server.handleCreatePoll(this, question, options);
    }

    private void handlePollVote(List<String> fields) {
        if (fields.size() < 3) {
            sendError("Usage: POLL_VOTE|<pollId>|<optionIndex>");
            return;
        }
        try {
            int pollId = Integer.parseInt(fields.get(1).trim());
            int optionIndex = Integer.parseInt(fields.get(2).trim());
            server.handleVotePoll(this, pollId, optionIndex);
        } catch (NumberFormatException e) {
            sendError("Poll ID and option index must be integers.");
        }
    }

    private static String trimmedArg(List<String> fields, int index) {
        return index < fields.size() ? fields.get(index).trim() : "";
    }

    public void closeQuietly() {
        closed = true;
        synchronized (writeLock) {
            this.out = null;
        }
        try {
            if (!socket.isClosed()) {
                socket.close();
            }
        } catch (IOException ignored) {
        }
    }
}
