package com.retele.chat;

import java.nio.charset.StandardCharsets;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;

/**
 * Standalone zero-dependency unit tests for {@link Protocol}.
 * Run with: java -ea com.retele.chat.ProtocolTest
 */
public final class ProtocolTest {
    private static int passed = 0;

    private ProtocolTest() {}

    public static void main(String[] args) {
        ensureAssertionsEnabled();

        run("testEscapeSpecialCharacters", ProtocolTest::testEscapeSpecialCharacters);
        run("testEscapeCombinations", ProtocolTest::testEscapeCombinations);
        run("testEscapeNullAndEmpty", ProtocolTest::testEscapeNullAndEmpty);
        run("testEncodeVarargsAndList", ProtocolTest::testEncodeVarargsAndList);
        run("testDecodeNullAndEmpty", ProtocolTest::testDecodeNullAndEmpty);
        run("testDecodeEmptyArgsAndTrailingPipe", ProtocolTest::testDecodeEmptyArgsAndTrailingPipe);
        run("testDecodeTrailingBackslash", ProtocolTest::testDecodeTrailingBackslash);
        run("testDecodeUnknownEscapeSequences", ProtocolTest::testDecodeUnknownEscapeSequences);
        run("testDecodeEscapeCombinations", ProtocolTest::testDecodeEscapeCombinations);
        run("testUnicodeAndUtf8", ProtocolTest::testUnicodeAndUtf8);
        run("testRoundTripParity", ProtocolTest::testRoundTripParity);

        System.out.println("ProtocolTest: ALL " + passed + " TESTS PASSED");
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
        assert java.util.Objects.equals(expected, actual)
            : message + " | expected=<" + expected + "> actual=<" + actual + ">";
    }

    private static void testEscapeSpecialCharacters() {
        assertEquals("hello", Protocol.escape("hello"), "Plain text unchanged");
        assertEquals("\\|", Protocol.escape("|"), "Pipe escaped");
        assertEquals("\\\\", Protocol.escape("\\"), "Backslash escaped");
        assertEquals("\\n", Protocol.escape("\n"), "LF escaped");
        assertEquals("\\r", Protocol.escape("\r"), "CR escaped");
        assertEquals("a\\|b\\\\c\\nd\\re", Protocol.escape("a|b\\c\nd\re"), "Mixed specials escaped");
    }

    private static void testEscapeCombinations() {
        assertEquals("\\\\\\|", Protocol.escape("\\|"), "Backslash followed by pipe");
        assertEquals("\\\\\\\\\\|", Protocol.escape("\\\\|"), "Two backslashes followed by pipe");
        assertEquals("\\\\n", Protocol.escape("\\n"), "Literal backslash + n");
        assertEquals("\\\\r", Protocol.escape("\\r"), "Literal backslash + r");
        assertEquals("\\\\\\n", Protocol.escape("\\\n"), "Literal backslash + newline");
        assertEquals("\\\\\\r\\n\\|\\|", Protocol.escape("\\\r\n||"), "Combined CRLF and double pipe");
    }

    private static void testEscapeNullAndEmpty() {
        assertEquals("", Protocol.escape(null), "Null escapes to empty string");
        assertEquals("", Protocol.escape(""), "Empty string escapes to empty string");
    }

    private static void testEncodeVarargsAndList() {
        assertEquals("", Protocol.encode(), "Empty varargs encodes to empty string");
        assertEquals("", Protocol.encode(Collections.emptyList()), "Empty list encodes to empty string");
        assertEquals("PING", Protocol.encode("PING"), "Single field");
        assertEquals("MSG|alice|hello\\|world",
            Protocol.encode("MSG", "alice", "hello|world"),
            "Varargs encode with escaping");
        assertEquals("MSG|alice|hello\\|world",
            Protocol.encode(List.of("MSG", "alice", "hello|world")),
            "List encode matches varargs");
        assertEquals("A||B",
            Protocol.encode("A", null, "B"),
            "Null element in varargs becomes empty field");
        assertEquals("A||B|",
            Protocol.encode(Arrays.asList("A", null, "B", "")),
            "Null and empty elements in list become empty fields");
    }

    private static void testDecodeNullAndEmpty() {
        assertEquals(Collections.emptyList(), Protocol.decode(null), "Null line decodes to empty list");
        assertEquals(List.of(""), Protocol.decode(""), "Empty line decodes to single empty field");
    }

    private static void testDecodeEmptyArgsAndTrailingPipe() {
        assertEquals(List.of("A", "", "B", ""), Protocol.decode("A||B|"), "Empty middle and trailing args");
        assertEquals(List.of("A", ""), Protocol.decode("A|"), "Trailing pipe yields trailing empty field");
        assertEquals(List.of("", ""), Protocol.decode("|"), "Single pipe yields two empty fields");
        assertEquals(List.of("", "", ""), Protocol.decode("||"), "Double pipe yields three empty fields");
        assertEquals(List.of("", "A", ""), Protocol.decode("|A|"), "Leading and trailing pipe");
    }

