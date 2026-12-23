// SPDX-License-Identifier: GPL-3.0-or-later

using Drawbold.Host.Mac.Input;

namespace Drawbold.Host.Mac.App;

[Register("AppDelegate")]
internal sealed class AppDelegate : NSApplicationDelegate
{
    private NSStatusItem? _statusItem;
    private NSMenuItem? _accessibilityItem;

    public override void DidFinishLaunching(NSNotification notification)
    {
        _accessibilityItem = new NSMenuItem("", (_, _) => AccessibilityAccess.Request());

        var menu = new NSMenu { AutoEnablesItems = false };
        menu.AddItem(_accessibilityItem);
        menu.AddItem(NSMenuItem.SeparatorItem);
        menu.AddItem(new NSMenuItem("Quit Drawbold", "q", (_, _) => NSApplication.SharedApplication.Terminate(this)));
        menu.Delegate = new MenuRefresher(RefreshPermission);

        _statusItem = NSStatusBar.SystemStatusBar.CreateStatusItem(NSStatusItemLength.Variable);
        _statusItem.Button!.Title = "Drawbold";
        _statusItem.Menu = menu;
        RefreshPermission();
        Console.WriteLine($"Accessibility granted: {AccessibilityAccess.IsGranted}");
    }

    private void RefreshPermission()
    {
        var granted = AccessibilityAccess.IsGranted;
        _accessibilityItem!.Title = granted ? "Accessibility: granted" : "Grant Accessibility…";
        _accessibilityItem.Enabled = !granted;
    }

    private sealed class MenuRefresher(Action refresh) : NSMenuDelegate
    {
        public override void MenuWillOpen(NSMenu menu) => refresh();

        public override void MenuWillHighlightItem(NSMenu menu, NSMenuItem item)
        {
        }
    }
}
