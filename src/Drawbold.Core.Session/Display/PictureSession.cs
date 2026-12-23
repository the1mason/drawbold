// SPDX-License-Identifier: GPL-3.0-or-later

using Drawbold.Core.Protocol;
using Drawbold.Core.Session.Pen;
using Drawbold.Core.Session.Sessions;

namespace Drawbold.Core.Session.Display;

/// <summary>
/// The picture of one session: owns the virtual display and sends what is on it, on a thread of its
/// own, so that nothing here delays the pen. After a failure it tries again.
/// </summary>
internal sealed class PictureSession : IDisposable
{
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(1);

    private readonly IDisplayPlatform _platform;
    private readonly Panel _panel;
    private readonly int _bitsPerSecond;
    private readonly MessageStream _messages;
    private readonly Action<string?> _onProblem;
    private readonly ManualResetEventSlim _stop = new();
    private readonly Lock _lock = new();
    private readonly Thread _thread;

    private DisplayMode _mode;
    private volatile IVirtualDisplay? _display;
    private VideoPipeline? _pipeline;
    private bool _showsCursor = true;

    /// <param name="onProblem">Receives what to tell the user, or null once the picture works. Called on any thread.</param>
    public PictureSession(
        IDisplayPlatform platform,
        Panel panel,
        DisplayMode mode,
        int bitsPerSecond,
        MessageStream messages,
        Action<string?> onProblem)
    {
        (_platform, _panel, _mode, _bitsPerSecond) = (platform, panel, mode, bitsPerSecond);
        (_messages, _onProblem) = (messages, onProblem);
        _thread = new Thread(Run) { Name = "Drawbold picture", IsBackground = true, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    public VideoStats Stats { get; } = new();

    /// <summary>Where the display is on the desktop, or null while there is none.</summary>
    /// <remarks>
    /// A display that macOS has taken away has an empty area at the origin. Using it would send the
    /// pen to the corner of the main display.
    /// </remarks>
    public DesktopArea? Area => _display?.Area is { Width: > 0, Height: > 0 } area ? area : null;

    public double? RefreshRate => _display?.RefreshRate;

    /// <summary>The tablet draws its own cursor under the pen, so the one in the picture is hidden meanwhile (FR-17).</summary>
    public bool ShowsCursor
    {
        set
        {
            lock (_lock)
            {
                if (_showsCursor != value)
                {
                    _showsCursor = value;
                    if (_pipeline is not null)
                    {
                        _pipeline.ShowsCursor = value;
                    }
                }
            }
        }
    }

    public void SetMode(DisplayMode mode)
    {
        lock (_lock)
        {
            _mode = mode;
            _display?.SetMode(mode);
        }
    }

    public void RequestKeyframe()
    {
        lock (_lock)
        {
            _pipeline?.RequestKeyframe();
        }
    }

    public void Dispose()
    {
        VideoPipeline? pipeline;
        lock (_lock)
        {
            _stop.Set();
            pipeline = _pipeline;
        }

        pipeline?.Dispose();
        _thread.Join();
        _stop.Dispose();
    }

    private void Run()
    {
        try
        {
            do
            {
                try
                {
                    ShowPicture();
                }
                catch (DisplayException e)
                {
                    _onProblem(e.Message);
                }
            }
            while (!_stop.Wait(RetryInterval));
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // The connection is gone; the reading side notices and ends the session.
        }
        finally
        {
            lock (_lock)
            {
                _display?.Dispose();
                _display = null;
            }
        }
    }

    private void ShowPicture()
    {
        if (_display is null)
        {
            var display = _platform.CreateDisplay(_panel, _mode);
            lock (_lock)
            {
                _display = display;
                display.SetMode(_mode); // it may have changed meanwhile
            }
        }

        _messages.Write(new VideoStart(_panel.Width, _panel.Height, _panel.RefreshRate));
        using var pipeline = new VideoPipeline(
            _platform,
            _display,
            _panel,
            _bitsPerSecond,
            Stats,
            (number, frame) => _messages.WriteVideo(number, frame.Data, frame.IsKeyframe));
        lock (_lock)
        {
            if (_stop.IsSet)
            {
                return;
            }

            _pipeline = pipeline;
            pipeline.ShowsCursor = _showsCursor;
        }

        try
        {
            _onProblem(null);
            pipeline.Run();
        }
        finally
        {
            lock (_lock)
            {
                _pipeline = null;
            }
        }
    }
}
