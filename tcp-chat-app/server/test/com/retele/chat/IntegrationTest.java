package com.retele.chat;

import java.io.BufferedReader;
import java.io.BufferedWriter;
import java.io.IOException;
import java.io.InputStreamReader;
import java.io.OutputStreamWriter;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;
import java.util.Objects;
import java.util.function.Predicate;

/**
 * Standalone zero-dependency TCP loopback integration tests for {@link ChatServer}.
 * Run with: java -ea com.retele.chat.IntegrationTest
 */
public final class IntegrationTest {
    private static final int SOCKET_TIMEOUT_MS = 3_000;
    private static int passed = 0;

    private IntegrationTest() {}

    @FunctionalInterface
    private interface ThrowingRunnable {
        void run() throws Exception;
    }

    public static void main(String[] args) throws Exception {
        ensureAssertionsEnabled();

        run("testDuplicateUsernameRejection", IntegrationTest::testDuplicateUsernameRejection);
        run("testRoomBroadcast", IntegrationTest::testRoomBroadcast);
        run("testRoomCreationSwitchingAndHistoryReplay", IntegrationTest::testRoomCreationSwitchingAndHistoryReplay);
        run("testDirectMessageAndOfflineError", IntegrationTest::testDirectMessageAndOfflineError);
        run("testPollCreationAndVoting", IntegrationTest::testPollCreationAndVoting);
        run("testHeartbeatPingPongAndHalfOpenDisconnect", IntegrationTest::testHeartbeatPingPongAndHalfOpenDisconnect);
        run("testCleanQuitBroadcastsDisconnectAndUpdatesUserList", IntegrationTest::testCleanQuitBroadcastsDisconnectAndUpdatesUserList);

        System.out.println("IntegrationTest: ALL " + passed + " TESTS PASSED");
    }

    private static void ensureAssertionsEnabled() {
        boolean enabled = false;
        assert (enabled = true);
        if (!enabled) {
            throw new IllegalStateException("Assertions must be enabled. Run with: java -ea ...");
        }
    }

    private static void run(String name, ThrowingRunnable test) throws Exception {
        test.run();
        passed++;
        System.out.println("  [PASS] " + name);
    }

    private static void assertEquals(Object expected, Object actual, String message) {
        assert Objects.equals(expected, actual)
            : message + " | expected=<" + expected + "> actual=<" + actual + ">";
    }

    private static final class ServerFixture implements AutoCloseable {
        private final ChatServer server;
        private final Thread thread;

        ServerFixture(int heartbeatTimeoutMs) throws IOException {
            this.server = new ChatServer(0, heartbeatTimeoutMs);
            this.server.bind();
            this.thread = new Thread(() -> {
                try {
                    server.start();
                } catch (IOException e) {
                    throw new RuntimeException("ChatServer failed in test fixture", e);
                }
            }, "test-chat-server-" + server.getLocalPort());
            this.thread.setDaemon(true);
            this.thread.start();
        }

        int getPort() {
            return server.getLocalPort();
        }

        @Override
        public void close() {
            server.shutdown();
            try {
                thread.join(2_000);
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
            }
        }
    }

    private static final class TestClient implements AutoCloseable {
        private final Socket socket;
        private final BufferedReader in;
        private final BufferedWriter out;

        TestClient(int port) throws IOException {
            this.socket = new Socket("127.0.0.1", port);
            this.socket.setTcpNoDelay(true);
            this.socket.setSoTimeout(SOCKET_TIMEOUT_MS);
            this.in = new BufferedReader(new InputStreamReader(socket.getInputStream(), StandardCharsets.UTF_8));
            this.out = new BufferedWriter(new OutputStreamWriter(socket.getOutputStream(), StandardCharsets.UTF_8));
        }

        void send(String... fields) throws IOException {
            sendRaw(Protocol.encode(fields));
        }

