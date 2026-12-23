// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;

namespace Drawbold.Core.Session.Sessions;

/// <summary>The host's monotonic clock in nanoseconds. On macOS it is also the clock of screen capture.</summary>
public static class HostClock
{
    public static long Now => (long)(Stopwatch.GetTimestamp() * (1e9 / Stopwatch.Frequency));
}
