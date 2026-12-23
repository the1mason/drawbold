// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Concurrent;
using Drawbold.Core.Protocol;
using Drawbold.Core.Session.Sessions;

namespace Drawbold.Core.Session.Display;

/// <summary>
/// Moves the picture from the virtual display to the client: capture, encode, send. If the link or
/// the encoder is busy, frames in between are skipped, but the newest one is always sent.
/// </summary>
public sealed class VideoPipeline : IDisposable
{
    // The encoder takes a little longer than a frame at 120 Hz. Measured: with one frame inside it falls
    // behind and pictures wait longer; more than two only wait for each other.
    private const int MaxInEncoder = 2;

    // Two in the encoder, one being sent and one waiting to be sent.
    private const int MaxInFlight = 4;

    // An encoded frame cannot be dropped without breaking the ones after it, so a slow link must
    // hold back the encoder early.
    private const int MaxQueuedBytes = 1 << 20;
    private const int MaxFailures = 10;

    private readonly Action<uint, EncodedFrame> _send;
    private readonly VideoStats _stats;
    private readonly BlockingCollection<Outgoing> _queue = [];
    private readonly Queue<(uint Number, long CaptureTime, long Started)> _encoding = new();
    private readonly Lock _lock = new();
    private readonly IEncoder _encoder;
    private readonly IFrameSource _source;

    private ICapturedFrame? _latest;
    private bool _latestIsNew;
    private bool _keyframeNeeded = true;
    private int _inFlight;
    private long _queuedBytes;
    private uint _nextNumber;
    private int _failures;
    private string? _failure;
    private bool _disposed;

    /// <param name="send">Sends one frame and blocks until the link took it.</param>
    public VideoPipeline(
        IDisplayPlatform platform,
        IVirtualDisplay display,
        Panel panel,
        int bitsPerSecond,
        VideoStats stats,
        Action<uint, EncodedFrame> send)
    {
        (_send, _stats) = (send, stats);
        _encoder = platform.CreateEncoder(panel, bitsPerSecond, OnEncoded);
        try
        {
            _source = platform.Capture(display, panel, OnFrame, Fail);
        }
        catch
        {
            _encoder.Dispose();
            throw;
        }
    }

    public bool ShowsCursor
    {
        set => _source.ShowsCursor = value;
    }

    /// <summary>Sends frames on the calling thread until the pipeline is disposed.</summary>
    /// <exception cref="DisplayException">The capture or the encoder stopped working.</exception>
    public void Run()
    {
        foreach (var (number, frame) in _queue.GetConsumingEnumerable())
        {
            using (frame)
            {
                var length = frame.Data.Length;
                if (length > 0)
                {
                    _send(number, frame);
                    _stats.Sent(number, length);
                }

                lock (_lock)
                {
                    _inFlight--;
                    _queuedBytes -= length;
                    EncodeLatest();
                }
            }
        }

        lock (_lock)
        {
            if (_failure is not null && !_disposed)
            {
                throw new DisplayException(_failure);
            }
        }
    }

    /// <summary>The client lost the stream; start over from the current picture.</summary>
    public void RequestKeyframe()
    {
        lock (_lock)
        {
            _keyframeNeeded = true;
            _latestIsNew = true;
            EncodeLatest();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _queue.CompleteAdding();
        }

        // Outside the lock: both wait for callbacks that take it.
        _source.Dispose();
        _encoder.Dispose();
        _latest?.Dispose();
        foreach (var (_, frame) in _queue.GetConsumingEnumerable())
        {
            frame.Dispose();
        }
    }

    // Ends Run, whose caller then disposes the pipeline.
    private void Fail(string reason)
    {
        lock (_lock)
        {
            _failure ??= reason;
            _queue.CompleteAdding();
        }
    }

    private void OnFrame(ICapturedFrame frame)
    {
        lock (_lock)
        {
            if (_disposed)
            {
                frame.Dispose();
                return;
            }

            _stats.Captured(skippedPrevious: _latestIsNew && _latest is not null);
            _latest?.Dispose();
            _latest = frame;
            _latestIsNew = true;
            EncodeLatest();
        }
    }

    // Holds the lock.
    private void EncodeLatest()
    {
        if (_queue.IsAddingCompleted || _latest is null || !_latestIsNew || _encoding.Count >= MaxInEncoder || _inFlight >= MaxInFlight || _queuedBytes >= MaxQueuedBytes)
        {
            return;
        }

        _latestIsNew = false;
        _inFlight++;
        _encoding.Enqueue((_nextNumber++, _latest.CaptureTime, HostClock.Now));
        var keyframe = _keyframeNeeded;
        _keyframeNeeded = false;
        _encoder.Encode(_latest, keyframe);
    }

    private void OnEncoded(EncodedFrame frame)
    {
        lock (_lock)
        {
            var (number, captureTime, started) = _encoding.Dequeue();
            if (_queue.IsAddingCompleted)
            {
                frame.Dispose();
                return;
            }

            if (frame.Data.IsEmpty)
            {
                if (++_failures == MaxFailures)
                {
                    Fail("The Mac cannot encode the picture");
                    return;
                }

                // The change it held must still reach the client.
                _keyframeNeeded = true;
                _latestIsNew = true;
            }
            else
            {
                _failures = 0;
                _stats.Encoded(number, captureTime, started);
            }

            _queuedBytes += frame.Data.Length;
            _queue.Add(new Outgoing(number, frame));
            EncodeLatest();
        }
    }

    private readonly record struct Outgoing(uint Number, EncodedFrame Frame);
}
