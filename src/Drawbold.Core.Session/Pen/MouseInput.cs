// SPDX-License-Identifier: GPL-3.0-or-later

using Drawbold.Core.Protocol;

namespace Drawbold.Core.Session.Pen;

/// <summary>Turns finger samples into mouse events (FR-27). Not thread-safe; belongs to the input reader thread.</summary>
public sealed class MouseInput(IInputInjector injector, Func<DesktopArea?> target)
{
    private bool _isDown;
    private (double X, double Y) _last;

    public void Process(in MouseSample sample)
    {
        if (target() is not { } area)
        {
            Release();
            return;
        }

        var phase = (sample.IsDown, _isDown) switch
        {
            (true, false) => PenPhase.Down,
            (true, true) => PenPhase.Drag,
            (false, true) => PenPhase.Up,
            (false, false) => PenPhase.Hover,
        };
        _isDown = sample.IsDown;
        _last = area.At(sample.X, sample.Y);
        injector.InjectMouse(phase, _last.X, _last.Y);
    }

    /// <summary>The connection dropped; no button may stay down.</summary>
    public void Release()
    {
        if (_isDown)
        {
            _isDown = false;
            injector.InjectMouse(PenPhase.Up, _last.X, _last.Y);
        }
    }
}
