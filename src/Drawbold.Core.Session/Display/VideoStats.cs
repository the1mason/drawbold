// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Drawbold.Core.Protocol;
using Drawbold.Core.Session.Sessions;

namespace Drawbold.Core.Session.Display;

/// <summary>Counts and times the frames of one session (FR-26). Thread-safe.</summary>
public sealed class VideoStats
{
    private readonly Lock _lock = new();

    // The times of recent frames by number, for the answers of the client.
    private readonly (uint Number, long Captured)[] _frames = new (uint, long)[256];

    private long _captured;
    private long _skipped;
    private long _sent;
    private long _bytes;
    private long _shown;
    private (long Time, long Captured, long Sent, long Bytes, long Shown) _previous = (HostClock.Now, 0, 0, 0, 0);

    /// <summary>From the start of encoding to its result.</summary>
    public LatencyStats Encode { get; } = new();

    /// <summary>From the capture of a frame to the link having taken it.</summary>
    public LatencyStats CaptureToSent { get; } = new();

    /// <summary>From the arrival of a frame on the tablet to its appearance on the panel.</summary>
    public LatencyStats ArrivalToShown { get; } = new();

    /// <summary>From the capture of a frame to its appearance on the panel.</summary>
    public LatencyStats CaptureToShown { get; } = new();

    public void Captured(bool skippedPrevious)
    {
        lock (_lock)
        {
            _captured++;
            _skipped += skippedPrevious ? 1 : 0;
        }
    }

    public void Encoded(uint number, long captureTime, long started)
    {
        lock (_lock)
        {
            _frames[number % _frames.Length] = (number, captureTime);
        }

        Encode.Add(HostClock.Now - started);
    }

    public void Sent(uint number, int bytes)
    {
        lock (_lock)
        {
            _sent++;
            _bytes += bytes;
            var frame = _frames[number % _frames.Length];
            if (frame.Number == number)
            {
                CaptureToSent.Add(HostClock.Now - frame.Captured);
            }
        }
    }

    /// <param name="clockOffset">Client time minus host time, or null while it is unknown.</param>
    public void Shown(in FrameShown shown, long? clockOffset)
    {
        lock (_lock)
        {
            _shown++;
            ArrivalToShown.Add(shown.Shown - shown.Received);
            var frame = _frames[shown.Frame % _frames.Length];
            if (frame.Number == shown.Frame && clockOffset is { } offset)
            {
                CaptureToShown.Add(shown.Shown - offset - frame.Captured);
            }
        }
    }

    /// <summary>Rates since the previous call, and latencies of the recent frames.</summary>
    public string Report()
    {
        lock (_lock)
        {
            var now = (Time: HostClock.Now, Captured: _captured, Sent: _sent, Bytes: _bytes, Shown: _shown);
            var seconds = Math.Max((now.Time - _previous.Time) / 1e9, 1e-3);
            var text = string.Create(
                CultureInfo.InvariantCulture,
                $"""
                Frames per second   {(now.Captured - _previous.Captured) / seconds:0} captured, {(now.Sent - _previous.Sent) / seconds:0} sent, {(now.Shown - _previous.Shown) / seconds:0} shown
                Picture data        {(now.Bytes - _previous.Bytes) * 8 / seconds / 1e6:0.0} Mb/s
                Skipped frames      {_skipped} of {_captured}
                Encode              {Encode}
                Capture to sent     {CaptureToSent}
                Arrival to shown    {ArrivalToShown}
                Capture to shown    {CaptureToShown}
                """);
            _previous = now;
            return text;
        }
    }
}
