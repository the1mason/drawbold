// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Text;

namespace Drawbold.Core.Protocol;

internal ref struct PayloadReader(ReadOnlySpan<byte> payload)
{
    private ReadOnlySpan<byte> _rest = payload;

    public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

    public uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

    public int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

    public long Int64() => BinaryPrimitives.ReadInt64LittleEndian(Take(8));

    public float Single()
    {
        var value = BinaryPrimitives.ReadSingleLittleEndian(Take(4));
        return float.IsFinite(value) ? value : throw new ProtocolException("A number is not finite.");
    }

    public string String()
    {
        var length = UInt16();
        return length <= PayloadWriter.MaxStringLength
            ? Encoding.UTF8.GetString(Take(length))
            : throw new ProtocolException("A string is too long.");
    }

    public ReadOnlySpan<byte> Take(int count)
    {
        if (count > _rest.Length)
        {
            throw new ProtocolException("A message is too short.");
        }

        var taken = _rest[..count];
        _rest = _rest[count..];
        return taken;
    }
}

internal ref struct PayloadWriter(Span<byte> destination)
{
    public const int MaxStringLength = 256;

    private readonly Span<byte> _destination = destination;

    public int Length { get; private set; }

    public void UInt16(int value) => BinaryPrimitives.WriteUInt16LittleEndian(Next(2), checked((ushort)value));

    public void UInt32(uint value) => BinaryPrimitives.WriteUInt32LittleEndian(Next(4), value);

    public void Int32(int value) => BinaryPrimitives.WriteInt32LittleEndian(Next(4), value);

    public void Int64(long value) => BinaryPrimitives.WriteInt64LittleEndian(Next(8), value);

    public void Single(float value) => BinaryPrimitives.WriteSingleLittleEndian(Next(4), value);

    public void String(string value)
    {
        var length = Encoding.UTF8.GetByteCount(value);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, MaxStringLength, nameof(value));
        UInt16(length);
        Encoding.UTF8.GetBytes(value, Next(length));
    }

    public Span<byte> Next(int count)
    {
        var next = _destination.Slice(Length, count);
        Length += count;
        return next;
    }
}
