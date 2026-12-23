// SPDX-License-Identifier: GPL-3.0-or-later

namespace Drawbold.Core.Session.Pen;

/// <summary>Maps raw pressure to the pressure that apps see (FR-15).</summary>
public sealed record PressureCurve
{
    public static PressureCurve Linear { get; } = new(0, 1, 1);

    /// <param name="threshold">Raw pressure that gives 0.</param>
    /// <param name="saturation">Raw pressure that gives 1.</param>
    /// <param name="gamma">Below 1 is softer, above 1 is firmer.</param>
    public PressureCurve(double threshold, double saturation, double gamma)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(threshold);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(saturation, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(saturation, threshold);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(gamma);
        (Threshold, Saturation, Gamma) = (threshold, saturation, gamma);
    }

    public double Threshold { get; }

    public double Saturation { get; }

    public double Gamma { get; }

    public double Apply(double pressure) =>
        Math.Pow(Math.Clamp((pressure - Threshold) / (Saturation - Threshold), 0, 1), Gamma);
}
