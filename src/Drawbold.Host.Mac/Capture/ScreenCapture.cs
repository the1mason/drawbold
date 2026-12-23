// SPDX-License-Identifier: GPL-3.0-or-later

using CoreFoundation;
using CoreGraphics;
using CoreMedia;
using CoreVideo;
using Drawbold.Core.Session.Display;
using Drawbold.Core.Session.Sessions;
using ScreenCaptureKit;

namespace Drawbold.Host.Mac.Capture;

/// <summary>Captures one display with ScreenCaptureKit (D6), always in panel pixels.</summary>
internal sealed class ScreenCapture : IFrameSource
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(5);

    private readonly DispatchQueue _queue = new("com.the1mason.drawbold.capture");
    private readonly SCStreamConfiguration _configuration;
    private readonly Output _output;
    private readonly SCStream _stream;

    public ScreenCapture(uint displayId, Panel panel, Action<ICapturedFrame> onFrame, Action<string> onStopped)
    {
        if (!ScreenRecordingAccess.IsGranted)
        {
            throw new DisplayException("No picture: allow Screen Recording for Drawbold");
        }

        _configuration = new SCStreamConfiguration
        {
            Width = (nuint)panel.Width,
            Height = (nuint)panel.Height,
            MinimumFrameInterval = new CMTime(1, panel.RefreshRate),
            PixelFormat = CVPixelFormatType.CV32BGRA,
            WeakColorSpaceName = CGColorSpaceNames.Srgb,
            QueueDepth = 6,
            ShowsCursor = true,

            // The scaled sizes differ from the shape of the panel by a fraction of a pixel.
            PreservesAspectRatio = false,
        };
        _output = new Output(onFrame, onStopped);
        using var filter = new SCContentFilter(FindDisplay(displayId), Array.Empty<SCWindow>(), SCContentFilterOption.Exclude);
        _stream = new SCStream(filter, _configuration, _output);
        if (!_stream.AddStreamOutput(_output, SCStreamOutputType.Screen, _queue, out var error))
        {
            throw new DisplayException("No picture: " + error?.LocalizedDescription);
        }

        Wait(_stream.StartCapture);
    }

    public bool ShowsCursor
    {
        set => _queue.DispatchAsync(() =>
        {
            _configuration.ShowsCursor = value;
            _stream.UpdateConfiguration(_configuration, _ => { });
        });
    }

    public void Dispose()
    {
        _output.Close();
        try
        {
            Wait(_stream.StopCapture);
        }
        catch (DisplayException)
        {
            // It had already stopped.
        }

        _stream.Dispose();
    }

    private static SCDisplay FindDisplay(uint id)
    {
        // A new display takes a moment to become known to ScreenCaptureKit.
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var content = SCShareableContent.GetShareableContentAsync(false, false);
            Wait(content);
            if (Array.Find(content.Result.Displays, d => d.DisplayId == id) is { } display)
            {
                return display;
            }

            Thread.Sleep(100);
        }

        throw new DisplayException("No picture: macOS does not offer the virtual display for capture");
    }

    private static void Wait(Action<Action<NSError?>> start)
    {
        var done = new TaskCompletionSource();
        start(error =>
        {
            if (error is null)
            {
                done.TrySetResult();
            }
            else
            {
                done.TrySetException(new NSErrorException(error));
            }
        });
        Wait(done.Task);
    }

    private static void Wait(Task task)
    {
        try
        {
            if (!task.Wait(StartTimeout))
            {
                throw new DisplayException("No picture: screen capture does not answer");
            }
        }
        catch (AggregateException e)
        {
            throw new DisplayException("No picture: " + e.InnerException!.Message, e);
        }
    }

    private sealed class Output(Action<ICapturedFrame> onFrame, Action<string> onStopped)
        : NSObject, ISCStreamOutput, ISCStreamDelegate
    {
        private volatile bool _closed;

        public void Close() => _closed = true;

        [Export("stream:didOutputSampleBuffer:ofType:")]
        public void DidOutputSampleBuffer(SCStream stream, CMSampleBuffer sampleBuffer, SCStreamOutputType type)
        {
            // The capture pool runs dry if buffers wait for the garbage collector.
            using (sampleBuffer)
            {
                // Without an image nothing changed on the screen.
                if (!_closed && sampleBuffer.GetImageBuffer() is CVPixelBuffer image)
                {
                    // The timestamp can be the coming screen refresh, a little in the future.
                    var time = Math.Min((long)(sampleBuffer.PresentationTimeStamp.Seconds * 1e9), HostClock.Now);
                    onFrame(new CapturedFrame(image, time));
                }
            }
        }

        [Export("stream:didStopWithError:")]
        public void DidStop(SCStream stream, NSError error)
        {
            if (!_closed)
            {
                onStopped("No picture: " + error.LocalizedDescription);
            }
        }
    }
}

internal sealed class CapturedFrame(CVPixelBuffer image, long captureTime) : ICapturedFrame
{
    public CVPixelBuffer Image => image;

    public long CaptureTime => captureTime;

    public void Dispose() => image.Dispose();
}
