// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Drawbold.Core.Protocol;
using Drawbold.Core.Session.Pen;
using Drawbold.Core.Transport;

namespace Drawbold.Core.Session.Sessions;

/// <param name="IsConnected">A session is running.</param>
/// <param name="Text">What to show the user.</param>
/// <param name="Warning">Something that works but should be fixed, or null.</param>
/// <param name="Unapproved">A device that the user can choose to use (D19), or null.</param>
public sealed record SessionStatus(
    bool IsConnected, string Text, string? Warning = null, DeviceInfo? Unapproved = null);

/// <summary>Keeps a session running whenever a tablet is available, on a thread of its own.</summary>
public sealed class SessionRunner(ITransport transport, PenInput pen, string appVersion) : IDisposable
{
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(1);

    private readonly ManualResetEventSlim _stop = new();
    private readonly Lock _sessionLock = new();
    private Thread? _thread;
    private HostSession? _session;

    /// <summary>Raised on the session thread when the status changes.</summary>
    public event Action<SessionStatus>? StatusChanged;

    /// <summary>Raised on the session thread with the latency figures of each finished session.</summary>
    public event Action<string>? SessionEnded;

    public SessionStatus Status { get; private set; } = new(false, "Starting");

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
            var session = new HostSession(stream, pen, appVersion);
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
                session.Run(ack => SetStatus(new SessionStatus(
                    true,
                    $"Connected ({ack.PanelWidth}×{ack.PanelHeight}, {Speed(device)})",
                    device.IsSlow ? "Slow USB link: use a USB 3 cable (5 Gb/s)" : null)));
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
            }
        }
    }

    private static string Speed(DeviceInfo device) => device.MegabitsPerSecond >= 1000
        ? string.Create(CultureInfo.InvariantCulture, $"USB {device.MegabitsPerSecond / 1000} Gb/s")
        : string.Create(CultureInfo.InvariantCulture, $"USB {device.MegabitsPerSecond} Mb/s");

    private void SetStatus(SessionStatus status)
    {
        if (status != Status)
        {
            Status = status;
            StatusChanged?.Invoke(status);
        }
    }
}
