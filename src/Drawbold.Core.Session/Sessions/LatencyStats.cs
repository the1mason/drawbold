// SPDX-License-Identifier: GPL-3.0-or-later

namespace Drawbold.Core.Session.Sessions;

/// <summary>Percentiles over the most recent measurements. Not thread-safe.</summary>
public sealed class LatencyStats
{
    private readonly long[] _nanoseconds = new long[8192];

    public long Count { get; private set; }

    public void Add(long nanoseconds) => _nanoseconds[Count++ % _nanoseconds.Length] = nanoseconds;

    public override string ToString()
    {
        if (Count == 0)
        {
            return "no measurements";
        }

        var sorted = _nanoseconds[..(int)Math.Min(Count, _nanoseconds.Length)];
        Array.Sort(sorted);
        return FormattableString.Invariant(
            $"p50 {At(0.5):0.000} ms, p95 {At(0.95):0.000} ms, max {At(1):0.000} ms ({Count} messages)");

        double At(double fraction) => sorted[(int)((sorted.Length - 1) * fraction)] / 1e6;
    }
}
