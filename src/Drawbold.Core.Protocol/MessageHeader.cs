// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;

namespace Drawbold.Core.Protocol;

public enum MessageType
{
    Hello = 1,
    HelloAck = 2,
    Error = 3,
    Bye = 4,
    Ping = 5,
    Pong = 6,
    Sync = 7,
    PenSamples = 16,
    PenLeave = 17,
    MouseSamples = 18,
    VideoStart = 32,
    VideoData = 33,
    KeyframeRequest = 34,
    FrameShown = 35,
    BenchRequest = 240,
    BenchData = 241,
}

/// <summary>The peer broke the protocol; the session cannot continue.</summary>
public sealed class ProtocolException(string message) : Exception(message);

/// <summary>The header in front of every message (docs/protocol.md §2).</summary>
public readonly record struct MessageHeader(MessageType Type, int Length)
{
    public const int Size = 8;

    /// <summary>The longest payload of any message; only <see cref="MessageType.BenchData"/> may use it.</summary>
    public const int MaxLength = 1 << 20;

    public static MessageHeader Decode(ReadOnlySpan<byte> source)
    {
        var type = (MessageType)BinaryPrimitives.ReadUInt16LittleEndian(source);
        var length = BinaryPrimitives.ReadUInt32LittleEndian(source[4..]);
        var limit = type switch
        {
            MessageType.PenSamples => PenSamplesMessage.MaxLength,
            MessageType.MouseSamples => MouseSamplesMessage.MaxLength,
            MessageType.VideoData => VideoDataMessage.MaxLength,
            MessageType.BenchData => MaxLength,
            _ when Enum.IsDefined(type) => 1024,
            _ => 65536,
        };
        return length <= limit
            ? new MessageHeader(type, (int)length)
            : throw new ProtocolException($"Message {type} is too long: {length} bytes.");
    }

    public void Encode(Span<byte> destination)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(destination, (ushort)Type);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[2..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[4..], (uint)Length);
    }
}