    private static void testDecodeTrailingBackslash() {
        assertEquals(List.of("\\"), Protocol.decode("\\"), "Lone trailing backslash preserved");
        assertEquals(List.of("A\\"), Protocol.decode("A\\"), "Trailing unescaped backslash preserved");
        assertEquals(List.of("A", "\\"), Protocol.decode("A|\\"), "Trailing backslash in second field");
        assertEquals(List.of("A", "B\\"), Protocol.decode("A|B\\\\"), "Escaped trailing backslash");
        assertEquals(List.of("A", "B\\\\"), Protocol.decode("A|B\\\\\\"), "Escaped backslash plus trailing backslash");
    }

    private static void testDecodeUnknownEscapeSequences() {
        assertEquals(List.of("\\x"), Protocol.decode("\\x"), "Unknown escape \\x kept literally");
        assertEquals(List.of("A", "\\x\\y", "\\t\\0"),
            Protocol.decode("A|\\x\\y|\\t\\0"),
            "Multiple unknown escapes preserved");
        assertEquals(List.of("prefix\\zsuffix"),
            Protocol.decode("prefix\\zsuffix"),
            "Unknown escape mid-field preserved");
        assertEquals(List.of("\\x"), Protocol.decode("\\\\x"), "Escaped backslash followed by x");
    }

    private static void testDecodeEscapeCombinations() {
        assertEquals(List.of("\\", ""), Protocol.decode("\\\\|"), "Escaped backslash before field delimiter");
        assertEquals(List.of("\\|"), Protocol.decode("\\\\\\|"), "Escaped backslash followed by escaped pipe");
        assertEquals(List.of("\\n"), Protocol.decode("\\\\n"), "Escaped backslash + literal n (not newline)");
        assertEquals(List.of("\\r"), Protocol.decode("\\\\r"), "Escaped backslash + literal r (not CR)");
        assertEquals(List.of("\n"), Protocol.decode("\\n"), "Escaped newline decodes to LF");
        assertEquals(List.of("\r"), Protocol.decode("\\r"), "Escaped CR decodes to CR");
        assertEquals(List.of("|"), Protocol.decode("\\|"), "Escaped pipe decodes to literal pipe");
        assertEquals(List.of("\\\n\r|"), Protocol.decode("\\\\\\n\\r\\|"), "Combined escape sequence");
    }

    private static void testUnicodeAndUtf8() {
        // Romanian diacritics, CJK, Cyrillic, surrogate-pair emojis + protocol delimiters
        String sender = "\u0219ef_\u0103\u00EE\u00E2\u021B";
        String body = "Salut\u0103ri! \u0103\u00EE\u00E2\u0219\u021B\u0102\u00CE\u00C2\u0218\u021A"
            + " | \u4F60\u597D\u4E16\u754C \\ \u041F\u0440\u0438\u0432\u0435\u0442\n"
            + "\uD83C\uDF89\uD83D\uDE80\r\nDone";
        List<String> fields = List.of("MSG", "12:34:56", "general", sender, body);
        String encoded = Protocol.encode(fields);
        String utf8RoundTripped = new String(encoded.getBytes(StandardCharsets.UTF_8), StandardCharsets.UTF_8);
        List<String> decoded = Protocol.decode(utf8RoundTripped);
        assertEquals(fields, decoded, "Unicode/UTF-8 + special characters round-trip");
    }

    private static void testRoundTripParity() {
        List<List<String>> cases = List.of(
            List.of(""),
            List.of("", ""),
            List.of("A", "", "B", ""),
            List.of("|", "\\", "\n", "\r"),
            List.of("\\|", "\\\\|", "\\n", "\\\\n", "\\r", "\\\\r"),
            List.of("line1\r\nline2\nline3\r"),
            List.of("trailing\\", "\\leading", "\\\\both\\\\"),
            List.of("unknown\\x\\t\\0", "pipe|||pipe", "mix\\|\\n\\r\\\\|end"),
            List.of("POLL_UPDATE", "42", "tech", "alice", "A | B \\ C?\nChoose:", "0", "2", "Opt|1", "0", "Opt\\2", "0")
        );

        for (List<String> original : cases) {
            String fromList = Protocol.encode(original);
            String fromVarargs = Protocol.encode(original.toArray(new String[0]));
            assertEquals(fromList, fromVarargs, "Varargs and List encode must be identical for " + original);
            assertEquals(original, Protocol.decode(fromList), "Round-trip parity failed for " + original);
        }
    }
}
