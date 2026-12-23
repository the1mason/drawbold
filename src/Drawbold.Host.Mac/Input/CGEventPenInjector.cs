// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Runtime.InteropServices;
using Drawbold.Core.Session.Pen;

namespace Drawbold.Host.Mac.Input;

/// <summary>Injects pen input as mouse events that carry tablet data (D9). Needs the Accessibility permission.</summary>
/// <remarks>Uses only CoreGraphics functions, no .NET macOS bindings, so that plain .NET tests can compile it.</remarks>
public sealed partial class CGEventPenInjector : IInputInjector
{
    // Any stable values work, but apps match point events to the proximity event by device ID:
    // Qt apps such as Krita drop events from a device that never entered proximity.
    private const long DeviceId = 0x4442;
    private const long PointerId = 1;

    // NSEvent tilt is -1 to 1; Qt reads 1 as 60 degrees.
    private const double FullTiltDegrees = 60;

    private const double DoubleClickDistance = 5;
    private static readonly TimeSpan DoubleClickTime = TimeSpan.FromMilliseconds(500);

    private readonly Action<nint> _post;
    private long _lastDownTime;
    private PenEvent _lastDown;
    private long _clickCount;

    public CGEventPenInjector()
        : this(cgEvent => CGEventPost(HidEventTap, cgEvent))
    {
    }

    /// <param name="post">Receives each event, which is valid only during the call.</param>
    internal CGEventPenInjector(Action<nint> post) => _post = post;

    public void SetProximity(bool inRange)
    {
        var cgEvent = Check(CGEventCreate(0));
        CGEventSetType(cgEvent, EventTabletProximity);
        CGEventSetIntegerValueField(cgEvent, ProximityPointerId, PointerId);
        CGEventSetIntegerValueField(cgEvent, ProximityDeviceId, DeviceId);
        CGEventSetIntegerValueField(cgEvent, ProximitySystemTabletId, 1);
        CGEventSetIntegerValueField(cgEvent, ProximityVendorUniqueId, DeviceId);
        CGEventSetIntegerValueField(cgEvent, ProximityCapabilityMask, Capabilities);
        CGEventSetIntegerValueField(cgEvent, ProximityPointerType, PointerTypePen);
        CGEventSetIntegerValueField(cgEvent, ProximityEnter, inRange ? 1 : 0);
        PostAndRelease(cgEvent);
    }

    public void Inject(in PenEvent penEvent)
    {
        if (penEvent.Phase == PenPhase.Down)
        {
            CountClick(penEvent);
        }

        var (type, button) = MouseEvent(penEvent.Phase, penEvent.Button);
        var cgEvent = Check(CGEventCreateMouseEvent(0, type, new CGPoint(penEvent.X, penEvent.Y), button));
        CGEventSetIntegerValueField(cgEvent, MouseSubtype, SubtypeTabletPoint);
        if (penEvent.Phase != PenPhase.Hover)
        {
            CGEventSetIntegerValueField(cgEvent, MouseClickState, _clickCount);
        }

        CGEventSetDoubleValueField(cgEvent, MousePressure, penEvent.Pressure);
        CGEventSetIntegerValueField(cgEvent, PointDeviceId, DeviceId);
        CGEventSetIntegerValueField(cgEvent, PointButtons, ButtonMask(penEvent));
        CGEventSetDoubleValueField(cgEvent, PointPressure, penEvent.Pressure);
        CGEventSetDoubleValueField(cgEvent, TiltX, Math.Clamp(penEvent.TiltX / FullTiltDegrees, -1, 1));

        // On macOS a positive vertical tilt leans away from the user.
        CGEventSetDoubleValueField(cgEvent, TiltY, Math.Clamp(-penEvent.TiltY / FullTiltDegrees, -1, 1));
        PostAndRelease(cgEvent);
    }

    public void InjectMouse(PenPhase phase, double x, double y)
    {
        var button = phase == PenPhase.Hover ? PenButton.None : PenButton.Primary;
        if (phase == PenPhase.Down)
        {
            CountClick(new PenEvent(phase, button, x, y, 1, 0, 0));
        }

        var (type, number) = MouseEvent(phase, button);
        var cgEvent = Check(CGEventCreateMouseEvent(0, type, new CGPoint(x, y), number));
        if (phase != PenPhase.Hover)
        {
            CGEventSetIntegerValueField(cgEvent, MouseClickState, _clickCount);
        }

        PostAndRelease(cgEvent);
    }

