// SPDX-License-Identifier: GPL-3.0-or-later

namespace Drawbold.Core.Transport;

public enum DeviceState
{
    Ready,

    /// <summary>The user has not chosen this device yet, so it must be left alone.</summary>
    NeedsApproval,

    /// <summary>Something is under way or wrong; <see cref="DeviceInfo.Detail"/> says what.</summary>
    NotReady,
}

/// <param name="Id">Identifies the device across connections.</param>
/// <param name="Name">What to call it in the menu.</param>
/// <param name="Detail">For the user, when the device is not ready.</param>
/// <param name="MegabitsPerSecond">The negotiated link speed.</param>
public sealed record DeviceInfo(
    string Id, string Name, DeviceState State, string Detail = "", int MegabitsPerSecond = 0)
{
    /// <summary>A 5 Gb/s link needs a USB 3 cable; slower links cannot carry the picture well (FR-22).</summary>
    public bool IsSlow => MegabitsPerSecond is > 0 and < 5000;
}

/// <summary>
/// A way to reach the client. Calls block: the input path runs on its own thread, without the
/// thread pool in between. Failures are reported as <see cref="IOException"/>.
/// </summary>
public interface ITransport
{
    /// <returns>The connected tablet, or null if there is none.</returns>
    DeviceInfo? FindDevice();

    /// <summary>
    /// Opens the two-way connection to a <see cref="DeviceState.Ready"/> device. One thread may read
    /// while another writes. It may still hold bytes from an earlier session.
    /// </summary>
    Stream Open(DeviceInfo device);
}