        void sendRaw(String line) throws IOException {
            out.write(line);
            out.write('\n');
            out.flush();
        }

        String readRawLine() throws IOException {
            return in.readLine();
        }

        List<String> readPacket() throws IOException {
            String line = in.readLine();
            assert line != null : "Unexpected EOF while reading packet from server";
            return Protocol.decode(line);
        }

        List<String> readUntil(Predicate<List<String>> predicate, boolean autoPong) throws IOException {
            for (int attempts = 0; attempts < 200; attempts++) {
                List<String> pkt = readPacket();
                if (autoPong && pkt.size() == 1 && "PING".equals(pkt.get(0))) {
                    sendRaw("PONG");
                    continue;
                }
                if (predicate.test(pkt)) {
                    return pkt;
                }
            }
            throw new AssertionError("Did not receive matching packet within 200 packets");
        }

        List<String> readUntil(Predicate<List<String>> predicate) throws IOException {
            return readUntil(predicate, false);
        }

        List<List<String>> drainUntilPong() throws IOException {
            sendRaw("PING");
            List<List<String>> collected = new ArrayList<>();
            for (int attempts = 0; attempts < 200; attempts++) {
                List<String> pkt = readPacket();
                if (pkt.size() == 1 && "PONG".equals(pkt.get(0))) {
                    return collected;
                }
                collected.add(pkt);
            }
            throw new AssertionError("Did not receive PONG within 200 packets");
        }

        void loginAndSync(String username) throws IOException {
            send("LOGIN", username);
            List<String> loginOk = readPacket();
            assertEquals(List.of("LOGIN_OK", username, "general"), loginOk,
                "Expected LOGIN_OK for " + username);
            drainUntilPong();
        }

        @Override
        public void close() {
            try {
                socket.close();
            } catch (IOException ignored) {
            }
        }
    }

    private static void testDuplicateUsernameRejection() throws Exception {
        try (ServerFixture fixture = new ServerFixture(ChatServer.DEFAULT_HEARTBEAT_TIMEOUT_MS);
             TestClient first = new TestClient(fixture.getPort());
             TestClient second = new TestClient(fixture.getPort())) {

            first.send("LOGIN", "alice");
            List<String> ok = first.readPacket();
            assertEquals(List.of("LOGIN_OK", "alice", "general"), ok, "First LOGIN|alice accepted");
            first.drainUntilPong();

            second.send("LOGIN", "alice");
            List<String> dupExact = second.readPacket();
            assertEquals("ERROR", dupExact.get(0), "Exact duplicate username must return ERROR");
            assert dupExact.size() >= 2 && dupExact.get(1).contains("already taken")
                : "Expected 'already taken' error, got: " + dupExact;

            second.send("LOGIN", "ALICE");
            List<String> dupCase = second.readPacket();
            assertEquals("ERROR", dupCase.get(0), "Case-insensitive duplicate username must return ERROR");
            assert dupCase.size() >= 2 && dupCase.get(1).contains("already taken")
                : "Expected 'already taken' error for ALICE, got: " + dupCase;

            second.send("LOGIN", "bob");
            List<String> bobOk = second.readPacket();
            assertEquals(List.of("LOGIN_OK", "bob", "general"), bobOk,
                "Second client can still log in with a free username after rejection");
        }
    }

