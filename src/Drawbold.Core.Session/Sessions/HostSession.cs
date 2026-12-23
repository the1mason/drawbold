// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using Drawbold.Core.Protocol;
using Drawbold.Core.Session.Pen;

namespace Drawbold.Core.Session.Sessions;

/// <summary>The two apps speak different protocol versions; retrying does not help.</summary>
public sealed class VersionMismatchException(string message) : Exception(message);

/// <summary>One connection to the client, from the handshake to its end.</summary>
public sealed class HostSession(Stream stream, PenInput pen, string appVersion)
{
    private const int HandshakeTimeout = 3000;
    private const int SilenceTimeout = 6000;
    private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(2);

    private readonly MessageStream _messages = new(stream);
    private readonly PenSample[] _samples = new PenSample[PenSamplesMessage.MaxCount];
    private readonly ClockSync _clock = new();

    /// <summary>From receiving a pen message to having injected its last event (NFR-2).</summary>
    public LatencyStats InjectLatency { get; } = new();

    /// <summary>From the pen touching the digitizer to receiving the sample; the newest sample of each message.</summary>
    public LatencyStats ArrivalLatency { get; } = new();

    /// <summary>
    /// Runs on the calling thread until the client says goodbye or an exception ends the session.
    /// Always leaves the pen released.
    /// </summary>
    public void Run(Action<HelloAck> connected)
    {
        try
        {
            stream.ReadTimeout = HandshakeTimeout;
            connected(Handshake());
            stream.ReadTimeout = SilenceTimeout;
            using var pings = new Timer(_ => SendPing(), null, TimeSpan.Zero, PingInterval);
            while (Receive())
            {
            }
        }
        catch (ProtocolException e)
        {
            TrySend(new ErrorMessage(ErrorCode.Malformed, e.Message));
            throw;
        }
        finally
        {
            pen.Leave();
        }
    }

    /// <summary>Says goodbye and ends the session. Callable from any thread.</summary>
    public void Close()
    {
        TrySend(default(Bye));
        stream.Dispose();
    }

    private static long Now => Stopwatch.GetElapsedTime(0).Ticks * 100;

    private HelloAck Handshake()
    {
        _messages.Write(default(Sync));
        _messages.Write(new Hello(ProtocolVersion.Current, appVersion));
        _messages.ReadSync();
        var type = _messages.Read(out var payload);
        if (type == MessageType.Error)
        {
            throw ToException(ErrorMessage.Decode(payload));
        }

        if (type != MessageType.HelloAck)
        {
            throw new ProtocolException($"Expected HelloAck, received {type}.");
        }

        var ack = HelloAck.Decode(payload);
        if (!ack.Version.IsCompatibleWith(ProtocolVersion.Current))
        {
            var text = $"The Mac app speaks protocol {ProtocolVersion.Current}, the tablet app {ack.Version}; update the older one";
            TrySend(new ErrorMessage(ErrorCode.VersionMismatch, text));
            throw new VersionMismatchException(text);
        }

        return ack;
    }

    private bool Receive()
    {
        var type = _messages.Read(out var payload);
        var received = Now;
        switch (type)
        {
            case MessageType.PenSamples:
                var count = PenSamplesMessage.Decode(payload, _samples);
                foreach (ref readonly var sample in _samples.AsSpan(0, count))
                {
                    pen.Process(sample);
                }

                InjectLatency.Add(Now - received);
                if (_clock.IsSynced)
                {
                    ArrivalLatency.Add(received - (_samples[count - 1].Time - _clock.Offset));
                }

                return true;
            case MessageType.PenLeave:
                _ = PenLeave.Decode(payload);
                pen.Leave();
                return true;
            case MessageType.Pong:
                var pong = Pong.Decode(payload);
                _clock.Add(pong.HostTime, pong.ClientTime, received);
                return true;
            case MessageType.Error:
                throw ToException(ErrorMessage.Decode(payload));
            case MessageType.Bye:
                return false;
            default:
                return true;
        }
    }

    private static Exception ToException(ErrorMessage error) => error.Code == ErrorCode.VersionMismatch
        ? new VersionMismatchException(error.Text)
        : new IOException("The tablet ended the session: " + error.Text);

    private void SendPing() => TrySend(new Ping(Now));

    private void TrySend<T>(in T message)
        where T : IMessage<T>
    {
        try
        {
            _messages.Write(message);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // The connection is gone; the reading side notices and ends the session.
        }
    }
}
