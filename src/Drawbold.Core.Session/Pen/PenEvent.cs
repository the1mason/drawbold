// SPDX-License-Identifier: GPL-3.0-or-later

namespace Drawbold.Core.Session.Pen;

public enum PenPhase
{
    /// <summary>The pen moves with no button held.</summary>
    Hover,
    Down,
    Drag,
    Up,
}

public enum PenButton
{
    None,
    Primary,
    Secondary,
    Middle,
}

/// <summary>A pen event ready to inject.</summary>
/// <param name="X">Horizontal position in the desktop's global coordinates.</param>
/// <param name="Y">Vertical position in the desktop's global coordinates, down is positive.</param>
/// <param name="Pressure">0 to 1, after the pressure curve.</param>
/// <param name="TiltX">Degrees, positive when the pen leans to the right.</param>
/// <param name="TiltY">Degrees, positive when the pen leans towards the user.</param>
public readonly record struct PenEvent(
    PenPhase Phase,
    PenButton Button,
    double X,
    double Y,
    double Pressure,
    double TiltX,
    double TiltY);