    private static void testRoomBroadcast() throws Exception {
        try (ServerFixture fixture = new ServerFixture(ChatServer.DEFAULT_HEARTBEAT_TIMEOUT_MS);
             TestClient alice = new TestClient(fixture.getPort());
             TestClient bob = new TestClient(fixture.getPort())) {

            alice.loginAndSync("alice");
            bob.loginAndSync("bob");
            alice.drainUntilPong();

            String text = "Hello #general! pipes | backslashes \\ and\nnewlines";
            alice.send("MSG", text);

            List<String> aliceMsg = alice.readUntil(p -> "MSG".equals(p.get(0)));
            List<String> bobMsg = bob.readUntil(p -> "MSG".equals(p.get(0)));

            assertEquals(5, aliceMsg.size(), "MSG packet should have 5 fields");
            assertEquals("general", aliceMsg.get(2), "Room name in alice MSG");
            assertEquals("alice", aliceMsg.get(3), "Sender in alice MSG");
            assertEquals(text, aliceMsg.get(4), "Escaped payload preserved for alice");

            assertEquals(5, bobMsg.size(), "MSG packet for bob should have 5 fields");
            assertEquals("general", bobMsg.get(2), "Room name in bob MSG");
            assertEquals("alice", bobMsg.get(3), "Sender in bob MSG");
            assertEquals(text, bobMsg.get(4), "Escaped payload preserved for bob");
        }
    }

    private static void testRoomCreationSwitchingAndHistoryReplay() throws Exception {
        try (ServerFixture fixture = new ServerFixture(ChatServer.DEFAULT_HEARTBEAT_TIMEOUT_MS);
             TestClient alice = new TestClient(fixture.getPort());
             TestClient bob = new TestClient(fixture.getPort());
             TestClient charlie = new TestClient(fixture.getPort())) {

            alice.loginAndSync("alice");
            bob.loginAndSync("bob");
            alice.drainUntilPong();

            // 1. Alice creates custom room #dev and posts 25 messages.
            alice.send("CREATE_ROOM", "dev");
            List<String> createJoinOk = alice.readUntil(p -> "JOIN_OK".equals(p.get(0)));
            assertEquals(List.of("JOIN_OK", "dev"), createJoinOk, "CREATE_ROOM joins #dev");
            alice.drainUntilPong();
            bob.drainUntilPong();

            for (int i = 1; i <= 25; i++) {
                alice.send("MSG", "dev-msg-" + i);
            }
            alice.readUntil(p -> "MSG".equals(p.get(0)) && p.size() == 5 && "dev-msg-25".equals(p.get(4)));

            // 2. Bob joins #dev and must receive the last 20 messages (6..25) immediately after JOIN_OK.
            bob.send("JOIN_ROOM", "dev");
            List<String> bobJoinOk = bob.readPacket();
            assertEquals(List.of("JOIN_OK", "dev"), bobJoinOk, "Bob receives JOIN_OK|dev");

            for (int expectedIdx = 6; expectedIdx <= 25; expectedIdx++) {
                List<String> hist = bob.readPacket();
                assertEquals(5, hist.size(), "HISTORY packet must have 5 fields: " + hist);
                assertEquals("HISTORY", hist.get(0), "Expected HISTORY right after JOIN_OK");
                assert !hist.get(1).isBlank() : "HISTORY timestamp must not be blank";
                assertEquals("dev", hist.get(2), "HISTORY room name");
                assertEquals("alice", hist.get(3), "HISTORY sender");
                assertEquals("dev-msg-" + expectedIdx, hist.get(4),
                    "HISTORY message must be in chronological order");
            }
            bob.drainUntilPong();

            // 3. Re-joining the same room (#dev) must NOT replay duplicate history.
            bob.send("JOIN_ROOM", "dev");
            List<List<String>> rejoinPackets = bob.drainUntilPong();
            assert !rejoinPackets.isEmpty() && List.of("JOIN_OK", "dev").equals(rejoinPackets.get(0))
                : "Expected JOIN_OK|dev on re-join, got: " + rejoinPackets;
            for (List<String> pkt : rejoinPackets) {
                assert !"HISTORY".equals(pkt.get(0))
                    : "Re-joining same room must not replay duplicate HISTORY: " + pkt;
            }

            // 4. Switch Alice back to #general, send 25 messages, then connect Charlie to verify LOGIN history replay.
            alice.send("JOIN_ROOM", "general");
            alice.readUntil(p -> List.of("JOIN_OK", "general").equals(p));
            alice.drainUntilPong();

            for (int i = 1; i <= 25; i++) {
                alice.send("MSG", "gen-msg-" + i);
            }
            alice.readUntil(p -> "MSG".equals(p.get(0)) && p.size() == 5 && "gen-msg-25".equals(p.get(4)));

            charlie.send("LOGIN", "charlie");
            List<String> charlieLoginOk = charlie.readPacket();
            assertEquals(List.of("LOGIN_OK", "charlie", "general"), charlieLoginOk,
                "Charlie receives LOGIN_OK|charlie|general");

            for (int expectedIdx = 6; expectedIdx <= 25; expectedIdx++) {
                List<String> hist = charlie.readPacket();
                assertEquals(5, hist.size(), "LOGIN HISTORY packet must have 5 fields: " + hist);
                assertEquals("HISTORY", hist.get(0), "Expected HISTORY right after LOGIN_OK");
                assert !hist.get(1).isBlank() : "LOGIN HISTORY timestamp must not be blank";
                assertEquals("general", hist.get(2), "LOGIN HISTORY room");
                assertEquals("alice", hist.get(3), "LOGIN HISTORY sender");
                assertEquals("gen-msg-" + expectedIdx, hist.get(4),
                    "LOGIN HISTORY message must be in chronological order");
            }
        }
    }

