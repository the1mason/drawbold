// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Drawbold.Core.Protocol;
using Drawbold.Core.Session.Display;
using Drawbold.Core.Session.Pen;
using Drawbold.Core.Session.Sessions;
using Drawbold.Core.Transport;

namespace Drawbold.Core.Session.Tests;

/// <summary>Runs whole sessions over a local socket against a fake tablet.</summary>
public sealed class SessionTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly HelloAck Ack = new(ProtocolVersion.Current, "test", 2800, 1752, 120);
    private static readonly PenSample Touch = new(0.5f, 0.5f, 0.5f, 0, 0, true, false);

    private readonly FakeTransport _transport = new();
    private readonly Recorder _recorder = new();
    private readonly FakePlatform _platform = new();
    private readonly SessionRunner _runner;

    public SessionTests()
    {
        _runner = new SessionRunner(_transport, _recorder, _platform, DisplayMode.NativeFor, "test");
        _runner.StatusChanged += status => _recorder.Log.Add(status.Text);
    }

    public void Dispose()
    {
        _runner.Dispose();
        _transport.Dispose();
    }

    [Fact]
    public void Pen_input_reaches_the_injector_and_a_lost_connection_releases_it()
    {
        using var tablet = Connect();
        tablet.SendSamples(Touch, Touch);
        Expect("enter", "Down", "Drag");

        tablet.Dispose();

        Expect("Up", "leave", "Open Drawbold on the tablet");
    }

    [Fact]
    public void Quitting_mid_stroke_releases_the_pen()
    {
        using var tablet = Connect();
        tablet.SendSamples(Touch);
        Expect("enter", "Down");

        _runner.Dispose();

        Expect("Up", "leave");
    }

    [Fact]
    public void Slow_link_gives_a_warning()
    {
        using var tablet = Connect();

        Assert.Equal("Slow USB link: use a USB 3 cable (5 Gb/s)", _runner.Status.Warning);
    }

    [Fact]
    public void Unknown_device_is_offered_but_not_opened()
    {
        _transport.State = DeviceState.NeedsApproval;
        _runner.Start();

        Expect("New tablet found");
        Assert.Equal("Tab", _runner.Status.Unapproved?.Name);
        Assert.False(_transport.HasConnection);
    }

    [Fact]
    public void Reconnects_after_goodbye()
    {
        using (var tablet = Connect())
        {
            tablet.Messages.Write(default(Bye));
            Expect("Open Drawbold on the tablet");
        }

        using var again = Accept();
        Expect("Connected (2800×1752, USB 480 Mb/s)");
    }

    [Fact]
    public void Sends_pings_after_the_handshake()
    {
        using var tablet = Connect();

        while (tablet.Messages.Read(out _) != MessageType.Ping)
        {
        }
    }

    [Fact]
    public void Unknown_messages_are_skipped()
    {
        using var tablet = Connect();
        tablet.Stream.Write([99, 0, 0, 0, 2, 0, 0, 0, 1, 2]);
        tablet.SendSamples(Touch);

        Expect("enter", "Down");
    }

    [Fact]
    public void Malformed_message_ends_the_session_with_an_error()
    {
        using var tablet = Connect();
        tablet.Stream.Write([17, 0, 0, 0, 1, 0, 0, 0, 0]);

        Expect("A message is too short.");
        while (true)
        {
            var type = tablet.Messages.Read(out var payload);
            if (type is not (MessageType.Ping or MessageType.VideoStart))
            {
                Assert.Equal(MessageType.Error, type);
                Assert.Equal(ErrorCode.Malformed, ErrorMessage.Decode(payload).Code);
                break;
            }
        }
    }

    [Fact]
    public void Different_major_version_is_explained_on_both_sides()
    {
        _runner.Start();
        using var tablet = Accept(Ack with { Version = new ProtocolVersion(9, 0) });

        Assert.Equal(MessageType.Error, tablet.Messages.Read(out var payload));
        var error = ErrorMessage.Decode(payload);
        Assert.Equal(ErrorCode.VersionMismatch, error.Code);
        Expect(error.Text);
    }

    [Fact]
    public void A_captured_frame_reaches_the_tablet_whole_and_its_answer_is_counted()
    {
        using var tablet = Connect();
        var data = new byte[150_000];
        Random.Shared.NextBytes(data);
        _platform.EncodedData = data;

        _platform.Capture();

        var (frame, received) = tablet.ReadFrame();
        Assert.Equal(data, received);
        tablet.Messages.Write(new FrameShown(frame, 1, 2));
        tablet.SendSamples(Touch);
        Expect("enter", "Down");
        Assert.Contains("(1 measurements)", _runner.Report()!.Split('\n').Single(l => l.StartsWith("Arrival", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_key_frame_is_sent_on_request_without_a_new_picture()
    {
        using var tablet = Connect();
        _platform.Capture();
        tablet.ReadFrame();

        tablet.Messages.Write(default(KeyframeRequest));

        tablet.ReadFrame();
        Assert.Equal([true, true], _platform.Keyframes);
    }

    [Fact]
    public void The_display_disappears_with_the_connection()
    {
        using (Connect())
        {
            Assert.NotNull(_runner.DisplayArea);
        }

        Expect("Open Drawbold on the tablet");
        Assert.Null(_runner.DisplayArea);
        Assert.Equal(1, _platform.DisposedDisplays);
    }

    [Fact]
    public void A_display_that_macOS_took_away_releases_the_pen()
    {
        using var tablet = Connect();
        tablet.SendSamples(Touch);
        Expect("enter", "Down");

        _platform.Area = default;
        tablet.SendSamples(Touch);

        Expect("Up", "leave");
    }

    [Fact]
    public void A_picture_that_fails_is_reported_and_tried_again()
    {
        using var tablet = Connect();

        _platform.StopCapture("The screen went away");

        Expect("Connected (2800×1752, USB 480 Mb/s)");
        Assert.Equal("The screen went away", _runner.Status.Warning);
        Expect("Connected (2800×1752, USB 480 Mb/s)");
        Assert.NotEqual("The screen went away", _runner.Status.Warning);
        _platform.Capture();
        tablet.ReadFrame();
    }

    [Fact]
    public void Fingers_act_as_a_mouse_and_are_released_with_the_connection()
    {
        using var tablet = Connect();
        tablet.SendMouse(new MouseSample(0.5f, 0.5f, true, 1), new MouseSample(0.6f, 0.5f, true, 2));
        Expect("mouse Down", "mouse Drag");

        tablet.Dispose();

        Expect("mouse Up");
    }

    private FakeTablet Connect()
    {
        _runner.Start();
        var tablet = Accept();
        Expect("Connected (2800×1752, USB 480 Mb/s)");
        Assert.True(SpinWait.SpinUntil(() => _platform.IsCapturing, Timeout), "The capture did not start");
        return tablet;
    }

    private FakeTablet Accept(HelloAck? ack = null)
    {
        var tablet = new FakeTablet(_transport.Accept());
        tablet.Messages.ReadSync();
        Assert.Equal(MessageType.Hello, tablet.Messages.Read(out _));
        tablet.SendSamples(Touch); // left over from an earlier session: must be skipped
        tablet.Stream.Write([1, 2, 3]);
        tablet.Messages.Write(default(Sync));
        tablet.Messages.Write(ack ?? Ack);
        return tablet;
    }

    private void Expect(params string[] entries)
    {
        foreach (var entry in entries)
        {
            Assert.True(_recorder.Log.TryTake(out var actual, Timeout), $"Timed out waiting for: {entry}");
            Assert.Equal(entry, actual);
        }
    }

    private sealed class FakeTablet(Stream stream) : IDisposable
    {
        public Stream Stream => stream;

        public MessageStream Messages { get; } = new(stream);

        public void SendSamples(params PenSample[] samples)
        {
            var buffer = new byte[MessageHeader.Size + PenSamplesMessage.MaxLength];
            var length = PenSamplesMessage.Encode(samples, buffer.AsSpan(MessageHeader.Size));
            new MessageHeader(MessageType.PenSamples, length).Encode(buffer);
            stream.Write(buffer, 0, MessageHeader.Size + length);
        }

        public void SendMouse(params MouseSample[] samples)
        {
            var buffer = new byte[MessageHeader.Size + MouseSamplesMessage.MaxLength];
            var length = MouseSamplesMessage.Encode(samples, buffer.AsSpan(MessageHeader.Size));
            new MessageHeader(MessageType.MouseSamples, length).Encode(buffer);
            stream.Write(buffer, 0, MessageHeader.Size + length);
        }

        public (uint Number, byte[] Data) ReadFrame()
        {
            var frame = new List<byte>();
            while (true)
            {
                if (Messages.Read(out var payload) == MessageType.VideoData)
                {
                    var part = VideoDataMessage.Decode(payload, out var data);
                    frame.AddRange(data);
                    if (part.IsLast)
                    {
                        return (part.Frame, frame.ToArray());
                    }
                }
            }
        }

        public void Dispose() => stream.Dispose();
    }

    private sealed class FakeTransport : ITransport, IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        public FakeTransport() => _listener.Start();

        public DeviceInfo? FindDevice() => new("id", "Tab", State, MegabitsPerSecond: 480);

        public DeviceState State { get; set; } = DeviceState.Ready;

        public Stream Open(DeviceInfo device)
        {
            var client = new TcpClient();
            client.Connect((IPEndPoint)_listener.LocalEndpoint);
            return client.GetStream();
        }

        public NetworkStream Accept()
        {
            var accepted = _listener.AcceptSocketAsync();
            Assert.True(accepted.Wait(Timeout), "The host did not connect");
            return new NetworkStream(accepted.Result, ownsSocket: true) { ReadTimeout = (int)Timeout.TotalMilliseconds };
        }

        public bool HasConnection => _listener.Pending();

        public void Dispose() => _listener.Dispose();
    }

    private sealed class Recorder : IInputInjector
    {
        public BlockingCollection<string> Log { get; } = [];

        public void SetProximity(bool inRange) => Log.Add(inRange ? "enter" : "leave");

        public void Inject(in PenEvent penEvent) => Log.Add(penEvent.Phase.ToString());

        public void InjectMouse(PenPhase phase, double x, double y) => Log.Add("mouse " + phase);
    }
}
