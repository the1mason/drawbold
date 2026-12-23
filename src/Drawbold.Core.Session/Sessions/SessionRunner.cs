// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Drawbold.Core.Protocol;
using Drawbold.Core.Session.Display;
using Drawbold.Core.Session.Pen;
using Drawbold.Core.Transport;

namespace Drawbold.Core.Session.Sessions;

/// <param name="IsConnected">A session is running.</param>
/// <param name="Text">What to show the user.</param>
/// <param name="Warning">Something that works but should be fixed, or null.</param>
/// <param name="Unapproved">A device that the user can choose to use (D19), or null.</param>
/// <param name="Panel">The screen of the connected tablet, or null.</param>
public sealed record SessionStatus(
    bool IsConnected, string Text, string? Warning = null, DeviceInfo? Unapproved = null, Panel? Panel = null);

/// <summary>Keeps a session running whenever a tablet is available, on a thread of its own.</summary>
/// <param name="initialMode">Chooses the display mode for a tablet that has just connected.</param>
public sealed class SessionRunner(
    ITransport transport,
    IInputInjector injector,
    IDisplayPlatform platform,
    Func<Panel, DisplayMode> initialMode,
    string appVersion) : IDisposable
{
    // Far below what the link carries (docs/measurements.md) and within what the tablet decodes at 120 Hz.
    private const int BitsPerSecond = 200_000_000;
    private const int SlowLinkBitsPerSecond = 80_000_000;

    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(1);

    private readonly ManualResetEventSlim _stop = new();
    private readonly Lock _sessionLock = new();
    private readonly Lock _statusLock = new();
    private Thread? _thread;
    private volatile HostSession? _session;

    /// <summary>Raised on background threads when the status changes.</summary>
    public event Action<SessionStatus>? StatusChanged;

    /// <summary>Raised on the session thread with the latency figures of each finished session.</summary>
    public event Action<string>? SessionEnded;

    public SessionStatus Status { get; private set; } = new(false, "Starting");

    /// <summary>What the pen covers, or null while the tablet shows no picture.</summary>
    public DesktopArea? DisplayArea => _session?.Picture?.Area;

    /// <summary>Figures of the running session for the user (FR-26), or null. Rates count from the previous call.</summary>
    public string? Report()
    {
        var session = _session;
        return session?.Picture is not { } picture ? null : string.Create(
            CultureInfo.InvariantCulture,
            $"""
            Display refresh     {picture.RefreshRate ?? 0:0} Hz
            {picture.Stats.Report()}
            Pen to Mac          {session.ArrivalLatency}
            Pen receive to post {session.InjectLatency}
            """);
    }

    public void SetMode(DisplayMode mode) => _session?.Picture?.SetMode(mode);

    public void Start()
    {
        _thread = new Thread(Run) { Name = "Drawbold input", IsBackground = true, Priority = ThreadPriority.Highest };
        _thread.Start();
    }

    public void Dispose()
    {
        if (_stop.IsSet)
        {
            return;
        }

        _stop.Set();
        lock (_sessionLock)
        {
            _session?.Close();
        }

        // Lets the session release the pen, so that no button stays down after quitting.
        if (_thread is null || _thread.Join(TimeSpan.FromSeconds(2)))
        {
            _stop.Dispose();
        }
    }

    private void Run()
    {
        do
        {
            SetStatus(TryOnce());
        }
        while (!_stop.Wait(RetryInterval));
    }

    /// <returns>Why there is no session now.</returns>
    private SessionStatus TryOnce()
    {
        try
        {
            var device = transport.FindDevice();
            return device?.State switch
            {
                null => new SessionStatus(false, "Connect the tablet with a USB cable"),
                DeviceState.Ready => RunSession(device),
                DeviceState.NeedsApproval => new SessionStatus(false, "New tablet found", Unapproved: device),
                _ => new SessionStatus(false, device.Detail),
            };
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            return new SessionStatus(false, e.Message);
        }
    }

    private SessionStatus RunSession(DeviceInfo device)
    {
        // Without the app, nothing on the tablet answers.
        var openApp = new SessionStatus(false, "Open Drawbold on the tablet");
        var stream = transport.Open(device);
        using (stream)
        {
            var session = new HostSession(
                stream, new PenInput(injector, () => DisplayArea), new MouseInput(injector, () => DisplayArea), appVersion);
            lock (_sessionLock)
            {
                if (_stop.IsSet)
                {
                    return openApp;
                }

                _session = session;
            }

            try
            {
                session.Run((ack, messages) =>
                {
                    var panel = new Panel(ack.PanelWidth, ack.PanelHeight, ack.RefreshRate);
                    var connected = new SessionStatus(
                        true,
                        $"Connected ({panel.Width}×{panel.Height}, {Speed(device)})",
                        device.IsSlow ? "Slow USB link: use a USB 3 cable (5 Gb/s)" : null,
                        Panel: panel);
                    SetStatus(connected);
                    return new PictureSession(
                        platform,
                        panel,
                        initialMode(panel),
                        device.IsSlow ? SlowLinkBitsPerSecond : BitsPerSecond,
                        messages,
                        problem => SetStatus(problem is null ? connected : connected with { Warning = problem }));
                });
                return openApp;
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                return openApp;
            }
            catch (Exception e) when (e is VersionMismatchException or ProtocolException)
            {
                return new SessionStatus(false, e.Message);
            }
            finally
            {
                lock (_sessionLock)
                {
                    _session = null;
                }

                if (session.InjectLatency.Count > 0)
                {
                    SessionEnded?.Invoke(
                        $"pen receive to post: {session.InjectLatency}; pen to Mac: {session.ArrivalLatency}");
                }

                if (session.Picture is { } picture)
                {
                    SessionEnded?.Invoke(picture.Stats.Report());
                }
            }
        }
    }

    private static string Speed(DeviceInfo device) => device.MegabitsPerSecond >= 1000
        ? string.Create(CultureInfo.InvariantCulture, $"USB {device.MegabitsPerSecond / 1000} Gb/s")
        : string.Create(CultureInfo.InvariantCulture, $"USB {device.MegabitsPerSecond} Mb/s");

    private void SetStatus(SessionStatus status)
    {
        lock (_statusLock)
        {
            if (status != Status)
            {
                Status = status;
                StatusChanged?.Invoke(status);
            }
        }
    }
}
