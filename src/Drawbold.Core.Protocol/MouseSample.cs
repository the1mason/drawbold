// SPDX-License-Identifier: GPL-3.0-or-later

namespace Drawbold.Core.Protocol;

/// <summary>One reading of a finger that acts as a mouse (FR-27).</summary>
/// <param name="X">Fraction of the display, 0 is left.</param>
/// <param name="Y">Fraction of the display, 0 is top.</param>
/// <param name="IsDown">The left button is held.</param>
/// <param name="Time">Client time in nanoseconds.</param>
public readonly record struct MouseSample(float X, float Y, bool IsDown, long Time);

/// <summary>A batch of finger samples, in time order.</summary>
public static class MouseSamplesMessage
{
    public const int MaxCount = 256;
    public const int MaxLength = 4 + (MaxCount * SampleSize);

    private const int SampleSize = 20;

    /// <returns>The number of samples written to <paramref name="destination"/>.</returns>
    public static int Decode(ReadOnlySpan<byte> payload, Span<MouseSample> destination)
    {
        var reader = new PayloadReader(payload);
        var count = reader.UInt16();
        if (count is 0 or > MaxCount)
        {
            throw new ProtocolException($"A mouse message has {count} samples.");
        }

        reader.UInt16();
        for (var i = 0; i < count; i++)
        {
            var time = reader.Int64();
            var (x, y) = (reader.Single(), reader.Single());
            destination[i] = new MouseSample(x, y, (reader.UInt32() & 1) != 0, time);
        }

        return count;
    }

    public static int Encode(ReadOnlySpan<MouseSample> samples, Span<byte> payload)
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
            writer.UInt32(sample.IsDown ? 1u : 0);
        }

        return writer.Length;
    }
}
