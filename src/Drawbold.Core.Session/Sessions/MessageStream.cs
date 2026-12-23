// SPDX-License-Identifier: GPL-3.0-or-later

using Drawbold.Core.Protocol;

namespace Drawbold.Core.Session.Sessions;

/// <summary>Reads and writes whole messages. One thread may read while others write.</summary>
internal sealed class MessageStream(Stream stream)
{
    private byte[] _in = new byte[65536];
    private readonly byte[] _out = new byte[2048];
    private readonly byte[] _videoOut = new byte[VideoDataMessage.MaxLength];
    private readonly Lock _writeLock = new();

    /// <summary>Skips whatever an earlier session left in the connection, up to and including <see cref="Sync"/>.</summary>
    public void ReadSync()
    {
        var window = _in.AsSpan(0, Sync.Bytes.Length);
        stream.ReadExactly(window);
        while (!window.SequenceEqual(Sync.Bytes))
        {
            window[1..].CopyTo(window);
            stream.ReadExactly(window[^1..]);
        }
    }

    /// <summary>Blocks until a message arrives. The payload is valid until the next read.</summary>
    public MessageType Read(out ReadOnlySpan<byte> payload)
    {
        stream.ReadExactly(_in, 0, MessageHeader.Size);
        var header = MessageHeader.Decode(_in);
        if (header.Length > _in.Length)
        {
            _in = new byte[header.Length];
        }

        stream.ReadExactly(_in, 0, header.Length);
        payload = _in.AsSpan(0, header.Length);
        return header.Type;
    }

    /// <summary>Sends a frame in parts, so that other messages can go in between. One thread only.</summary>
    public void WriteVideo(uint frame, ReadOnlySpan<byte> data, bool isKeyframe)
    {
        const int DataOffset = MessageHeader.Size + VideoDataMessage.FieldsLength;
        while (!data.IsEmpty)
        {
            var part = data[..Math.Min(data.Length, VideoDataMessage.MaxDataLength)];
            data = data[part.Length..];
            new MessageHeader(MessageType.VideoData, VideoDataMessage.FieldsLength + part.Length).Encode(_videoOut);
            new VideoDataMessage(frame, isKeyframe, data.IsEmpty).Encode(_videoOut.AsSpan(MessageHeader.Size));
            part.CopyTo(_videoOut.AsSpan(DataOffset));
            lock (_writeLock)
            {
                stream.Write(_videoOut, 0, DataOffset + part.Length);
            }
        }
    }

    public void Write<T>(in T message)
        where T : IMessage<T>
    {
        lock (_writeLock)
        {
            var length = message.Encode(_out.AsSpan(MessageHeader.Size));
            new MessageHeader(T.Type, length).Encode(_out);
            stream.Write(_out, 0, MessageHeader.Size + length);
        }
    }
}
