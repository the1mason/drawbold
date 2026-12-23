// SPDX-License-Identifier: GPL-3.0-or-later

namespace Drawbold.Core.Protocol;

/// <summary>A message with a small payload of fixed fields.</summary>
public interface IMessage<TSelf>
    where TSelf : IMessage<TSelf>
{
    static abstract MessageType Type { get; }

    static abstract TSelf Decode(ReadOnlySpan<byte> payload);

    /// <summary>Writes the payload and returns its length.</summary>
    int Encode(Span<byte> payload);
}

public readonly record struct ProtocolVersion(int Major, int Minor)
{
    public static ProtocolVersion Current { get; } = new(0, 3);

    // Before 1.0 every version may change anything.
    public bool IsCompatibleWith(ProtocolVersion other) => Major == other.Major && (Major > 0 || Minor == other.Minor);

    public override string ToString() => $"{Major}.{Minor}";
}

public enum ErrorCode
{
    VersionMismatch = 1,
    Malformed = 2,
}

public readonly record struct Hello(ProtocolVersion Version, string AppVersion) : IMessage<Hello>
{
    public static MessageType Type => MessageType.Hello;

    public static Hello Decode(ReadOnlySpan<byte> payload)
    {
        var reader = new PayloadReader(payload);
        return new Hello(new ProtocolVersion(reader.UInt16(), reader.UInt16()), reader.String());
    }

    public int Encode(Span<byte> payload)
    {
        var writer = new PayloadWriter(payload);
        writer.UInt16(Version.Major);
        writer.UInt16(Version.Minor);
        writer.String(AppVersion);
        return writer.Length;
    }
}

public readonly record struct HelloAck(
    ProtocolVersion Version, string AppVersion, int PanelWidth, int PanelHeight, int RefreshRate) : IMessage<HelloAck>
{
    public static MessageType Type => MessageType.HelloAck;

    public static HelloAck Decode(ReadOnlySpan<byte> payload)
    {
        var reader = new PayloadReader(payload);
        var version = new ProtocolVersion(reader.UInt16(), reader.UInt16());
        var appVersion = reader.String();

        // Another version may have other fields; its number is all that matters then.
        return version.IsCompatibleWith(ProtocolVersion.Current)
            ? new HelloAck(version, appVersion, reader.UInt16(), reader.UInt16(), reader.UInt16())
            : new HelloAck(version, appVersion, 0, 0, 0);
    }

    public int Encode(Span<byte> payload)
    {
        var writer = new PayloadWriter(payload);
        writer.UInt16(Version.Major);
        writer.UInt16(Version.Minor);
        writer.String(AppVersion);
        writer.UInt16(PanelWidth);
        writer.UInt16(PanelHeight);
        writer.UInt16(RefreshRate);
        return writer.Length;
    }
}

public readonly record struct ErrorMessage(ErrorCode Code, string Text) : IMessage<ErrorMessage>
{
    public static MessageType Type => MessageType.Error;

    public static ErrorMessage Decode(ReadOnlySpan<byte> payload)
    {
        var reader = new PayloadReader(payload);
        return new ErrorMessage((ErrorCode)reader.UInt16(), reader.String());
    }

    public int Encode(Span<byte> payload)
    {
        var writer = new PayloadWriter(payload);
        writer.UInt16((int)Code);
        writer.String(Text);
        return writer.Length;
    }
}

public readonly record struct Bye : IMessage<Bye>
{
    public static MessageType Type => MessageType.Bye;

    public static Bye Decode(ReadOnlySpan<byte> payload) => default;

    public int Encode(Span<byte> payload) => 0;
}

public readonly record struct Ping(long HostTime) : IMessage<Ping>
{
    public static MessageType Type => MessageType.Ping;

    public static Ping Decode(ReadOnlySpan<byte> payload) => new(new PayloadReader(payload).Int64());

    public int Encode(Span<byte> payload)
    {
        var writer = new PayloadWriter(payload);
        writer.Int64(HostTime);
        return writer.Length;
    }
}

public readonly record struct Pong(long HostTime, long ClientTime) : IMessage<Pong>
{
    public static MessageType Type => MessageType.Pong;

    public static Pong Decode(ReadOnlySpan<byte> payload)
    {
        var reader = new PayloadReader(payload);
        return new Pong(reader.Int64(), reader.Int64());
    }

    public int Encode(Span<byte> payload)
    {
        var writer = new PayloadWriter(payload);
        writer.Int64(HostTime);
        writer.Int64(ClientTime);
        return writer.Length;
    }
}

