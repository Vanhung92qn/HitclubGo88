using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.GameHost.Realtime.Dialects;

namespace Platform.GameHost.Tests;

/// <summary>
/// How a frame's numbers are read (Pha 3 step 4a): the generation-B clients write a type, a cmd, a sid and an aid as strings of digits
/// (docs/cong/go88/HOP-DONG-TAI-XIU.md sections 1-2, TRH:54-74), Sunwin's client never does — its wire reads a number only, as it did.
/// </summary>
public sealed class CommandReadingTests
{
    [Theory]
    [InlineData("1007", 1007)]
    [InlineData("0", 0)]
    [InlineData("000123", 123)]
    [InlineData("123456789012345678", 123_456_789_012_345_678)]
    public void Digits_in_a_string_read_as_their_number(string text, long expected)
    {
        Assert.True(FrameValues.TryIntegerOrDigits(JsonValue.Create(text), out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData(" 12")]
    [InlineData("12 ")]
    [InlineData("1e3")]
    [InlineData("1.0")]
    [InlineData("0x10")]
    [InlineData("1234567890123456789")]
    [InlineData("１２")]
    public void Anything_but_digits_alone_is_no_number(string text) =>
        Assert.False(FrameValues.TryIntegerOrDigits(JsonValue.Create(text), out _));

    [Fact]
    public void A_number_reads_as_before_and_the_digit_limit_holds()
    {
        Assert.True(FrameValues.TryIntegerOrDigits(JsonNode.Parse("1007"), out var value));
        Assert.Equal(1007, value);
        Assert.True(FrameValues.TryIntegerOrDigits(JsonNode.Parse("2.0"), out value));
        Assert.Equal(2, value);
        Assert.False(FrameValues.TryIntegerOrDigits(null, out _));
        Assert.False(FrameValues.TryIntegerOrDigits(JsonValue.Create(true), out _));
        Assert.False(FrameValues.TryIntegerOrDigits(new JsonObject(), out _));
        Assert.True(FrameValues.TryIntegerOrDigits(JsonValue.Create("6"), out value, maxDigits: 4));
        Assert.Equal(6, value);
        Assert.False(FrameValues.TryIntegerOrDigits(JsonValue.Create("12345"), out _, maxDigits: 4));
    }

    [Fact]
    public void A_cmd_written_as_a_string_is_a_command_on_the_generation_b_wire_only()
    {
        var generationB = SimmsJsonSocketDialect.Instance;
        var sunwin = SunwinSocketDialect.Instance;

        Assert.True(generationB.TryReadCommand(JsonValue.Create("1007"), out var command));
        Assert.Equal(1007, command);
        Assert.True(generationB.TryReadCommand(JsonNode.Parse("1005"), out command));
        Assert.Equal(1005, command);

        Assert.False(sunwin.TryReadCommand(JsonValue.Create("1007"), out _));
        Assert.True(sunwin.TryReadCommand(JsonNode.Parse("1007"), out command));
        Assert.Equal(1007, command);
    }
}
