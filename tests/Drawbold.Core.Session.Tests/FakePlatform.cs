// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers;
using Drawbold.Core.Session.Display;
using Drawbold.Core.Session.Pen;

namespace Drawbold.Core.Session.Tests;

/// <summary>A display whose pictures the test makes. Encoding finishes at once unless <see cref="HoldEncoder"/> is set.</summary>
internal sealed class FakePlatform : IDisplayPlatform
{
    private readonly Queue<EncodedFrame> _held = new();
    private Action<ICapturedFrame>? _onFrame;
    private Action<string>? _onStopped;
    private Action<EncodedFrame>? _onEncoded;
    private long _nextCapture;

    public byte[] EncodedData { get; set; } = [1, 2, 3];

    public bool HoldEncoder { get; set; }

    public DesktopArea Area { get; set; } = new(0, 0, 100, 100);

    public int DisposedDisplays { get; private set; }

    public bool IsCapturing => _onFrame is not null;

    public List<bool> Keyframes { get; } = [];

    /// <summary>The capture times of the frames given to the encoder.</summary>
    public List<long> Encoded { get; } = [];

    public int LiveFrames { get; private set; }

    /// <returns>The capture time of the new frame.</returns>
    public long Capture()
    {
        LiveFrames++;
        _onFrame!(new Frame(this, ++_nextCapture));
        return _nextCapture;
    }

    public void StopCapture(string reason)
    {
        _onFrame = null;
        _onStopped!(reason);
    }

    public void FinishOne() => _onEncoded!(_held.Dequeue());

    public IVirtualDisplay CreateDisplay(Panel panel, DisplayMode mode) => new Display(this);

    public IFrameSource Capture(
        IVirtualDisplay display, Panel panel, Action<ICapturedFrame> onFrame, Action<string> onStopped)
    {
        _onStopped = onStopped;
        _onFrame = onFrame;
        return new Source();
    }

    public IEncoder CreateEncoder(Panel panel, int bitsPerSecond, Action<EncodedFrame> onEncoded)
    {
        _onEncoded = onEncoded;
        return new Encoder(this);
    }

    private sealed class Display(FakePlatform platform) : IVirtualDisplay
    {
        public DesktopArea Area => platform.Area;

        public double RefreshRate => 120;

        public void SetMode(DisplayMode mode)
        {
        }

        public void Dispose() => platform.DisposedDisplays++;
    }

    private sealed class Source : IFrameSource
    {
        public bool ShowsCursor { get; set; }

        public void Dispose()
        {
        }
    }

    private sealed class Encoder(FakePlatform platform) : IEncoder
    {
        public void Encode(ICapturedFrame frame, bool keyframe)
        {
            platform.Keyframes.Add(keyframe);
            platform.Encoded.Add(frame.CaptureTime);
            var buffer = ArrayPool<byte>.Shared.Rent(platform.EncodedData.Length);
            platform.EncodedData.CopyTo(buffer, 0);
            var encoded = new EncodedFrame(buffer, platform.EncodedData.Length, keyframe);
            if (platform.HoldEncoder)
            {
                platform._held.Enqueue(encoded);
            }
            else
            {
                platform._onEncoded!(encoded);
            }
        }

        public void Dispose()
        {
        }
    }

    private sealed class Frame(FakePlatform platform, long time) : ICapturedFrame
    {
        public long CaptureTime => time;

        public void Dispose() => platform.LiveFrames--;
    }
}