public readonly record struct PenLeave(long Time) : IMessage<PenLeave>
{
    public static MessageType Type => MessageType.PenLeave;

    public static PenLeave Decode(ReadOnlySpan<byte> payload) => new(new PayloadReader(payload).Int64());

    public int Encode(Span<byte> payload)
    {
        var writer = new PayloadWriter(payload);
        writer.Int64(Time);
        return writer.Length;
    }
}

/// <summary>
/// Starts a session. The connection may still hold bytes from an earlier one, so the receiver
/// skips everything up to this message (docs/protocol.md §3).
/// </summary>
public readonly record struct Sync : IMessage<Sync>
{
    private static ReadOnlySpan<byte> Magic => [0x89, (byte)'D', (byte)'R', (byte)'W', 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>The whole message, header included.</summary>
    public static ReadOnlySpan<byte> Bytes =>
        [7, 0, 0, 0, 8, 0, 0, 0, 0x89, (byte)'D', (byte)'R', (byte)'W', 0x0D, 0x0A, 0x1A, 0x0A];

    public static MessageType Type => MessageType.Sync;

    public static Sync Decode(ReadOnlySpan<byte> payload) =>
        payload.StartsWith(Magic) ? default : throw new ProtocolException("The start marker is wrong.");

    public int Encode(Span<byte> payload)
    {
        Magic.CopyTo(payload);
        return Magic.Length;
    }
}

/// <summary>Asks the client to send <paramref name="Count"/> bench messages of a size, to measure the link.</summary>
public readonly record struct BenchRequest(int Size, int Count) : IMessage<BenchRequest>
{
    public static MessageType Type => MessageType.BenchRequest;

    public static BenchRequest Decode(ReadOnlySpan<byte> payload)
    {
        var reader = new PayloadReader(payload);
        return new BenchRequest(reader.Int32(), reader.Int32());
    }

    public int Encode(Span<byte> payload)
    {
        var writer = new PayloadWriter(payload);
        writer.Int32(Size);
        writer.Int32(Count);
        return writer.Length;
    }
}

/// <summary>A batch of pen samples. Decodes into a caller's buffer, so that the pen path does not allocate.</summary>
public static class PenSamplesMessage
{
    public const int MaxCount = 256;
    public const int MaxLength = 4 + (MaxCount * SampleSize);

    private const int SampleSize = 32;

    /// <returns>The number of samples written to <paramref name="destination"/>.</returns>
    public static int Decode(ReadOnlySpan<byte> payload, Span<PenSample> destination)
    {
        var reader = new PayloadReader(payload);
        var count = reader.UInt16();
        if (count is 0 or > MaxCount)
        {
            throw new ProtocolException($"A pen message has {count} samples.");
        }

        reader.UInt16();
        for (var i = 0; i < count; i++)
        {
            var sample = new PayloadReader(reader.Take(SampleSize));
            var time = sample.Int64();
            var (x, y, pressure) = (sample.Single(), sample.Single(), sample.Single());
            var (tilt, orientation) = (sample.Single(), sample.Single());
            var bits = sample.Take(1)[0];
            destination[i] = new PenSample(
                x, y, pressure, tilt, orientation, (bits & 1) != 0, (bits & 2) != 0, time);
        }

        return count;
    }

    public static int Encode(ReadOnlySpan<PenSample> samples, Span<byte> payload)
    {
        ArgumentOutOfRangeException.ThrowIfZero(samples.Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(samples.Length, MaxCount);
        var writer = new PayloadWriter(payload);
        writer.UInt16(samples.Length);
        writer.UInt16(0);
        foreach (var sample in samples)
        {
            writer.Int64(sample.Time);
            writer.Single(sample.X);
            writer.Single(sample.Y);
            writer.Single(sample.Pressure);
            writer.Single(sample.Tilt);
            writer.Single(sample.Orientation);
            var last = writer.Next(4);
            last.Clear();
            last[0] = (byte)((sample.InContact ? 1 : 0) | (sample.SideButton ? 2 : 0));
        }

        return writer.Length;
    }
}
