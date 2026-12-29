using TcpChatClient.Networking;
using Xunit;

namespace TcpChatClient.Tests;

public class ProtocolTests
{
    // -------------------------------------------------------------------------
    // Escape
    // -------------------------------------------------------------------------

    [Fact]
    public void Escape_NullOrEmpty_ReturnsEmptyString()
    {
        Assert.Equal(string.Empty, Protocol.Escape(null));
        Assert.Equal(string.Empty, Protocol.Escape(string.Empty));
    }

    [Fact]
    public void Escape_PlainText_ReturnsUnchanged()
    {
        Assert.Equal("hello world 123", Protocol.Escape("hello world 123"));
    }

    [Theory]
    [InlineData(@"\", @"\\")]
    [InlineData("|", @"\|")]
    [InlineData("\n", @"\n")]
    [InlineData("\r", @"\r")]
    [InlineData("\r\n", @"\r\n")]
    [InlineData(@"a\b|c", @"a\\b\|c")]
    [InlineData("line1\nline2\r\nC:\\tmp|pipe", @"line1\nline2\r\nC:\\tmp\|pipe")]
    public void Escape_SpecialCharacters_EscapesMatchingJavaProtocol(string input, string expected)
    {
        Assert.Equal(expected, Protocol.Escape(input));
    }

    // -------------------------------------------------------------------------
    // Round-trip: single and multi-field protocol commands
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData("PING")]
    [InlineData("PONG")]
    public void RoundTrip_SingleFieldCommands_PreservesCommand(string command)
    {
        string wire = Protocol.Encode(command);

        Assert.Equal(command, wire);
        Assert.Equal(new[] { command }, Protocol.Decode(wire));
    }

    [Fact]
    public void RoundTrip_LoginFrame_PreservesCredentialsWithSpecialChars()
    {
        string[] fields = ["LOGIN", "alice", @"p@ss|w\rd" + "\n1"];

        string wire = Protocol.Encode(fields);

        Assert.Equal(@"LOGIN|alice|p@ss\|w\\rd\n1", wire);
        Assert.Equal(fields, Protocol.Decode(wire));
    }

    [Fact]
    public void RoundTrip_MsgFrame_PreservesMultilineAndPipeBody()
    {
        string[] fields = ["MSG", "general", "alice", "Hello | world!\nSecond line\r\nPath: C:\\chat\\log"];

        string wire = Protocol.Encode(fields);

        Assert.Equal(@"MSG|general|alice|Hello \| world!\nSecond line\r\nPath: C:\\chat\\log", wire);
        Assert.Equal(fields, Protocol.Decode(wire));
    }

    [Fact]
    public void RoundTrip_DmFrame_PreservesPrivateMessage()
    {
        string[] fields = ["DM", "alice", "bob", "Meet at 5|6?\nBring \\notes"];

        string wire = Protocol.Encode(fields);

        Assert.Equal(@"DM|alice|bob|Meet at 5\|6?\nBring \\notes", wire);
        Assert.Equal(fields, Protocol.Decode(wire));
    }

    [Fact]
    public void RoundTrip_HistoryFrame_PreservesQueryAndPayload()
    {
        string[] request = ["HISTORY", "general", "50"];
        string requestWire = Protocol.Encode(request);
        Assert.Equal("HISTORY|general|50", requestWire);
        Assert.Equal(request, Protocol.Decode(requestWire));

        string[] entry = ["HISTORY", "2026-12-29T23:00:00Z", "alice", "line1\nline2|tagged"];
        string entryWire = Protocol.Encode(entry);
        Assert.Equal(@"HISTORY|2026-12-29T23:00:00Z|alice|line1\nline2\|tagged", entryWire);
        Assert.Equal(entry, Protocol.Decode(entryWire));
    }

    [Fact]
    public void RoundTrip_PollCreateFrame_PreservesQuestionAndOptions()
    {
        string[] fields = ["POLL_CREATE", "Favorite protocol?", "TCP | Reliable", "UDP \\ Fast", "QUIC\nModern"];

        string wire = Protocol.Encode(fields);

        Assert.Equal(@"POLL_CREATE|Favorite protocol?|TCP \| Reliable|UDP \\ Fast|QUIC\nModern", wire);
        Assert.Equal(fields, Protocol.Decode(wire));
    }

    [Fact]
    public void RoundTrip_PollUpdateFrame_PreservesCountsAndLabels()
    {
        string[] fields = ["POLL_UPDATE", "poll-42", "Lunch?", "Pizza | Pasta", "4", "Tacos", "7"];

        string wire = Protocol.Encode(fields);

        Assert.Equal(@"POLL_UPDATE|poll-42|Lunch?|Pizza \| Pasta|4|Tacos|7", wire);
        Assert.Equal(fields, Protocol.Decode(wire));
    }

    // -------------------------------------------------------------------------
    // Encode overload parity
    // -------------------------------------------------------------------------

    [Fact]
    public void Encode_ParamsAndEnumerableOverloads_ProduceIdenticalOutput()
    {
        string[] array = ["MSG", "alice", "a|b\\c\nd\re", "", "end"];
        List<string> list = [.. array];
        IEnumerable<string> iterator = array.Select(x => x);

        string fromParams = Protocol.Encode("MSG", "alice", "a|b\\c\nd\re", "", "end");
        string fromArray = Protocol.Encode(array);
        string fromList = Protocol.Encode((IEnumerable<string>)list);
        string fromIterator = Protocol.Encode(iterator);

        Assert.Equal(fromParams, fromArray);
        Assert.Equal(fromParams, fromList);
        Assert.Equal(fromParams, fromIterator);
    }

    [Fact]
    public void Encode_EmptyCollection_ReturnsEmptyString()
    {
        Assert.Equal(string.Empty, Protocol.Encode());
        Assert.Equal(string.Empty, Protocol.Encode(Array.Empty<string>()));
        Assert.Equal(string.Empty, Protocol.Encode(Enumerable.Empty<string>()));
    }

    [Fact]
    public void Encode_NullFieldInCollection_TreatedAsEmptyField()
    {
        string[] fields = ["A", null!, "B"];
        string wire = Protocol.Encode(fields);

        Assert.Equal("A||B", wire);
        Assert.Equal(new[] { "A", "", "B" }, Protocol.Decode(wire));
    }

    // -------------------------------------------------------------------------
    // Decode edge cases (parity with Java Protocol.decode)
    // -------------------------------------------------------------------------

    [Fact]
    public void Decode_NullInput_ReturnsEmptyList()
    {
        List<string> result = Protocol.Decode(null);

        Assert.NotNull(result);
        Assert.Empty(result);
    }

    [Fact]
    public void Decode_EmptyString_ReturnsSingleEmptyField()
    {
        Assert.Equal(new[] { "" }, Protocol.Decode(string.Empty));
    }

    [Theory]
    [InlineData("A||B|", new[] { "A", "", "B", "" })]
    [InlineData("|", new[] { "", "" })]
    [InlineData("|||", new[] { "", "", "", "" })]
    [InlineData("|leading", new[] { "", "leading" })]
    [InlineData("trailing|", new[] { "trailing", "" })]
    public void Decode_ConsecutiveAndBoundaryDelimiters_PreservesEmptyFields(string wire, string[] expected)
    {
        Assert.Equal(expected, Protocol.Decode(wire));
    }

    [Theory]
    [InlineData(@"a\|b", new[] { "a|b" })]
    [InlineData(@"a\\|b", new[] { @"a\", "b" })]
    [InlineData(@"a\\\|b", new[] { @"a\|b" })]
    [InlineData(@"a\\\\|b", new[] { @"a\\", "b" })]
    public void Decode_EscapedBackslashesBeforePipe_DistinguishesEscapedPipeFromDelimiter(string wire, string[] expected)
    {
        Assert.Equal(expected, Protocol.Decode(wire));
    }

    [Theory]
    [InlineData(@"\", new[] { @"\" })]
    [InlineData(@"abc\", new[] { @"abc\" })]
    [InlineData(@"a|b\", new[] { "a", @"b\" })]
    [InlineData(@"abc\\\", new[] { @"abc\\" })]
    public void Decode_TrailingUnescapedBackslash_PreservesLiteralBackslash(string wire, string[] expected)
    {
        Assert.Equal(expected, Protocol.Decode(wire));
    }

    [Theory]
    [InlineData(@"\x", new[] { @"\x" })]
    [InlineData(@"a\t\b\0z", new[] { @"a\t\b\0z" })]
    [InlineData(@"\N\R", new[] { @"\N\R" })]
    [InlineData(@"CMD|\q|val\!", new[] { "CMD", @"\q", @"val\!" })]
    public void Decode_UnknownEscapeSequences_PreservesBackslashAndChar(string wire, string[] expected)
    {
        Assert.Equal(expected, Protocol.Decode(wire));
    }

    [Fact]
    public void RoundTrip_UnicodeAndEmojiStrings_PreservesAllCharacters()
    {
        string[] fields =
        [
            "MSG",
            "café-🚀",
            "Ștefan",
            "Salutări ăîâșț ĂÎÂȘȚ | 日本語 \\ 한국어\nEmojis: 🎉🔥👨‍👩‍👧‍👦\r\nDone"
        ];

        string wire = Protocol.Encode(fields);
        List<string> decoded = Protocol.Decode(wire);

        Assert.Equal(fields, decoded);
    }

    [Fact]
    public void RoundTrip_EmptyAndWhitespaceFields_PreservesExactValues()
    {
        string[] fields = ["", " ", "\t", "", "  |  ", ""];

        string wire = Protocol.Encode(fields);

        Assert.Equal(@"| |" + "\t" + @"||  \|  |", wire);
        Assert.Equal(fields, Protocol.Decode(wire));
    }
}
