// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers;
using Drawbold.Core.Session.Pen;

namespace Drawbold.Core.Session.Display;

/// <summary>The picture cannot be shown; the message tells the user why.</summary>
public sealed class DisplayException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Creates what the operating system provides for the picture. Failures are <see cref="DisplayException"/>s.</summary>
public interface IDisplayPlatform
{
    /// <summary>Blocks until the display is part of the desktop.</summary>
    IVirtualDisplay CreateDisplay(Panel panel, DisplayMode mode);

    /// <summary>Captures the display in panel pixels until disposed.</summary>
    /// <param name="onFrame">Called on a thread of the operating system for every change; owns the frame.</param>
    /// <param name="onStopped">Called if the capture ends by itself.</param>
    IFrameSource Capture(
        IVirtualDisplay display, Panel panel, Action<ICapturedFrame> onFrame, Action<string> onStopped);

    /// <param name="onEncoded">Called on a thread of the operating system for every frame, in order; owns the frame.</param>
    IEncoder CreateEncoder(Panel panel, int bitsPerSecond, Action<EncodedFrame> onEncoded);
}

/// <summary>An extended display that exists until disposed (FR-1).</summary>
public interface IVirtualDisplay : IDisposable
{
    /// <summary>Where the display is on the desktop now. The user may move it at any time.</summary>
    DesktopArea Area { get; }

    /// <summary>The refresh rate that the operating system gave the display.</summary>
    double RefreshRate { get; }

    void SetMode(DisplayMode mode);
}

public interface IFrameSource : IDisposable
{
    /// <summary>Whether the mouse cursor is part of the picture.</summary>
    bool ShowsCursor { set; }
}

/// <summary>A picture that stays on the GPU.</summary>
public interface ICapturedFrame : IDisposable
{
    /// <summary>On the clock of <see cref="HostClock"/>.</summary>
    long CaptureTime { get; }
}

public interface IEncoder : IDisposable
{
    /// <summary>
    /// Encodes the frame without waiting for the result. The caller may dispose the frame afterwards.
    /// Every call leads to exactly one result.
    /// </summary>
    void Encode(ICapturedFrame frame, bool keyframe);
}

/// <summary>An HEVC frame in Annex B format, in a pooled buffer. Empty if the encoder failed or skipped the frame.</summary>
public sealed class EncodedFrame(byte[] pooledBuffer, int length, bool isKeyframe) : IDisposable
{
    private byte[]? _buffer = pooledBuffer;

    public static EncodedFrame Empty => new([], 0, false);

    public ReadOnlySpan<byte> Data => _buffer.AsSpan(0, length);

    public bool IsKeyframe => isKeyframe;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _buffer, null) is { Length: > 0 } buffer)
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
