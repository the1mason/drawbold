// SPDX-License-Identifier: GPL-3.0-or-later

using System.Reflection;
using System.Runtime.InteropServices;

namespace Drawbold.Core.Transport.Usb;

/// <summary>The libusb functions in use; see libusb.h.</summary>
internal static unsafe partial class LibUsb
{
    public const int ErrorNoDevice = -4;
    public const int ErrorTimeout = -7;

    private const string Library = "libusb-1.0";

    static LibUsb() => NativeLibrary.SetDllImportResolver(typeof(LibUsb).Assembly, Resolve);

    public static string Describe(int error) => Marshal.PtrToStringUTF8(libusb_strerror(error)) ?? "USB error " + error;

    /// <summary>Throws if <paramref name="result"/> is an error code.</summary>
    public static int Check(int result, string action) =>
        result >= 0 ? result : throw new IOException($"{action}: {Describe(result)}");

    // The app bundle carries its own copy; development tools use Homebrew's.
    private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name != Library)
        {
            return 0;
        }

        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "libusb-1.0.0.dylib"),
            "/opt/homebrew/lib/libusb-1.0.0.dylib",
            "/usr/local/lib/libusb-1.0.0.dylib",
        ];
        foreach (var candidate in candidates)
        {
            if (NativeLibrary.TryLoad(candidate, out var handle))
            {
                return handle;
            }
        }

        return NativeLibrary.TryLoad(Library, assembly, path, out var system) ? system : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DeviceDescriptor
    {
        public byte Length;
        public byte DescriptorType;
        public ushort Usb;
        public byte DeviceClass;
        public byte DeviceSubClass;
        public byte DeviceProtocol;
        public byte MaxPacketSize0;
        public ushort Vendor;
        public ushort Product;
        public ushort Device;
        public byte ManufacturerIndex;
        public byte ProductIndex;
        public byte SerialIndex;
        public byte ConfigurationCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ConfigDescriptor
    {
        public byte Length;
        public byte DescriptorType;
        public ushort TotalLength;
        public byte InterfaceCount;
        public byte ConfigurationValue;
        public byte ConfigurationIndex;
        public byte Attributes;
        public byte MaxPower;
        public Interface* Interfaces;
        public byte* Extra;
        public int ExtraLength;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Interface
    {
        public InterfaceDescriptor* AlternateSettings;
        public int AlternateSettingCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct InterfaceDescriptor
    {
        public byte Length;
        public byte DescriptorType;
        public byte Number;
        public byte AlternateSetting;
        public byte EndpointCount;
        public byte Class;
        public byte SubClass;
        public byte Protocol;
        public byte NameIndex;
        public EndpointDescriptor* Endpoints;
        public byte* Extra;
        public int ExtraLength;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EndpointDescriptor
    {
        public byte Length;
        public byte DescriptorType;
        public byte Address;
        public byte Attributes;
        public ushort MaxPacketSize;
        public byte Interval;
        public byte Refresh;
        public byte SynchAddress;
        public byte* Extra;
        public int ExtraLength;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Transfer
    {
        public nint Device;
        public byte Flags;
        public byte Endpoint;
        public byte Type;
        public uint Timeout;
        public int Status;
        public int Length;
        public int ActualLength;
        public delegate* unmanaged<Transfer*, void> Callback;
        public nint UserData;
        public byte* Buffer;
        public int IsoPacketCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TimeValue
    {
        public nint Seconds;
        public int Microseconds;
    }

    [LibraryImport(Library)]
    public static partial int libusb_init(out nint context);

    [LibraryImport(Library)]
    private static partial nint libusb_strerror(int error);

    [LibraryImport(Library)]
    public static partial nint libusb_get_device_list(nint context, out nint* list);

    [LibraryImport(Library)]
    public static partial void libusb_free_device_list(nint* list, int unreference);

    [LibraryImport(Library)]
    public static partial nint libusb_ref_device(nint device);

    [LibraryImport(Library)]
    public static partial void libusb_unref_device(nint device);

    [LibraryImport(Library)]
    public static partial int libusb_get_device_speed(nint device);

    [LibraryImport(Library)]
    public static partial int libusb_get_device_descriptor(nint device, out DeviceDescriptor descriptor);

    [LibraryImport(Library)]
    public static partial int libusb_get_active_config_descriptor(nint device, out ConfigDescriptor* config);

    [LibraryImport(Library)]
    public static partial void libusb_free_config_descriptor(ConfigDescriptor* config);

    [LibraryImport(Library)]
    public static partial int libusb_open(nint device, out nint handle);

    [LibraryImport(Library)]
    public static partial void libusb_close(nint handle);

    [LibraryImport(Library)]
    public static partial int libusb_get_string_descriptor_ascii(nint handle, byte index, byte* data, int length);

    [LibraryImport(Library)]
    public static partial int libusb_claim_interface(nint handle, int number);

    [LibraryImport(Library)]
    public static partial int libusb_release_interface(nint handle, int number);

    [LibraryImport(Library)]
    public static partial int libusb_control_transfer(
        nint handle, byte requestType, byte request, ushort value, ushort index, byte* data, ushort length, uint timeout);

    [LibraryImport(Library)]
    public static partial int libusb_bulk_transfer(
        nint handle, byte endpoint, byte* data, int length, out int transferred, uint timeout);

    [LibraryImport(Library)]
    public static partial Transfer* libusb_alloc_transfer(int isoPackets);

    [LibraryImport(Library)]
    public static partial void libusb_free_transfer(Transfer* transfer);

    [LibraryImport(Library)]
    public static partial int libusb_submit_transfer(Transfer* transfer);

    [LibraryImport(Library)]
    public static partial int libusb_cancel_transfer(Transfer* transfer);

    [LibraryImport(Library)]
    public static partial int libusb_handle_events_timeout(nint context, in TimeValue timeout);
}
