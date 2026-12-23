// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.CompilerServices;

namespace Drawbold.Core.Protocol.Tests;

/// <summary>Checks every message against the shared examples in tests/protocol-vectors.</summary>
public class VectorTests
{
    [Fact]
    public void Hello_matches() => Matches("hello", new Hello(new(0, 3), "0.1.0"));

    [Fact]
    public void HelloAck_matches() => Matches("hello-ack", new HelloAck(new(0, 3), "0.1.0-é", 2800, 1752, 120));

    [Fact]
    public void Error_matches() => Matches("error", new ErrorMessage(ErrorCode.VersionMismatch, "Update the app"));

    [Fact]
    public void Bye_matches() => Matches("bye", default(Bye));

    [Fact]
    public void Ping_matches() => Matches("ping", new Ping(1234567890123));

    [Fact]
    public void Pong_matches() => Matches("pong", new Pong(1234567890123, -5));

    [Fact]
    public void PenLeave_matches() => Matches("pen-leave", new PenLeave(3000000));

    [Fact]
    public void BenchRequest_matches() => Matches("bench-request", new BenchRequest(65536, 1000));

    [Fact]
    public void VideoStart_matches() => Matches("video-start", new VideoStart(2800, 1752, 120));

    [Fact]
    public void KeyframeRequest_matches() => Matches("keyframe-request", default(KeyframeRequest));

    [Fact]
    public void FrameShown_matches() => Matches("frame-shown", new FrameShown(7, 1000000, 2000000));

    [Fact]
    public void VideoData_matches()
    {
        var vector = Load("video-data", MessageType.VideoData);

        var message = VideoDataMessage.Decode(vector, out var data);
        var encoded = new byte[VideoDataMessage.FieldsLength];
        message.Encode(encoded);

        Assert.Equal(new VideoDataMessage(7, IsKeyframe: true, IsLast: true), message);
        Assert.Equal([0, 0, 0, 1, 0x40], data.ToArray());
        Assert.Equal(vector[..encoded.Length], encoded);
    }

    [Fact]
    public void MouseSamples_match()
    {
        MouseSample[] samples = [new(0.25f, 0.75f, true, 1000000), new(1, 0, false, 2000000)];
        var vector = Load("mouse-samples", MessageType.MouseSamples);

        var decoded = new MouseSample[MouseSamplesMessage.MaxCount];
        var count = MouseSamplesMessage.Decode(vector, decoded);
        var encoded = new byte[MouseSamplesMessage.MaxLength];
        var length = MouseSamplesMessage.Encode(samples, encoded);

        Assert.Equal(samples, decoded[..count]);
        Assert.Equal(vector, encoded[..length]);
    }

    [Fact]
    public void HelloAck_of_another_version_is_read_without_its_fields()
    {
        byte[] payload = [9, 0, 0, 0, 1, 0, (byte)'x'];

        Assert.Equal(new HelloAck(new(9, 0), "x", 0, 0, 0), HelloAck.Decode(payload));
    }

    [Fact]
    public void Sync_matches()
    {
        Matches("sync", default(Sync));
        Assert.Equal(Load("sync", MessageType.Sync), Sync.Bytes[MessageHeader.Size..]);
        Assert.Equal(MessageHeader.Decode(Sync.Bytes), new MessageHeader(MessageType.Sync, 8));
    }

    [Fact]
    public void Versions_before_1_must_match_exactly()
    {
        Assert.False(new ProtocolVersion(0, 1).IsCompatibleWith(new(0, 2)));
        Assert.True(new ProtocolVersion(1, 1).IsCompatibleWith(new(1, 2)));
        Assert.False(new ProtocolVersion(1, 0).IsCompatibleWith(new(2, 0)));
    }

    [Fact]
    public void PenSamples_match()
    {
        PenSample[] samples =
        [
            new(0.25f, 0.75f, 0.5f, 0.125f, -1.5f, true, false, 1000000),
            new(1, 0, 0, 0, 0, false, true, 2000000),
        ];
        var vector = Load("pen-samples", MessageType.PenSamples);

        var decoded = new PenSample[PenSamplesMessage.MaxCount];
        var count = PenSamplesMessage.Decode(vector, decoded);
        var encoded = new byte[PenSamplesMessage.MaxLength];
        var length = PenSamplesMessage.Encode(samples, encoded);

        Assert.Equal(samples, decoded[..count]);
        Assert.Equal(vector, encoded[..length]);
    }

    private static void Matches<T>(string name, T message)
        where T : IMessage<T>
    {
        var vector = Load(name, T.Type);
        var encoded = new byte[1024];
        var length = message.Encode(encoded);

        Assert.Equal(message, T.Decode(vector));
        Assert.Equal(vector, encoded[..length]);
    }

    private static byte[] Load(string name, MessageType type, [CallerFilePath] string thisFile = "")
    {
        var bytes = File.ReadAllBytes(
            Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "protocol-vectors", name + ".bin"));
        var header = new byte[MessageHeader.Size];
        new MessageHeader(type, bytes.Length - MessageHeader.Size).Encode(header);

        Assert.Equal(new MessageHeader(type, bytes.Length - MessageHeader.Size), MessageHeader.Decode(bytes));
        Assert.Equal(header, bytes[..MessageHeader.Size]);
        return bytes[MessageHeader.Size..];
    }
}