    private static void testDirectMessageAndOfflineError() throws Exception {
        try (ServerFixture fixture = new ServerFixture(ChatServer.DEFAULT_HEARTBEAT_TIMEOUT_MS);
             TestClient alice = new TestClient(fixture.getPort());
             TestClient bob = new TestClient(fixture.getPort());
             TestClient charlie = new TestClient(fixture.getPort())) {

            alice.loginAndSync("alice");
            bob.loginAndSync("bob");
            charlie.loginAndSync("charlie");
            alice.drainUntilPong();
            bob.drainUntilPong();

            alice.send("DM", "bob", "secret note | for bob");

            List<String> bobDm = bob.readUntil(p -> "DM".equals(p.get(0)));
            List<String> aliceDm = alice.readUntil(p -> "DM".equals(p.get(0)));

            assertEquals(5, bobDm.size(), "DM packet for target has 5 fields");
            assertEquals("alice", bobDm.get(2), "DM sender on target");
            assertEquals("bob", bobDm.get(3), "DM recipient on target");
            assertEquals("secret note | for bob", bobDm.get(4), "DM body on target");

            assertEquals(5, aliceDm.size(), "DM echo for sender has 5 fields");
            assertEquals("alice", aliceDm.get(2), "DM sender echo");
            assertEquals("bob", aliceDm.get(3), "DM recipient echo");
            assertEquals("secret note | for bob", aliceDm.get(4), "DM body echo");

            // Charlie must NOT have received the DM.
            List<List<String>> charliePackets = charlie.drainUntilPong();
            for (List<String> pkt : charliePackets) {
                assert !"DM".equals(pkt.get(0)) : "Third party must not receive DM: " + pkt;
            }

            // Offline target must produce ERROR.
            alice.send("DM", "offline_user", "hello?");
            List<String> error = alice.readUntil(p -> "ERROR".equals(p.get(0)));
            assert error.size() >= 2 && error.get(1).contains("not online")
                : "Expected offline user ERROR, got: " + error;
        }
    }

