// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;
using static Drawbold.Core.Transport.Usb.LibUsb;

namespace Drawbold.Core.Transport.Usb;

/// <summary>The USB bus through libusb. Lives as long as the process; used by one thread.</summary>
public sealed unsafe class LibUsbBus : IUsbBus
{
    private const uint ControlTimeout = 1000;
    private const byte VendorOut = 0x40;
    private const byte VendorIn = 0xC0;

    private readonly nint _context;

    // By libusb device. Each is referenced while it is here, so that libusb cannot reuse its address
    // for another one. Bus addresses do not work: macOS gives a device the same one after it reconnects.
    private Dictionary<nint, UsbDevice> _known = [];
    private int _connections;

    public LibUsbBus()
    {
        try
        {
            Check(libusb_init(out _context), "Cannot start libusb");
        }
        catch (DllNotFoundException e)
        {
            throw new IOException("libusb was not found", e);
        }

        // Completes the transfers of every open stream. Blocks in the kernel while nothing happens.
        new Thread(HandleEvents) { Name = "Drawbold USB events", IsBackground = true, Priority = ThreadPriority.Highest }
            .Start();
    }

    public IReadOnlyList<UsbDevice> GetDevices()
    {
        var devices = new Dictionary<nint, UsbDevice>();
        var count = Check((int)libusb_get_device_list(_context, out var list), "Cannot list USB devices");
        for (var i = 0; i < count; i++)
        {
            var device = libusb_ref_device(list[i]);

            // Reading names needs the device opened, so do it once per connection. A device that could
            // not be read is tried again on the next poll.
            devices[device] = _known.TryGetValue(device, out var known) && (known.Serial is not null || !known.IsAndroid)
                ? known
                : Read(known?.Connection ?? ++_connections, device);
        }

        libusb_free_device_list(list, 1);
        foreach (var device in _known.Keys)
        {
            libusb_unref_device(device);
        }

        _known = devices;
        return [.. devices.Values];
    }

    public void SwitchToAccessory(UsbDevice device, AccessoryIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(identity);
        var handle = Open(device);
        try
        {
            var version = stackalloc byte[2];
            var read = libusb_control_transfer(handle, VendorIn, 51, 0, 0, version, 2, ControlTimeout);
            if (read != 2 || (version[0] | (version[1] << 8)) < 1)
            {
                throw new IOException("This device does not support accessory mode");
            }

            string[] strings = [identity.Manufacturer, identity.Model, identity.Description, identity.Version];
            for (var i = 0; i < strings.Length; i++)
            {
                fixed (byte* text = Encoding.UTF8.GetBytes(strings[i] + '\0'))
                {
                    var length = (ushort)(Encoding.UTF8.GetByteCount(strings[i]) + 1);
                    Check(
                        libusb_control_transfer(handle, VendorOut, 52, 0, (ushort)i, text, length, ControlTimeout),
                        "Cannot switch the tablet to accessory mode");
                }
            }

            Check(
                libusb_control_transfer(handle, VendorOut, 53, 0, 0, null, 0, ControlTimeout),
                "Cannot switch the tablet to accessory mode");
        }
        finally
        {
            libusb_close(handle);
        }
    }

    public Stream OpenAccessory(UsbDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);

        // The accessory is always interface 0: one bulk endpoint in, one out.
        var (input, output) = FindEndpoints(Find(device));
        var handle = Open(device);
        var claimed = libusb_claim_interface(handle, 0);
        if (claimed < 0)
        {
            libusb_close(handle);
            throw new IOException("Another app is using the tablet: " + Describe(claimed));
        }

        return new UsbStream(handle, input, output);
    }

    private static UsbDevice Read(int connection, nint device)
    {
        libusb_get_device_descriptor(device, out var descriptor);
        var isAndroid = IsAndroid(device);
        string? serial = null;
        string? name = null;

        // Leave everything that is not an Android device alone.
        if ((isAndroid || descriptor.Vendor == 0x18D1) && libusb_open(device, out var handle) == 0)
        {
            serial = ReadString(handle, descriptor.SerialIndex);
            name = ReadString(handle, descriptor.ProductIndex);
            libusb_close(handle);
        }

        return new UsbDevice(
            connection, descriptor.Vendor, descriptor.Product, serial, name ?? "Android device", isAndroid, Speed(device));
    }

    private static string? ReadString(nint handle, byte index)
    {
        if (index == 0)
        {
            return null;
        }

        var buffer = stackalloc byte[256];
        var length = libusb_get_string_descriptor_ascii(handle, index, buffer, 256);
        return length > 0 ? Encoding.ASCII.GetString(buffer, length) : null;
    }

    private static bool IsAndroid(nint device)
    {
        if (libusb_get_active_config_descriptor(device, out var config) != 0)
        {
            return false;
        }

        var found = false;
        for (var i = 0; i < config->InterfaceCount && !found; i++)
        {
            var setting = config->Interfaces[i].AlternateSettings;

            // File transfer (MTP or PTP), or adb.
            found = setting->Class == 6 || (setting->Class == 0xFF && setting->SubClass == 0x42);
        }

        libusb_free_config_descriptor(config);
        return found;
    }

    private static int Speed(nint device) => libusb_get_device_speed(device) switch
    {
        2 => 12,
        3 => 480,
        4 => 5000,
        5 => 10000,
        6 => 20000,
        _ => 0,
    };

    private static (byte Input, byte Output) FindEndpoints(nint device)
    {
        Check(libusb_get_active_config_descriptor(device, out var config), "Cannot read the tablet's description");
        byte input = 0;
        byte output = 0;
        var setting = config->Interfaces[0].AlternateSettings;
        for (var i = 0; i < setting->EndpointCount; i++)
        {
            var endpoint = setting->Endpoints[i].Address;
            (input, output) = (endpoint & 0x80) != 0 ? (endpoint, output) : (input, endpoint);
        }

        libusb_free_config_descriptor(config);
        return input != 0 && output != 0 ? (input, output) : throw new IOException("The tablet has no accessory pipes");
    }

    private nint Find(UsbDevice wanted)
    {
        foreach (var (device, known) in _known)
        {
            if (known.Connection == wanted.Connection)
            {
                return device;
            }
        }

        throw new IOException("The tablet was disconnected");
    }

    private nint Open(UsbDevice device)
    {
        Check(libusb_open(Find(device), out var handle), "Cannot open the tablet");
        return handle;
    }

    private void HandleEvents()
    {
        var timeout = new TimeValue { Seconds = 60 };
        while (true)
        {
            var result = libusb_handle_events_timeout(_context, timeout);
            if (result < 0)
            {
                Console.Error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"USB events: {Describe(result)}"));
                Thread.Sleep(100);
            }
        }
    }
}
