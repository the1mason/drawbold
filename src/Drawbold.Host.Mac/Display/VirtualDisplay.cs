// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using CoreGraphics;
using Drawbold.Core.Session.Display;
using Drawbold.Core.Session.Pen;
using ObjCRuntime;

namespace Drawbold.Host.Mac.Display;

/// <summary>
/// An extended display made with the private CGVirtualDisplay classes (D5), which are used only in
/// this file. macOS removes the display when the object is released or the app ends.
/// </summary>
internal sealed partial class VirtualDisplay : IVirtualDisplay
{
    // macOS remembers the arrangement of the display by these.
    private const uint VendorId = 0x4442;
    private const uint ProductId = 1;
    private const uint SerialNumber = 1;

    private const double PanelPixelsPerMillimeter = 266 / 25.4;
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(5);

    private nint _display;

    public VirtualDisplay(Panel panel, DisplayMode mode)
    {
        _display = Create(panel);
        Id = SendUInt(_display, Selector.GetHandle("displayID"));
        try
        {
            // The first mode becomes the current one, unless macOS remembers another for this display.
            Apply(panel, [mode]);
            WaitUntilActive();
            Apply(panel, DisplayMode.For(panel));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public uint Id { get; }

    public DesktopArea Area
    {
        get
        {
            var bounds = CGDisplay.GetBounds((int)Id);
            return new DesktopArea(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }
    }

    public double RefreshRate
    {
        get
        {
            var mode = CGDisplayCopyDisplayMode(Id);
            var rate = CGDisplayModeGetRefreshRate(mode);
            CGDisplayModeRelease(mode);
            return rate;
        }
    }

    public void SetMode(DisplayMode mode)
    {
        var current = CGDisplayCopyDisplayMode(Id);
        var isCurrent = Matches(current, mode);
        CGDisplayModeRelease(current);
        if (isCurrent)
        {
            return;
        }

        // Without this option macOS leaves out the HiDPI modes. The key's name is not its value.
        using var key = Dlfcn.GetStringConstant(NativeLibrary.Load(CoreGraphicsLibrary), "kCGDisplayShowDuplicateLowResolutionModes")!;
        using var options = NSDictionary.FromObjectAndKey(NSNumber.FromBoolean(true), key);
        var modes = CGDisplayCopyAllDisplayModes(Id, options.Handle);
        if (modes == 0)
        {
            return;
        }

        for (nint i = 0; i < CFArrayGetCount(modes); i++)
        {
            var candidate = CFArrayGetValueAtIndex(modes, i);
            if (Matches(candidate, mode))
            {
                _ = CGDisplaySetDisplayMode(Id, candidate, 0);
                break;
            }
        }

        CFRelease(modes);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _display, 0) is not 0 and var display)
        {
            Release(display);
        }
    }

    // CoreGraphics accepts a null mode, whose sizes are 0.
    private static bool Matches(nint candidate, DisplayMode mode) =>
        CGDisplayModeGetWidth(candidate) == (nuint)mode.Width
        && CGDisplayModeGetHeight(candidate) == (nuint)mode.Height
        && CGDisplayModeGetPixelWidth(candidate) == (nuint)mode.Width * 2;

    private static nint Create(Panel panel)
    {
        var descriptor = New("CGVirtualDisplayDescriptor");
        try
        {
            using var name = new NSString("Drawbold");
            var largest = DisplayMode.For(panel)[^1];
            SendPointer(descriptor, Selector.GetHandle("setName:"), name.Handle);
            SendPointer(descriptor, Selector.GetHandle("setQueue:"), CoreFoundation.DispatchQueue.MainQueue.Handle);
            SendUInt(descriptor, Selector.GetHandle("setVendorID:"), VendorId);
            SendUInt(descriptor, Selector.GetHandle("setProductID:"), ProductId);
            SendUInt(descriptor, Selector.GetHandle("setSerialNum:"), SerialNumber);

            // HiDPI modes exist only up to half of this size.
            SendUInt(descriptor, Selector.GetHandle("setMaxPixelsWide:"), (uint)largest.Width * 2);
            SendUInt(descriptor, Selector.GetHandle("setMaxPixelsHigh:"), (uint)largest.Height * 2);
            SendSize(
                descriptor,
                Selector.GetHandle("setSizeInMillimeters:"),
                new Pair(panel.Width / PanelPixelsPerMillimeter, panel.Height / PanelPixelsPerMillimeter));

            // sRGB (FR-9).
            SendPoint(descriptor, Selector.GetHandle("setRedPrimary:"), new Pair(0.64, 0.33));
            SendPoint(descriptor, Selector.GetHandle("setGreenPrimary:"), new Pair(0.30, 0.60));
            SendPoint(descriptor, Selector.GetHandle("setBluePrimary:"), new Pair(0.15, 0.06));
            SendPoint(descriptor, Selector.GetHandle("setWhitePoint:"), new Pair(0.3127, 0.3290));

            var display = SendPointer(Alloc("CGVirtualDisplay"), Selector.GetHandle("initWithDescriptor:"), descriptor);
            return display != 0 ? display : throw new DisplayException("macOS did not create the virtual display");
        }
        finally
        {
            Release(descriptor);
        }
    }

    private void Apply(Panel panel, IEnumerable<DisplayMode> modes)
    {
        var settings = New("CGVirtualDisplaySettings");
        using var list = new NSMutableArray();
        foreach (var mode in modes)
        {
            var native = InitMode(
                Alloc("CGVirtualDisplayMode"),
                Selector.GetHandle("initWithWidth:height:refreshRate:"),
                (uint)mode.Width,
                (uint)mode.Height,
                panel.RefreshRate);
            list.Add(Runtime.GetNSObject(native)!);
            Release(native);
        }

        SendUInt(settings, Selector.GetHandle("setHiDPI:"), 1);
        SendPointer(settings, Selector.GetHandle("setModes:"), list.Handle);
        var applied = SendBool(_display, Selector.GetHandle("applySettings:"), settings);
        Release(settings);
        if (applied == 0)
        {
            throw new DisplayException("macOS refused the size of the virtual display");
        }
    }

    private void WaitUntilActive()
    {
        if (!SpinWait.SpinUntil(() => CGDisplayIsActive(Id) != 0, StartTimeout))
        {
            throw new DisplayException("The virtual display did not start");
        }
    }

    private static nint Alloc(string className)
    {
        var type = Class.GetHandle(className);
        return type != default(NativeHandle)
            ? Send(type, Selector.GetHandle("alloc"))
            : throw new DisplayException("This version of macOS has no virtual displays");
    }

    private static nint New(string className) => Send(Alloc(className), Selector.GetHandle("init"));

    private static void Release(nint instance) => Send(instance, Selector.GetHandle("release"));

    // CGSize or CGPoint.
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Pair(double X, double Y);

    private const string ObjC = "/usr/lib/libobjc.dylib";
    private const string CoreGraphicsLibrary = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CoreFoundationLibrary = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint receiver, nint selector);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial uint SendUInt(nint receiver, nint selector);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendUInt(nint receiver, nint selector, uint value);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial nint SendPointer(nint receiver, nint selector, nint value);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial byte SendBool(nint receiver, nint selector, nint value);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendSize(nint receiver, nint selector, Pair value);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendPoint(nint receiver, nint selector, Pair value);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial nint InitMode(nint receiver, nint selector, uint width, uint height, double refreshRate);

