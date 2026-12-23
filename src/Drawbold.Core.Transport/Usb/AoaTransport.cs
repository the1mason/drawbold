// SPDX-License-Identifier: GPL-3.0-or-later

namespace Drawbold.Core.Transport.Usb;

/// <summary>Reaches the client over Android Open Accessory (D8, D18).</summary>
/// <param name="isApproved">Whether the user chose the device with this ID. Others are never touched.</param>
public sealed class AoaTransport(IUsbBus bus, Func<string, bool> isApproved, TimeProvider time) : ITransport
{
    /// <summary>Must match res/xml/accessory_filter.xml in the client.</summary>
    public static AccessoryIdentity Identity { get; } = new("the1mason", "Drawbold", "Drawbold pen display", "1");

    private const int GoogleVendor = 0x18D1;

    // Android needs a moment to reconnect in accessory mode; asking again meanwhile would restart it.
    private static readonly TimeSpan SwitchTime = TimeSpan.FromSeconds(10);

    private int _switchedConnection = -1;
    private long _switchedAt;

    public DeviceInfo? FindDevice()
    {
        var devices = bus.GetDevices();
        var accessory = devices.FirstOrDefault(d => IsAccessory(d) && d.Serial is { } id && isApproved(id));
        if (accessory is not null)
        {
            return Describe(accessory, DeviceState.Ready);
        }

        var candidates = devices.Where(d => d is { IsAndroid: true, Serial: not null } || IsAccessory(d)).ToList();
        if (candidates.Find(d => d.Serial is { } id && isApproved(id)) is { } approved)
        {
            Switch(approved);
            return Describe(approved, DeviceState.NotReady, "Connecting to the tablet");
        }

        return candidates.Find(d => d.Serial is not null) is { } unknown
            ? Describe(unknown, DeviceState.NeedsApproval)
            : null;
    }

    public Stream Open(DeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);
        var accessory = bus.GetDevices().FirstOrDefault(d => IsAccessory(d) && d.Serial == device.Id)
            ?? throw new IOException("The tablet was disconnected");
        return bus.OpenAccessory(accessory);
    }

    // 0x2D00 is an accessory, 0x2D01 an accessory with USB debugging on.
    private static bool IsAccessory(UsbDevice device) => device is { Vendor: GoogleVendor, Product: 0x2D00 or 0x2D01 };

    private static DeviceInfo Describe(UsbDevice device, DeviceState state, string detail = "") =>
        new(device.Serial!, device.Name, state, detail, device.MegabitsPerSecond);

    private void Switch(UsbDevice device)
    {
        if (device.Connection == _switchedConnection && time.GetElapsedTime(_switchedAt) < SwitchTime)
        {
            return;
        }

        _switchedConnection = device.Connection;
        _switchedAt = time.GetTimestamp();
        bus.SwitchToAccessory(device, Identity);
    }
}
