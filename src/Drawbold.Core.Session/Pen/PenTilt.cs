// SPDX-License-Identifier: GPL-3.0-or-later

namespace Drawbold.Core.Session.Pen;

internal static class PenTilt
{
    /// <summary>
    /// Converts tilt and orientation to tilt along each axis, in degrees. The orientation is where
    /// the tip points, so the pen's body leans the opposite way.
    /// </summary>
    public static (double X, double Y) ToAxes(double tilt, double orientation)
    {
        var (lean, height) = Math.SinCos(tilt);
        var (right, up) = Math.SinCos(orientation);
        return (
            double.RadiansToDegrees(Math.Atan2(-right * lean, height)),
            double.RadiansToDegrees(Math.Atan2(up * lean, height)));
    }
}
