// SPDX-License-Identifier: GPL-3.0-or-later

namespace Drawbold.Core.Transport;

/// <param name="Id">Identifies the device to the transport.</param>
/// <param name="Problem">Why the device cannot be used yet, for the user; null if it can.</param>
public sealed record DeviceInfo(string Id, string? Problem = null);

/// <summary>
/// A way to reach the client. Calls block: the input path runs on its own thread, without the
/// thread pool in between. Failures are reported as <see cref="IOException"/>.
/// </summary>
public interface ITransport
{
    /// <returns>The connected tablet, or null if there is none.</returns>
    DeviceInfo? FindDevice();

    /// <summary>Opens the input channel. Fails if the client app is not listening.</summary>
    Stream OpenInput(DeviceInfo device);
}
