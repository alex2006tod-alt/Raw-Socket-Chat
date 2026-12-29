package com.retele.chat;

import java.util.ArrayList;
import java.util.List;
import java.util.Objects;

/**
 * Standalone zero-dependency unit tests for {@link Poll}.
 * Run with: java -ea com.retele.chat.PollTest
 */
public final class PollTest {
    private static int passed = 0;

    private PollTest() {}

    public static void main(String[] args) {
        ensureAssertionsEnabled();

        run("testInitialStateAndMetadata", PollTest::testInitialStateAndMetadata);
        run("testVoteTallyingMultipleUsers", PollTest::testVoteTallyingMultipleUsers);
        run("testRecastVotePreventsDuplicates", PollTest::testRecastVotePreventsDuplicates);
        run("testCaseInsensitiveUsernameMatching", PollTest::testCaseInsensitiveUsernameMatching);
        run("testInvalidOptionBounds", PollTest::testInvalidOptionBounds);
        run("testToUpdatePacketEscapesSpecialCharacters", PollTest::testToUpdatePacketEscapesSpecialCharacters);

        System.out.println("PollTest: ALL " + passed + " TESTS PASSED");
    }

    private static void ensureAssertionsEnabled() {
        boolean enabled = false;
        assert (enabled = true);
        if (!enabled) {
            throw new IllegalStateException("Assertions must be enabled. Run with: java -ea ...");
        }
    }

    private static void run(String name, Runnable test) {
        test.run();
        passed++;
        System.out.println("  [PASS] " + name);
    }

    private static void assertEquals(Object expected, Object actual, String message) {
        assert Objects.equals(expected, actual)
            : message + " | expected=<" + expected + "> actual=<" + actual + ">";
    }

    private static void testInitialStateAndMetadata() {
        List<String> mutableOptions = new ArrayList<>(List.of("Java", "Python", "Rust"));
        Poll poll = new Poll(7, "tech", "alice", "Best language?", mutableOptions);
        mutableOptions.add("Mutated");

        assertEquals(7, poll.getId(), "Poll ID");
        assertEquals("tech", poll.getRoomName(), "Room name");
        assertEquals("alice", poll.getCreator(), "Creator");
        assertEquals("Best language?", poll.getQuestion(), "Question");
        assertEquals(3, poll.getOptionCount(), "Options defensively copied");
        assertEquals(null, poll.getUserVote("alice"), "No initial vote");

        List<String> expectedPacket = List.of(
            "POLL_UPDATE", "7", "tech", "alice", "Best language?",
            "0", "3", "Java", "0", "Python", "0", "Rust", "0"
        );
        assertEquals(expectedPacket, Protocol.decode(poll.toUpdatePacket()), "Initial POLL_UPDATE packet");
    }

    private static void testVoteTallyingMultipleUsers() {
        Poll poll = new Poll(1, "general", "alice", "Lunch?", List.of("Pizza", "Sushi", "Tacos"));

        assert poll.castVote("alice", 0) : "alice vote should succeed";
        assert poll.castVote("bob", 1) : "bob vote should succeed";
        assert poll.castVote("charlie", 0) : "charlie vote should succeed";
        assert poll.castVote("dana", 2) : "dana vote should succeed";

        assertEquals(0, poll.getUserVote("alice"), "alice vote index");
        assertEquals(1, poll.getUserVote("bob"), "bob vote index");
        assertEquals(0, poll.getUserVote("charlie"), "charlie vote index");
        assertEquals(2, poll.getUserVote("dana"), "dana vote index");
        assertEquals(null, poll.getUserVote("eve"), "non-voter returns null");

        List<String> expected = List.of(
            "POLL_UPDATE", "1", "general", "alice", "Lunch?",
            "4", "3", "Pizza", "2", "Sushi", "1", "Tacos", "1"
        );
        assertEquals(expected, Protocol.decode(poll.toUpdatePacket()), "Tallied POLL_UPDATE packet");
    }

