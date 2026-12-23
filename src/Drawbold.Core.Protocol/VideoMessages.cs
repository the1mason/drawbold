// SPDX-License-Identifier: GPL-3.0-or-later

namespace Drawbold.Core.Protocol;

/// <summary>A new HEVC stream follows, starting with a key frame.</summary>
public readonly record struct VideoStart(int Width, int Height, int RefreshRate) : IMessage<VideoStart>
{
    public static MessageType Type => MessageType.VideoStart;

    public static VideoStart Decode(ReadOnlySpan<byte> payload)
    {
        var reader = new PayloadReader(payload);
        return new VideoStart(reader.UInt16(), reader.UInt16(), reader.UInt16());
    }

    public int Encode(Span<byte> payload)
    {
        var writer = new PayloadWriter(payload);
        writer.UInt16(Width);
        writer.UInt16(Height);
        writer.UInt16(RefreshRate);
        return writer.Length;
    }
}

/// <summary>The client cannot decode what follows until it gets a key frame.</summary>
public readonly record struct KeyframeRequest : IMessage<KeyframeRequest>
{
    public static MessageType Type => MessageType.KeyframeRequest;

    public static KeyframeRequest Decode(ReadOnlySpan<byte> payload) => default;

    public int Encode(Span<byte> payload) => 0;
}

/// <summary>A frame is on the panel. Times are on the client's clock.</summary>
/// <param name="Received">When its last part arrived.</param>
/// <param name="Shown">When the panel showed it.</param>
public readonly record struct FrameShown(uint Frame, long Received, long Shown) : IMessage<FrameShown>
{
    public static MessageType Type => MessageType.FrameShown;

    public static FrameShown Decode(ReadOnlySpan<byte> payload)
    {
        var reader = new PayloadReader(payload);
        return new FrameShown(reader.UInt32(), reader.Int64(), reader.Int64());
    }

    public int Encode(Span<byte> payload)
    {
        var writer = new PayloadWriter(payload);
        writer.UInt32(Frame);
        writer.Int64(Received);
        writer.Int64(Shown);
        return writer.Length;
    }
}

/// <summary>A part of an encoded frame. The data follows these fields up to the end of the message.</summary>
public readonly record struct VideoDataMessage(uint Frame, bool IsKeyframe, bool IsLast)
{
    public const int FieldsLength = 8;
    public const int MaxLength = 65536;

    /// <summary>Makes a full message, header included, exactly 64 KB.</summary>
    public const int MaxDataLength = MaxLength - MessageHeader.Size - FieldsLength;

    public static VideoDataMessage Decode(ReadOnlySpan<byte> payload, out ReadOnlySpan<byte> data)
    {
        var reader = new PayloadReader(payload);
        var frame = reader.UInt32();
        var flags = reader.UInt32();
        data = payload[FieldsLength..];
        return new VideoDataMessage(frame, (flags & 1) != 0, (flags & 2) != 0);
    }

    /// <summary>Writes the fields and returns their length; the data goes behind them.</summary>
    public int Encode(Span<byte> payload)
    {
        var writer = new PayloadWriter(payload);
        writer.UInt32(Frame);
        writer.UInt32((IsKeyframe ? 1u : 0) | (IsLast ? 2u : 0));
        return writer.Length;
    }
}
