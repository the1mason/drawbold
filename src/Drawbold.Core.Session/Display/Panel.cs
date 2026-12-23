// SPDX-License-Identifier: GPL-3.0-or-later

namespace Drawbold.Core.Session.Display;

/// <summary>The tablet's screen, in its own pixels.</summary>
public readonly record struct Panel(int Width, int Height, int RefreshRate);

/// <summary>A "looks like" size of the virtual display, in points. macOS renders it with 2×2 pixels per point.</summary>
public readonly record struct DisplayMode(int Width, int Height)
{
    /// <summary>
    /// The sizes offered for a panel, from the largest text to the smallest. Only the second one maps
    /// every rendered pixel to one pixel of the panel; the others are scaled.
    /// </summary>
    public static IReadOnlyList<DisplayMode> For(Panel panel)
    {
        return [Scaled(6, 7), Scaled(1, 1), Scaled(6, 5), Scaled(48, 35)];

        DisplayMode Scaled(int numerator, int denominator) => new(
            (int)Math.Round(panel.Width / 2.0 * numerator / denominator),
            (int)Math.Round(panel.Height / 2.0 * numerator / denominator));
    }

    public static DisplayMode NativeFor(Panel panel) => For(panel)[1];
}
