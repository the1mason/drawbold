// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using Drawbold.Core.Session.Pen;
using Drawbold.Host.Mac.Input;

namespace Drawbold.Host.Mac.Tests;

/// <summary>Reads back the events the injector builds; nothing is posted to the system. macOS only.</summary>
public partial class CGEventPenInjectorTests
{
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

    private readonly List<Posted> _posted = [];
    private readonly CGEventPenInjector _injector;

    public CGEventPenInjectorTests() => _injector = new CGEventPenInjector(e => _posted.Add(new Posted(
        CGEventGetType(e),
        CGEventGetLocation(e),
        Enumerable.Range(0, 39).Select(f => CGEventGetIntegerValueField(e, (uint)f)).ToArray(),
        Enumerable.Range(0, 39).Select(f => CGEventGetDoubleValueField(e, (uint)f)).ToArray())));

    [Fact]
    public void Drag_carries_position_pressure_and_tilt()
    {
        _injector.Inject(new PenEvent(PenPhase.Drag, PenButton.Primary, -120.5, 340.25, 0.75, 30, 15));

        var e = Assert.Single(_posted);
        Assert.Equal(6u, e.Type); // kCGEventLeftMouseDragged
        Assert.Equal(1, e.Integers[7]); // subtype: tablet point
        Assert.Equal(-120.5, e.Location.X, 2);
        Assert.Equal(340.25, e.Location.Y, 2);
        Assert.Equal(0.75, e.Doubles[19], 3);
        Assert.Equal(0.5, e.Doubles[20], 3);
        Assert.Equal(-0.25, e.Doubles[21], 3);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Proximity_describes_a_pen(bool inRange, long enter)
    {
        _injector.SetProximity(inRange);

        var e = Assert.Single(_posted);
        Assert.Equal(24u, e.Type);
        Assert.Equal(enter, e.Integers[38]);
        Assert.Equal(1, e.Integers[37]); // pen
        Assert.Equal(0x5C7, e.Integers[36]); // capabilities
    }

    [Fact]
    public void Point_and_proximity_share_the_device_id()
    {
        _injector.SetProximity(true);
        _injector.Inject(new PenEvent(PenPhase.Hover, PenButton.None, 0, 0, 0, 0, 0));

        Assert.NotEqual(0, _posted[0].Integers[31]);
        Assert.Equal(_posted[0].Integers[31], _posted[1].Integers[24]);
    }

    [Fact]
    public void Quick_taps_in_one_place_count_as_a_double_click()
    {
        Tap(10);
        Tap(11);
        Tap(200);

        Assert.Equal([1, 1, 2, 2, 1, 1], _posted.Select(e => e.Integers[1]));
    }

    private void Tap(double x)
    {
        _injector.Inject(new PenEvent(PenPhase.Down, PenButton.Primary, x, 10, 0.5, 0, 0));
        _injector.Inject(new PenEvent(PenPhase.Up, PenButton.Primary, x, 10, 0, 0, 0));
    }

    private sealed record Posted(uint Type, Point Location, long[] Integers, double[] Doubles);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Point(double X, double Y);

    [LibraryImport(CoreGraphics)]
    private static partial uint CGEventGetType(nint cgEvent);

    [LibraryImport(CoreGraphics)]
    private static partial Point CGEventGetLocation(nint cgEvent);

    [LibraryImport(CoreGraphics)]
    private static partial long CGEventGetIntegerValueField(nint cgEvent, uint field);

    [LibraryImport(CoreGraphics)]
    private static partial double CGEventGetDoubleValueField(nint cgEvent, uint field);
}
