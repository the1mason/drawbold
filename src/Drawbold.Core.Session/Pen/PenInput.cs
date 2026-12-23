// SPDX-License-Identifier: GPL-3.0-or-later

using Drawbold.Core.Protocol;

namespace Drawbold.Core.Session.Pen;

/// <summary>An area of the desktop in its global coordinates.</summary>
public readonly record struct DesktopArea(double X, double Y, double Width, double Height);

/// <summary>
/// Turns pen samples into pen events: maps them to the desktop, applies the pressure curve and
/// tracks which button is down. Not thread-safe; belongs to the input reader thread.
/// </summary>
public sealed class PenInput(IInputInjector injector, Func<DesktopArea> target)
{
    private bool _inRange;
    private PenButton _held;
    private PenEvent _last;

    public PressureCurve Curve { get; set; } = PressureCurve.Linear;

    /// <summary>What the side button does (FR-14). <see cref="PenButton.None"/> ignores it.</summary>
    public PenButton SideButton { get; set; } = PenButton.Secondary;

    public void Process(in PenSample sample)
    {
        if (!_inRange)
        {
            _inRange = true;
            injector.SetProximity(true);
        }

        var wanted = WantedButton(sample);
        if (_held != PenButton.None && wanted != _held)
        {
            Emit(sample, PenPhase.Up, _held);
            _held = PenButton.None;
        }

        if (wanted == PenButton.None)
        {
            Emit(sample, PenPhase.Hover, PenButton.None);
        }
        else
        {
            Emit(sample, _held == PenButton.None ? PenPhase.Down : PenPhase.Drag, wanted);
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

    private void Emit(in PenSample sample, PenPhase phase, PenButton button)
    {
        var area = target();
        var (tiltX, tiltY) = PenTilt.ToAxes(sample.Tilt, sample.Orientation);
        var pressure = sample.InContact && phase != PenPhase.Up ? Curve.Apply(sample.Pressure) : 0;
        _last = new PenEvent(
            phase,
            button,
            area.X + (Math.Clamp(sample.X, 0, 1) * area.Width),
            area.Y + (Math.Clamp(sample.Y, 0, 1) * area.Height),
            pressure,
            tiltX,
            tiltY);
        injector.Inject(_last);
    }
}
