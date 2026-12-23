// SPDX-License-Identifier: GPL-3.0-or-later

using Drawbold.Core.Protocol;

namespace Drawbold.Core.Session.Pen;

/// <summary>An area of the desktop in its global coordinates.</summary>
public readonly record struct DesktopArea(double X, double Y, double Width, double Height)
{
    /// <summary>The point at a fraction of the width and height.</summary>
    public (double X, double Y) At(double x, double y) =>
        (X + (Math.Clamp(x, 0, 1) * Width), Y + (Math.Clamp(y, 0, 1) * Height));
}

/// <summary>
/// Turns pen samples into pen events: maps them to the desktop, applies the pressure curve and
/// tracks which button is down. Not thread-safe; belongs to the input reader thread.
/// </summary>
/// <param name="target">Where the tablet's picture is, or null while there is none; the pen does nothing then.</param>
public sealed class PenInput(IInputInjector injector, Func<DesktopArea?> target)
{
    private bool _inRange;
    private PenButton _held;
    private PenEvent _last;

    public PressureCurve Curve { get; set; } = PressureCurve.Linear;

    /// <summary>What the side button does (FR-14). <see cref="PenButton.None"/> ignores it.</summary>
    public PenButton SideButton { get; set; } = PenButton.Secondary;

    public void Process(in PenSample sample)
    {
        if (target() is not { } area)
        {
            Leave();
            return;
        }

        if (!_inRange)
        {
            _inRange = true;
            injector.SetProximity(true);
        }

        var wanted = WantedButton(sample);
        if (_held != PenButton.None && wanted != _held)
        {
            Emit(sample, area, PenPhase.Up, _held);
            _held = PenButton.None;
        }

        if (wanted == PenButton.None)
        {
            Emit(sample, area, PenPhase.Hover, PenButton.None);
        }
        else
        {
            Emit(sample, area, _held == PenButton.None ? PenPhase.Down : PenPhase.Drag, wanted);
            _held = wanted;
        }
    }

    /// <summary>
    /// The pen left the tablet's range, or the connection dropped. Releases a held button first, so
    /// that no stroke stays stuck.
    /// </summary>
    public void Leave()
    {
        if (!_inRange)
        {
            return;
        }

        if (_held != PenButton.None)
        {
            injector.Inject(_last with { Phase = PenPhase.Up, Pressure = 0 });
            _held = PenButton.None;
        }

        _inRange = false;
        injector.SetProximity(false);
    }

    private PenButton WantedButton(in PenSample sample)
    {
        // Pressing or releasing the side button does not interrupt a stroke.
        if (sample.InContact && _held != PenButton.None)
        {
            return _held;
        }

        if (sample.SideButton && SideButton != PenButton.None)
        {
            return SideButton;
        }

        return sample.InContact ? PenButton.Primary : PenButton.None;
    }

    private void Emit(in PenSample sample, in DesktopArea area, PenPhase phase, PenButton button)
    {
        var (x, y) = area.At(sample.X, sample.Y);
        var (tiltX, tiltY) = PenTilt.ToAxes(sample.Tilt, sample.Orientation);
        var pressure = sample.InContact && phase != PenPhase.Up ? Curve.Apply(sample.Pressure) : 0;
        _last = new PenEvent(
            phase,
            button,
            x,
            y,
            pressure,
            tiltX,
            tiltY);
        injector.Inject(_last);
    }
}
