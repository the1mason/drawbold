// SPDX-License-Identifier: GPL-3.0-or-later

using CoreGraphics;

namespace Drawbold.Host.Mac.App;

/// <summary>Shows the figures of the running session, updated every second while open (FR-26).</summary>
internal sealed class StatisticsWindow(Func<string?> report)
{
    private NSPanel? _window;
    private NSTimer? _timer;

    public void Show()
    {
        _window ??= Create();
        _window.MakeKeyAndOrderFront(null);
        NSApplication.SharedApplication.Activate();
        _timer ??= NSTimer.CreateRepeatingScheduledTimer(1, _ => Update());
        Update();
    }

    private void Update()
    {
        if (_window!.IsVisible)
        {
            ((NSTextField)_window.ContentView!.Subviews[0]).StringValue = report() ?? "No tablet connected";
        }
        else
        {
            _timer?.Invalidate();
            _timer = null;
        }
    }

    private static NSPanel Create()
    {
        var size = new CGRect(0, 0, 720, 200);
        var window = new NSPanel(
            size, NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Utility, NSBackingStore.Buffered, false)
        {
            Title = "Drawbold Statistics",
        };
        window.ReleaseWhenClosed(false);
        window.ContentView!.AddSubview(new NSTextField(size.Inset(12, 12))
        {
            Editable = false,
            Selectable = true,
            Bordered = false,
            DrawsBackground = false,
            Font = NSFont.MonospacedSystemFont(12, NSFontWeight.Regular)!,
        });
        window.Center();
        return window;
    }
}
