// SPDX-License-Identifier: GPL-3.0-or-later

namespace Drawbold.Core.Protocol;

/// <summary>Estimates how far the client's clock is ahead of the host's (docs/protocol.md §5).</summary>
public sealed class ClockSync
{
    private readonly (long RoundTrip, long Offset)[] _exchanges = new (long, long)[8];
    private int _count;

    public bool IsSynced => _count > 0;

    /// <summary>Client time minus host time in nanoseconds, from the exchange with the shortest round trip.</summary>
    public long Offset => _exchanges.AsSpan(0, Math.Min(_count, _exchanges.Length)).ToArray().Min().Offset;

    public void Add(long hostSent, long client, long hostReceived)
    {
        var roundTrip = hostReceived - hostSent;
        _exchanges[_count++ % _exchanges.Length] = (roundTrip, client - hostSent - (roundTrip / 2));
    }
}
