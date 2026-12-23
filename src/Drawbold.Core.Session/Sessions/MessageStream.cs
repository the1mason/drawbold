// SPDX-License-Identifier: GPL-3.0-or-later

using Drawbold.Core.Protocol;

namespace Drawbold.Core.Session.Sessions;

/// <summary>Reads and writes whole messages. One thread may read while others write.</summary>
internal sealed class MessageStream(Stream stream)
{
    private readonly byte[] _in = new byte[MessageHeader.Size + MessageHeader.MaxLength];
    private readonly byte[] _out = new byte[2048];
    private readonly Lock _writeLock = new();

    /// <summary>Blocks until a message arrives. The payload is valid until the next read.</summary>
    public MessageType Read(out ReadOnlySpan<byte> payload)
    {
        stream.ReadExactly(_in, 0, MessageHeader.Size);
        var header = MessageHeader.Decode(_in);
        stream.ReadExactly(_in, 0, header.Length);
        payload = _in.AsSpan(0, header.Length);
        return header.Type;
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
