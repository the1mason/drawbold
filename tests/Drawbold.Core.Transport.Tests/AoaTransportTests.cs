// SPDX-License-Identifier: GPL-3.0-or-later

using Drawbold.Core.Transport.Usb;

namespace Drawbold.Core.Transport.Tests;

public class AoaTransportTests
{
    private static readonly UsbDevice Tablet = new(1, 0x04E8, 0x6860, "R52", "SAMSUNG_Android", true, 5000);
    private static readonly UsbDevice Accessory = Tablet with { Connection = 2, Vendor = 0x18D1, Product = 0x2D01 };
    private static readonly UsbDevice Disk = new(3, 0x04E8, 0x61F5, null, "Disk", false, 5000);

    private readonly FakeBus _bus = new();
    private readonly FakeTime _time = new();
    private readonly HashSet<string> _approved = ["R52"];
    private readonly AoaTransport _transport;

    public AoaTransportTests() => _transport = new AoaTransport(_bus, _approved.Contains, _time);

    [Fact]
    public void Nothing_connected() => Assert.Null(_transport.FindDevice());

    [Fact]
    public void Other_devices_are_ignored()
    {
        _bus.Devices = [Disk];

        Assert.Null(_transport.FindDevice());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Unapproved_device_is_offered_and_left_alone(bool inAccessoryMode)
    {
        _approved.Clear();
        _bus.Devices = [Disk, inAccessoryMode ? Accessory : Tablet];

        Assert.Equal(DeviceState.NeedsApproval, _transport.FindDevice()?.State);
        Assert.Empty(_bus.Switched);
    }

    [Fact]
    public void Approved_device_is_switched_once_and_then_used()
    {
        _bus.Devices = [Tablet];
        Assert.Equal(DeviceState.NotReady, _transport.FindDevice()?.State);
        _transport.FindDevice();
        Assert.Equal([1], _bus.Switched);

        _bus.Devices = [Accessory];
        var device = _transport.FindDevice()!;

        Assert.Equal(DeviceState.Ready, device.State);
        Assert.False(device.IsSlow);
        _transport.Open(device);
        Assert.Equal(2, _bus.Opened);
    }

    [Fact]
    public void Switching_is_repeated_after_a_while_or_a_new_connection()
    {
        _bus.Devices = [Tablet];
        _transport.FindDevice();
        _time.Now += TimeSpan.FromSeconds(11).Ticks;
        _transport.FindDevice();
        _bus.Devices = [Tablet with { Connection = 9 }];
        _transport.FindDevice();

        Assert.Equal([1, 1, 9], _bus.Switched);
    }

    [Fact]
    public void Approved_tablet_wins_over_a_phone()
    {
        _bus.Devices = [Tablet with { Connection = 7, Serial = "phone" }, Accessory];

        Assert.Equal("R52", _transport.FindDevice()?.Id);
    }

    [Fact]
    public void Device_that_vanished_cannot_be_opened()
    {
        _bus.Devices = [Accessory];
        var device = _transport.FindDevice()!;
        _bus.Devices = [];

        Assert.Throws<IOException>(() => _transport.Open(device));
    }

    private sealed class FakeTime : TimeProvider
    {
        public long Now { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now;
    }

    private sealed class FakeBus : IUsbBus
    {
        public IReadOnlyList<UsbDevice> Devices { get; set; } = [];

        public List<int> Switched { get; } = [];

        public int Opened { get; private set; }

        public IReadOnlyList<UsbDevice> GetDevices() => Devices;

        public Stream OpenAccessory(UsbDevice device)
        {
            Opened = device.Connection;
            return Stream.Null;
        }

        public void SwitchToAccessory(UsbDevice device, AccessoryIdentity identity) => Switched.Add(device.Connection);
    }
}