    private static void testRecastVotePreventsDuplicates() {
        Poll poll = new Poll(2, "general", "alice", "Protocol?", List.of("TCP", "UDP", "QUIC"));

        assert poll.castVote("bob", 0) : "initial vote should succeed";
        assertEquals(0, poll.getUserVote("bob"), "initial vote recorded");
        assertEquals(
            List.of("POLL_UPDATE", "2", "general", "alice", "Protocol?", "1", "3", "TCP", "1", "UDP", "0", "QUIC", "0"),
            Protocol.decode(poll.toUpdatePacket()),
            "After initial vote"
        );

        assert poll.castVote("bob", 0) : "re-voting same option should succeed";
        assertEquals(0, poll.getUserVote("bob"), "same option remains recorded");
        assertEquals(
            List.of("POLL_UPDATE", "2", "general", "alice", "Protocol?", "1", "3", "TCP", "1", "UDP", "0", "QUIC", "0"),
            Protocol.decode(poll.toUpdatePacket()),
            "Re-voting same option must not double-count"
        );

        assert poll.castVote("bob", 2) : "changing vote to option 2 should succeed";
        assertEquals(2, poll.getUserVote("bob"), "updated vote recorded");
        assertEquals(
            List.of("POLL_UPDATE", "2", "general", "alice", "Protocol?", "1", "3", "TCP", "0", "UDP", "0", "QUIC", "1"),
            Protocol.decode(poll.toUpdatePacket()),
            "Changing vote moves tally without increasing totalVotes"
        );
    }

    private static void testCaseInsensitiveUsernameMatching() {
        Poll poll = new Poll(3, "random", "alice", "OS?", List.of("Linux", "Windows", "macOS"));

        assert poll.castVote("Alice", 0) : "vote with 'Alice' should succeed";
        assertEquals(0, poll.getUserVote("alice"), "lookup lowercase");
        assertEquals(0, poll.getUserVote("ALICE"), "lookup uppercase");

        assert poll.castVote("ALICE", 1) : "re-vote with 'ALICE' should succeed";
        assertEquals(1, poll.getUserVote("aLiCe"), "mixed-case lookup sees updated vote");

        List<String> expected = List.of(
            "POLL_UPDATE", "3", "random", "alice", "OS?",
            "1", "3", "Linux", "0", "Windows", "1", "macOS", "0"
        );
        assertEquals(expected, Protocol.decode(poll.toUpdatePacket()),
            "Case-insensitive duplicate prevention keeps totalVotes at 1");
    }

    private static void testInvalidOptionBounds() {
        Poll poll = new Poll(4, "tech", "alice", "Pick one", List.of("One", "Two"));

        assert !poll.castVote("alice", -1) : "Negative index must be rejected";
        assert !poll.castVote("alice", Integer.MIN_VALUE) : "MIN_VALUE must be rejected";
        assert !poll.castVote("alice", 2) : "Index == optionCount must be rejected";
        assert !poll.castVote("alice", 100) : "Large index must be rejected";
        assert !poll.castVote("alice", Integer.MAX_VALUE) : "MAX_VALUE must be rejected";

        assertEquals(null, poll.getUserVote("alice"), "Rejected votes must not record a user vote");
        assertEquals(
            List.of("POLL_UPDATE", "4", "tech", "alice", "Pick one", "0", "2", "One", "0", "Two", "0"),
            Protocol.decode(poll.toUpdatePacket()),
            "Rejected votes must not modify tallies"
        );

        assert poll.castVote("bob", 1) : "Valid vote for bob";
        assert !poll.castVote("bob", -1) : "Invalid negative vote for existing voter";
        assert !poll.castVote("bob", 2) : "Invalid out-of-bounds vote for existing voter";
        assertEquals(1, poll.getUserVote("bob"), "Existing valid vote must remain intact");
        assertEquals(
            List.of("POLL_UPDATE", "4", "tech", "alice", "Pick one", "1", "2", "One", "0", "Two", "1"),
            Protocol.decode(poll.toUpdatePacket()),
            "Invalid re-votes must leave existing tallies intact"
        );
    }

    private static void testToUpdatePacketEscapesSpecialCharacters() {
        Poll poll = new Poll(
            5,
            "tech",
            "alice",
            "A | B \\ C?\nPick:",
            List.of("Opt|1", "Opt\\2\nLine2")
        );
        assert poll.castVote("alice", 1) : "Vote on escaped option should succeed";

        List<String> decoded = Protocol.decode(poll.toUpdatePacket());
        assertEquals(
            List.of("POLL_UPDATE", "5", "tech", "alice", "A | B \\ C?\nPick:", "1", "2", "Opt|1", "0", "Opt\\2\nLine2", "1"),
            decoded,
            "Special characters in poll fields round-trip cleanly through toUpdatePacket"
        );
    }
}
