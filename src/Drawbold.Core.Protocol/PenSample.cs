// SPDX-License-Identifier: GPL-3.0-or-later

namespace Drawbold.Core.Protocol;

/// <summary>One stylus reading, as the tablet reports it.</summary>
/// <param name="X">Horizontal position as a fraction of the display, 0 (left) to 1 (right).</param>
/// <param name="Y">Vertical position as a fraction of the display, 0 (top) to 1 (bottom).</param>
/// <param name="Pressure">0 to 1.</param>
/// <param name="Tilt">Angle from the panel's normal in radians, 0 (upright) to π/2 (flat).</param>
/// <param name="Orientation">Direction the tip points in radians, 0 is up, positive is clockwise.</param>
/// <param name="InContact">The tip touches the panel; otherwise the pen hovers.</param>
/// <param name="SideButton">The side button is held.</param>
/// <param name="Time">Client time in nanoseconds.</param>
public readonly record struct PenSample(
    float X,
    float Y,
    float Pressure,
    float Tilt,
    float Orientation,
    bool InContact,
    bool SideButton,
    long Time = 0);