    private static void testPollCreationAndVoting() throws Exception {
        try (ServerFixture fixture = new ServerFixture(ChatServer.DEFAULT_HEARTBEAT_TIMEOUT_MS);
             TestClient alice = new TestClient(fixture.getPort());
             TestClient bob = new TestClient(fixture.getPort())) {

            alice.loginAndSync("alice");
            bob.loginAndSync("bob");
            alice.drainUntilPong();

            alice.send("POLL_CREATE", "Favorite transport?", "TCP", "UDP", "QUIC");

            List<String> aliceCreated = alice.readUntil(p -> "POLL_UPDATE".equals(p.get(0)));
            List<String> bobCreated = bob.readUntil(p -> "POLL_UPDATE".equals(p.get(0)));

            String pollId = aliceCreated.get(1);
            List<String> expectedInitial = List.of(
                "POLL_UPDATE", pollId, "general", "alice", "Favorite transport?",
                "0", "3", "TCP", "0", "UDP", "0", "QUIC", "0"
            );
            assertEquals(expectedInitial, aliceCreated, "Alice receives initial POLL_UPDATE");
            assertEquals(expectedInitial, bobCreated, "Bob receives initial POLL_UPDATE");

            // Bob votes option 0 (TCP).
            bob.send("POLL_VOTE", pollId, "0");
            List<String> bobVoted0 = bob.readUntil(p -> "POLL_VOTED".equals(p.get(0)));
            assertEquals(List.of("POLL_VOTED", pollId, "0"), bobVoted0, "Bob receives POLL_VOTED for option 0");

            List<String> expectedAfterVote1 = List.of(
                "POLL_UPDATE", pollId, "general", "alice", "Favorite transport?",
                "1", "3", "TCP", "1", "UDP", "0", "QUIC", "0"
            );
            assertEquals(expectedAfterVote1, bob.readUntil(p -> "POLL_UPDATE".equals(p.get(0))),
                "Bob receives updated tally");
            assertEquals(expectedAfterVote1, alice.readUntil(p -> "POLL_UPDATE".equals(p.get(0))),
                "Alice receives updated tally");

            // Bob changes vote to option 2 (QUIC) — total votes stay 1.
            bob.send("POLL_VOTE", pollId, "2");
            assertEquals(List.of("POLL_VOTED", pollId, "2"),
                bob.readUntil(p -> "POLL_VOTED".equals(p.get(0))),
                "Bob receives POLL_VOTED for option 2");

            List<String> expectedAfterChange = List.of(
                "POLL_UPDATE", pollId, "general", "alice", "Favorite transport?",
                "1", "3", "TCP", "0", "UDP", "0", "QUIC", "1"
            );
            assertEquals(expectedAfterChange, bob.readUntil(p -> "POLL_UPDATE".equals(p.get(0))),
                "Bob sees moved vote");
            assertEquals(expectedAfterChange, alice.readUntil(p -> "POLL_UPDATE".equals(p.get(0))),
                "Alice sees moved vote");

            // Alice votes option 2 (QUIC) — total votes become 2.
            alice.send("POLL_VOTE", pollId, "2");
            assertEquals(List.of("POLL_VOTED", pollId, "2"),
                alice.readUntil(p -> "POLL_VOTED".equals(p.get(0))),
                "Alice receives POLL_VOTED for option 2");

            List<String> expectedAfterBoth = List.of(
                "POLL_UPDATE", pollId, "general", "alice", "Favorite transport?",
                "2", "3", "TCP", "0", "UDP", "0", "QUIC", "2"
            );
            assertEquals(expectedAfterBoth, alice.readUntil(p -> "POLL_UPDATE".equals(p.get(0))),
                "Alice sees 2 votes on QUIC");
            assertEquals(expectedAfterBoth, bob.readUntil(p -> "POLL_UPDATE".equals(p.get(0))),
                "Bob sees 2 votes on QUIC");

            // Invalid option index returns ERROR.
            alice.send("POLL_VOTE", pollId, "99");
            List<String> invalidVoteErr = alice.readUntil(p -> "ERROR".equals(p.get(0)));
            assertEquals("ERROR", invalidVoteErr.get(0), "Invalid poll option produces ERROR");
        }
    }

