// SPDX-License-Identifier: GPL-3.0-or-later

namespace Drawbold.Core.Session.Sessions;

/// <summary>Percentiles over the most recent measurements. Thread-safe.</summary>
public sealed class LatencyStats
{
    private readonly long[] _nanoseconds = new long[8192];
    private readonly Lock _lock = new();

    public long Count { get; private set; }

    public void Add(long nanoseconds)
    {
        lock (_lock)
        {
            _nanoseconds[Count++ % _nanoseconds.Length] = nanoseconds;
        }
    }

    public override string ToString()
    {
        long count;
        long[] sorted;
        lock (_lock)
        {
            count = Count;
            sorted = _nanoseconds[..(int)Math.Min(count, _nanoseconds.Length)];
        }

        if (count == 0)
        {
            return "no measurements";
        }

        Array.Sort(sorted);
        return FormattableString.Invariant(
            $"p50 {At(0.5):0.000} ms, p95 {At(0.95):0.000} ms, max {At(1):0.000} ms ({count} measurements)");

        double At(double fraction) => sorted[(int)((sorted.Length - 1) * fraction)] / 1e6;
    }
}
