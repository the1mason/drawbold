// SPDX-License-Identifier: GPL-3.0-or-later

using Drawbold.Core.Protocol;
using Drawbold.Core.Session.Pen;

namespace Drawbold.Core.Session.Tests;

public class PenInputTests
{
    private static readonly PenSample Hover = new(0.5f, 0.5f, 0, 0, 0, false, false);
    private static readonly PenSample Touch = Hover with { InContact = true, Pressure = 0.5f };

    private readonly Recorder _recorder = new();
    private readonly PenInput _input;
    private DesktopArea? _area = new(0, 0, 1000, 500);

    public PenInputTests() => _input = new PenInput(_recorder, () => _area);

    [Fact]
    public void Stroke_is_bracketed_by_proximity()
    {
        Process(Hover, Touch, Touch, Hover);
        _input.Leave();

        Assert.Equal(["enter", "Hover None", "Down Primary", "Drag Primary", "Up Primary", "Hover None", "leave"], _recorder.Log);
    }

    [Fact]
    public void Leaving_mid_stroke_releases_the_button_first()
    {
        Process(Touch);
        _input.Leave();
        _input.Leave();

        Assert.Equal(["enter", "Down Primary", "Up Primary", "leave"], _recorder.Log);
        Assert.Equal(0, _recorder.Events[^1].Pressure);
    }

    [Fact]
    public void Without_a_picture_the_pen_is_released_and_does_nothing()
    {
        Process(Touch);
        _area = null;
        Process(Touch, Hover);

        Assert.Equal(["enter", "Down Primary", "Up Primary", "leave"], _recorder.Log);
    }

    [Fact]
    public void Fingers_move_and_click_the_mouse()
    {
        var mouse = new MouseInput(_recorder, () => _area);
        mouse.Process(new MouseSample(0.5f, 0.5f, true, 1));
        mouse.Process(new MouseSample(1, 0.5f, true, 2));
        mouse.Process(new MouseSample(1, 1, false, 3));
        mouse.Release();

        Assert.Equal(["mouse Down 500 250", "mouse Drag 1000 250", "mouse Up 1000 500"], _recorder.Log);
    }

    [Fact]
    public void Side_button_clicks_while_hovering()
    {
        Process(Hover with { SideButton = true }, Hover);

        Assert.Equal(["enter", "Down Secondary", "Up Secondary", "Hover None"], _recorder.Log);
    }

    [Fact]
    public void Side_button_does_not_interrupt_a_stroke()
    {
        Process(Touch, Touch with { SideButton = true }, Touch);

        Assert.Equal(["enter", "Down Primary", "Drag Primary", "Drag Primary"], _recorder.Log);
    }

    [Fact]
    public void Side_button_can_be_ignored()
    {
        _input.SideButton = PenButton.None;

        Process(Hover with { SideButton = true });

        Assert.Equal(["enter", "Hover None"], _recorder.Log);
    }

    [Fact]
    public void Position_follows_the_target_area()
    {
        Process(Hover with { X = 0, Y = 1 });
        _area = new DesktopArea(-2000, 100, 200, 100);
        Process(Hover with { X = 0.5f, Y = 0.25f }, Hover with { X = 2, Y = -1 });

        Assert.Equal([(0, 500), (-1900, 125), (-1800, 100)], _recorder.Events.Select(e => (e.X, e.Y)));
    }

    [Fact]
    public void Pressure_goes_through_the_curve()
    {
        _input.Curve = new PressureCurve(0, 1, 2);

        Process(Touch);

        Assert.Equal(0.25, _recorder.Events[0].Pressure, 6);
    }

    [Theory]
    [InlineData(0, 0, 0, 0)] // upright
    [InlineData(30, 0, 0, 30)] // tip points up: leans towards the user
    [InlineData(30, 90, -30, 0)] // tip points right: leans left
    [InlineData(30, -90, 30, 0)]
    [InlineData(30, 180, 0, -30)]
    public void Tilt_is_split_into_axes(float tilt, float orientation, double x, double y)
    {
        Process(Hover with { Tilt = float.DegreesToRadians(tilt), Orientation = float.DegreesToRadians(orientation) });

        Assert.Equal(x, _recorder.Events[0].TiltX, 3);
        Assert.Equal(y, _recorder.Events[0].TiltY, 3);
    }

    [Theory]
    [InlineData(0.1, 0)]
    [InlineData(0.2, 0)]
    [InlineData(0.5, 0.5)]
    [InlineData(0.8, 1)]
    [InlineData(1, 1)]
    public void Curve_clamps_to_its_range(double raw, double expected) =>
        Assert.Equal(expected, new PressureCurve(0.2, 0.8, 1).Apply(raw), 6);

    private void Process(params PenSample[] samples)
    {
        foreach (var sample in samples)
        {
            _input.Process(sample);
        }
    }

    private sealed class Recorder : IInputInjector
    {
        public List<string> Log { get; } = [];

        public List<PenEvent> Events { get; } = [];

        public void SetProximity(bool inRange) => Log.Add(inRange ? "enter" : "leave");

        public void Inject(in PenEvent penEvent)
        {
            Log.Add($"{penEvent.Phase} {penEvent.Button}");
            Events.Add(penEvent);
        }

        public void InjectMouse(PenPhase phase, double x, double y) => Log.Add($"mouse {phase} {x} {y}");
    }
}