    // macOS does not count clicks for injected events, and without a count nothing sees a double click.
    private void CountClick(in PenEvent down)
    {
        var repeated = _clickCount > 0
            && down.Button == _lastDown.Button
            && Stopwatch.GetElapsedTime(_lastDownTime) < DoubleClickTime
            && Math.Abs(down.X - _lastDown.X) < DoubleClickDistance
            && Math.Abs(down.Y - _lastDown.Y) < DoubleClickDistance;
        _clickCount = repeated ? _clickCount + 1 : 1;
        _lastDownTime = Stopwatch.GetTimestamp();
        _lastDown = down;
    }

    private static (uint Type, uint Button) MouseEvent(PenPhase phase, PenButton button) => (phase, button) switch
    {
        (PenPhase.Hover, _) => (5, 0),
        (PenPhase.Down, PenButton.Primary) => (1, 0),
        (PenPhase.Up, PenButton.Primary) => (2, 0),
        (PenPhase.Drag, PenButton.Primary) => (6, 0),
        (PenPhase.Down, PenButton.Secondary) => (3, 1),
        (PenPhase.Up, PenButton.Secondary) => (4, 1),
        (PenPhase.Drag, PenButton.Secondary) => (7, 1),
        (PenPhase.Down, PenButton.Middle) => (25, 2),
        (PenPhase.Up, PenButton.Middle) => (26, 2),
        (PenPhase.Drag, PenButton.Middle) => (27, 2),
        _ => throw new ArgumentException($"No mouse event for {phase} with button {button}."),
    };

    // Bit 0 is the tip, bit 1 the side button.
    private static long ButtonMask(in PenEvent penEvent) => penEvent switch
    {
        { Phase: PenPhase.Hover or PenPhase.Up } => 0,
        { Button: PenButton.Primary } => 1,
        { Pressure: > 0 } => 3,
        _ => 2,
    };

    private void PostAndRelease(nint cgEvent)
    {
        try
        {
            _post(cgEvent);
        }
        finally
        {
            CFRelease(cgEvent);
        }
    }

    private static nint Check(nint cgEvent) =>
        cgEvent != 0 ? cgEvent : throw new InvalidOperationException("macOS could not create an input event.");

    #region CoreGraphics

    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    private const uint HidEventTap = 0;
    private const uint EventTabletProximity = 24;
    private const long SubtypeTabletPoint = 1;
    private const long PointerTypePen = 1;

    // Device ID, absolute X and Y, buttons, tilt X and Y, pressure (NX_TABLET_CAPABILITY_*).
    private const long Capabilities = 0x0001 | 0x0002 | 0x0004 | 0x0040 | 0x0080 | 0x0100 | 0x0400;

    // CGEventField values.
    private const uint MouseClickState = 1;
    private const uint MousePressure = 2;
    private const uint MouseSubtype = 7;
    private const uint PointButtons = 18;
    private const uint PointPressure = 19;
    private const uint TiltX = 20;
    private const uint TiltY = 21;
    private const uint PointDeviceId = 24;
    private const uint ProximityPointerId = 30;
    private const uint ProximityDeviceId = 31;
    private const uint ProximitySystemTabletId = 32;
    private const uint ProximityVendorUniqueId = 35;
    private const uint ProximityCapabilityMask = 36;
    private const uint ProximityPointerType = 37;
    private const uint ProximityEnter = 38;

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct CGPoint(double X, double Y);

    [LibraryImport(CoreGraphics)]
    private static partial nint CGEventCreate(nint source);

    [LibraryImport(CoreGraphics)]
    private static partial nint CGEventCreateMouseEvent(nint source, uint type, CGPoint position, uint button);

    [LibraryImport(CoreGraphics)]
    private static partial void CGEventSetType(nint cgEvent, uint type);

    [LibraryImport(CoreGraphics)]
    private static partial void CGEventSetIntegerValueField(nint cgEvent, uint field, long value);

    [LibraryImport(CoreGraphics)]
    private static partial void CGEventSetDoubleValueField(nint cgEvent, uint field, double value);

    [LibraryImport(CoreGraphics)]
    private static partial void CGEventPost(uint tap, nint cgEvent);

    [LibraryImport(CoreFoundation)]
    private static partial void CFRelease(nint reference);

    #endregion
}