    private static void testHeartbeatPingPongAndHalfOpenDisconnect() throws Exception {
        final int shortHeartbeatMs = 250;
        try (ServerFixture fixture = new ServerFixture(shortHeartbeatMs);
             TestClient alice = new TestClient(fixture.getPort())) {

            alice.loginAndSync("alice");

            // 1. Client-initiated PING -> PONG.
            alice.sendRaw("PING");
            assertEquals(List.of("PONG"), alice.readPacket(), "Client PING yields PONG");

            // 2. Server-initiated PING on idle client; replying PONG keeps connection alive across >2 timeouts.
            for (int round = 0; round < 2; round++) {
                List<String> serverPing = alice.readUntil(p -> p.size() == 1 && "PING".equals(p.get(0)));
                assertEquals(List.of("PING"), serverPing, "Expected server-initiated PING #" + (round + 1));
                alice.sendRaw("PONG");
            }
            alice.send("MSG", "still-connected");
            List<String> aliveMsg = alice.readUntil(
                p -> "MSG".equals(p.get(0)) && p.size() == 5 && "still-connected".equals(p.get(4)),
                true
            );
            assertEquals("alice", aliveMsg.get(3), "Alive client still exchanges messages after heartbeats");

            // 3. Silent half-open client ignores server PING and gets cleanly disconnected by server.
            try (TestClient silent = new TestClient(fixture.getPort())) {
                silent.loginAndSync("silent");

                // Alice stays alive via autoPong while waiting for silent's timeout disconnect broadcast.
                List<String> disconnectSys = alice.readUntil(
                    p -> "SYS".equals(p.get(0)) && p.size() >= 4 && "silent disconnected.".equals(p.get(3)),
                    true
                );
                assertEquals("general", disconnectSys.get(2), "Disconnect SYS targets #general");

                List<String> updatedUsers = alice.readUntil(
                    p -> "USER_LIST".equals(p.get(0)) && !userListContains(p, "silent"),
                    true
                );
                assert userListContains(updatedUsers, "alice") : "Alice must remain in USER_LIST: " + updatedUsers;
                assert !userListContains(updatedUsers, "silent") : "Silent client must be removed from USER_LIST: " + updatedUsers;

                // Verify silent received server PING and then clean EOF (socket closed by server).
                boolean sawPing = false;
                String line;
                while ((line = silent.readRawLine()) != null) {
                    if ("PING".equals(line)) {
                        sawPing = true;
                    }
                }
                assert sawPing : "Silent client should have received server PING before disconnect";
            }
        }
    }

    private static void testCleanQuitBroadcastsDisconnectAndUpdatesUserList() throws Exception {
        try (ServerFixture fixture = new ServerFixture(ChatServer.DEFAULT_HEARTBEAT_TIMEOUT_MS);
             TestClient alice = new TestClient(fixture.getPort());
             TestClient bob = new TestClient(fixture.getPort())) {

            alice.loginAndSync("alice");
            bob.loginAndSync("bob");
            alice.drainUntilPong();

            bob.send("QUIT");

            // Server closes bob's socket cleanly after QUIT.
            String eof = bob.readRawLine();
            assert eof == null : "Expected clean EOF for bob after QUIT, got: " + eof;

            // Alice receives SYS disconnect notification and updated USER_LIST without bob.
            List<String> disconnectSys = alice.readUntil(
                p -> "SYS".equals(p.get(0)) && p.size() >= 4 && "bob disconnected.".equals(p.get(3))
            );
            assertEquals("general", disconnectSys.get(2), "Disconnect SYS room");

            List<String> userList = alice.readUntil(p -> "USER_LIST".equals(p.get(0)));
            assertEquals(List.of("USER_LIST", "1", "alice", "general"), userList,
                "USER_LIST updated after bob QUIT");
        }
    }

    private static boolean userListContains(List<String> packet, String username) {
        if (packet.size() < 2 || !"USER_LIST".equals(packet.get(0))) {
            return false;
        }
        for (int i = 2; i < packet.size(); i += 2) {
            if (username.equals(packet.get(i))) {
                return true;
            }
        }
        return false;
    }
}