    [LibraryImport(CoreGraphicsLibrary)]
    private static partial int CGDisplayIsActive(uint display);

    [LibraryImport(CoreGraphicsLibrary)]
    private static partial nint CGDisplayCopyDisplayMode(uint display);

    [LibraryImport(CoreGraphicsLibrary)]
    private static partial nint CGDisplayCopyAllDisplayModes(uint display, nint options);

    [LibraryImport(CoreGraphicsLibrary)]
    private static partial int CGDisplaySetDisplayMode(uint display, nint mode, nint options);

    [LibraryImport(CoreGraphicsLibrary)]
    private static partial void CGDisplayModeRelease(nint mode);

    [LibraryImport(CoreGraphicsLibrary)]
    private static partial nuint CGDisplayModeGetWidth(nint mode);

    [LibraryImport(CoreGraphicsLibrary)]
    private static partial nuint CGDisplayModeGetHeight(nint mode);

    [LibraryImport(CoreGraphicsLibrary)]
    private static partial nuint CGDisplayModeGetPixelWidth(nint mode);

    [LibraryImport(CoreGraphicsLibrary)]
    private static partial double CGDisplayModeGetRefreshRate(nint mode);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial nint CFArrayGetCount(nint array);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial nint CFArrayGetValueAtIndex(nint array, nint index);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial void CFRelease(nint reference);
}
