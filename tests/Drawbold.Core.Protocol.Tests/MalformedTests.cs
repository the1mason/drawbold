// SPDX-License-Identifier: GPL-3.0-or-later

namespace Drawbold.Core.Protocol.Tests;

public class MalformedTests
{
    [Fact]
    public void Too_long_known_message_is_rejected() =>
        Assert.Throws<ProtocolException>(() => MessageHeader.Decode([5, 0, 0, 0, 1, 4, 0, 0]));

    [Fact]
    public void Unknown_message_has_a_larger_limit()
    {
        Assert.Equal(1025, MessageHeader.Decode([99, 0, 0, 0, 1, 4, 0, 0]).Length);
        Assert.Throws<ProtocolException>(() => MessageHeader.Decode([99, 0, 0, 0, 1, 0, 1, 0]));
        Assert.Throws<ProtocolException>(() => MessageHeader.Decode([99, 0, 0, 0, 255, 255, 255, 255]));
    }

    [Fact]
    public void Truncated_message_is_rejected() =>
        Assert.Throws<ProtocolException>(() => Ping.Decode(new byte[7]));

    [Fact]
    public void Extra_bytes_are_ignored() => Assert.Equal(new Ping(1), Ping.Decode([1, 0, 0, 0, 0, 0, 0, 0, 9, 9]));

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(257)]
    public void Wrong_sample_count_is_rejected(int count)
    {
        var payload = new byte[36];
        BitConverter.TryWriteBytes(payload, (ushort)count);

        Assert.Throws<ProtocolException>(() => PenSamplesMessage.Decode(payload, new PenSample[256]));
    }

    [Fact]
    public void Number_that_is_not_finite_is_rejected()
    {
        var payload = new byte[36];
        PenSamplesMessage.Encode([new PenSample(float.NaN, 0, 0, 0, 0, false, false)], payload);

        Assert.Throws<ProtocolException>(() => PenSamplesMessage.Decode(payload, new PenSample[1]));
    }

    [Fact]
    public void Clock_offset_comes_from_the_fastest_exchange()
    {
        var clock = new ClockSync();
        clock.Add(0, 1080, 100);
        clock.Add(1000, 2005, 1010);
        clock.Add(2000, 3010, 2100);

        Assert.Equal(1000, clock.Offset);
    }
}
