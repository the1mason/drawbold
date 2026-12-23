// SPDX-License-Identifier: GPL-3.0-or-later

// Runs the virtual display, the capture and the encoder without a tablet, shows a moving picture on
// the display and prints the figures. Arguments: seconds per display mode (default 5) and a file for
// the HEVC stream (optional).

using System.Globalization;
using CoreGraphics;
using Drawbold.Core.Session.Display;
using Drawbold.Host.Mac.Display;

var seconds = args.Length > 0 ? int.Parse(args[0], CultureInfo.InvariantCulture) : 5;
var file = args.Length > 1 ? File.Create(args[1]) : null;
var panel = new Panel(2800, 1752, 120);

NSApplication.Init();
var app = NSApplication.SharedApplication;
app.ActivationPolicy = NSApplicationActivationPolicy.Accessory;
NSWindow? window = null;
NSTimer? animation = null;

var worker = new Thread(() =>
{
    try
    {
        Measure();
    }
    catch (DisplayException e)
    {
        Console.WriteLine(e.Message);
    }

    file?.Dispose();
    Environment.Exit(0);
});
app.BeginInvokeOnMainThread(worker.Start);
app.Run();

void Measure()
{
    var platform = new MacDisplayPlatform();
    using var display = platform.CreateDisplay(panel, DisplayMode.NativeFor(panel));
    app.InvokeOnMainThread(() => Animate(display));
    var stats = new VideoStats();
    using var pipeline = new VideoPipeline(
        platform, display, panel, 200_000_000, stats, (_, frame) => file?.Write(frame.Data));
    var sender = new Thread(pipeline.Run);
    sender.Start();
    foreach (var mode in DisplayMode.For(panel))
    {
        display.SetMode(mode);
        app.InvokeOnMainThread(() => Animate(display));
        Thread.Sleep(1000);
        _ = stats.Report();
        Thread.Sleep(seconds * 1000);
        Console.WriteLine($"--- {mode.Width}×{mode.Height}: now {display.Area}, {display.RefreshRate} Hz");
        Console.WriteLine(stats.Report());
    }

    app.InvokeOnMainThread(() => animation!.Invalidate());
    Thread.Sleep(1000);
    _ = stats.Report();
    Thread.Sleep(2000);
    Console.WriteLine("--- still picture");
    Console.WriteLine(stats.Report());
    pipeline.Dispose();
    sender.Join();
}

// A text-like background with a block that moves on every refresh.
void Animate(IVirtualDisplay display)
{
    animation?.Invalidate();
    window?.Close();
    var area = display.Area;
    var mainHeight = CGDisplay.GetBounds(CGDisplay.MainDisplayID).Height;
    var frame = new CGRect(area.X, mainHeight - area.Y - area.Height, area.Width, area.Height);
    window = new NSWindow(frame, NSWindowStyle.Borderless, NSBackingStore.Buffered, false)
    {
        BackgroundColor = NSColor.White,
        Level = NSWindowLevel.Floating,
    };
    window.ReleaseWhenClosed(false);
    var text = new NSTextField(new CGRect(0, 0, area.Width, area.Height))
    {
        StringValue = string.Concat(Enumerable.Repeat("The quick brown fox jumps over the lazy dog. ", 200)),
        Editable = false,
        Bordered = false,
    };
    var block = new NSView(new CGRect(0, 100, 200, 200)) { WantsLayer = true };
    block.Layer!.BackgroundColor = NSColor.Red.CGColor;
    window.ContentView!.AddSubview(text);
    window.ContentView.AddSubview(block);
    window.OrderFrontRegardless();
    var x = 0.0;
    animation = NSTimer.CreateRepeatingScheduledTimer(1 / 120.0, _ =>
    {
        x = (x + 8) % (area.Width - 200);
        block.SetFrameOrigin(new CGPoint(x, 100));
    });
}
