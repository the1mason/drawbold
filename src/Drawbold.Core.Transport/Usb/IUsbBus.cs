// SPDX-License-Identifier: GPL-3.0-or-later

namespace Drawbold.Core.Transport.Usb;

/// <summary>The USB devices of this computer, as far as finding the tablet needs them.</summary>
public interface IUsbBus
{
    IReadOnlyList<UsbDevice> GetDevices();

    /// <summary>Opens the bulk pipes of a device in accessory mode.</summary>
    Stream OpenAccessory(UsbDevice device);

    /// <summary>Asks the device to come back in accessory mode. It disconnects right after.</summary>
    void SwitchToAccessory(UsbDevice device, AccessoryIdentity identity);
}

/// <param name="Connection">A new number whenever the device reconnects.</param>
/// <param name="Serial">Stays the same in every mode; null if the device could not be read.</param>
/// <param name="IsAndroid">Has a file transfer or debugging interface, as Android devices do.</param>
public sealed record UsbDevice(
    int Connection, int Vendor, int Product, string? Serial, string Name, bool IsAndroid, int MegabitsPerSecond);

/// <summary>What the tablet matches against the client app's accessory filter.</summary>
public sealed record AccessoryIdentity(string Manufacturer, string Model, string Description, string Version);
