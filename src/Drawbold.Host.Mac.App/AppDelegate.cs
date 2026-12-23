// SPDX-License-Identifier: GPL-3.0-or-later

using Drawbold.Core.Session.Pen;
using Drawbold.Core.Session.Sessions;
using Drawbold.Core.Transport;
using Drawbold.Core.Transport.Usb;
using Drawbold.Host.Mac.Input;

namespace Drawbold.Host.Mac.App;

[Register("AppDelegate")]
internal sealed class AppDelegate : NSApplicationDelegate
{
    private NSStatusItem? _statusItem;
    private NSMenuItem? _connectionItem;
    private NSMenuItem? _warningItem;
    private NSMenuItem? _approveItem;
    private NSMenuItem? _accessibilityItem;
    private DeviceInfo? _unapproved;
    private SessionRunner? _runner;
    private NSObject? _activity;

    public override void DidFinishLaunching(NSNotification notification)
    {
        _connectionItem = new NSMenuItem("Starting") { Enabled = false };
        _warningItem = new NSMenuItem("") { Enabled = false, Hidden = true };
        _approveItem = new NSMenuItem("", (_, _) => Approve()) { Hidden = true };
        _accessibilityItem = new NSMenuItem("", (_, _) => AccessibilityAccess.Request());

        var menu = new NSMenu { AutoEnablesItems = false };
        menu.AddItem(_connectionItem);
        menu.AddItem(_warningItem);
        menu.AddItem(_approveItem);
        menu.AddItem(_accessibilityItem);
        menu.AddItem(NSMenuItem.SeparatorItem);
        menu.AddItem(new NSMenuItem("Quit Drawbold", "q", (_, _) => NSApplication.SharedApplication.Terminate(this)));
        menu.Delegate = new MenuRefresher(RefreshPermission);

        _statusItem = NSStatusBar.SystemStatusBar.CreateStatusItem(NSStatusItemLength.Variable);
        _statusItem.Button!.Title = "Drawbold";
        _statusItem.Menu = menu;
        RefreshPermission();
        Console.WriteLine($"Accessibility granted: {AccessibilityAccess.IsGranted}");

        StartSessions();
    }

    public override void WillTerminate(NSNotification notification) => _runner?.Dispose();

    private void StartSessions()
    {
        // Until the virtual display exists (phase 3), the tablet covers the whole main display.
        var pen = new PenInput(new CGEventPenInjector(), () =>
        {
            var bounds = CGDisplay.GetBounds(CGDisplay.MainDisplayID);
            return new DesktopArea(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        });
        var version = NSBundle.MainBundle.ObjectForInfoDictionary("CFBundleShortVersionString")?.ToString() ?? "?";
        var transport = new AoaTransport(new LibUsbBus(), ApprovedDevices.Contains, TimeProvider.System);
        _runner = new SessionRunner(transport, pen, version);
        _runner.StatusChanged += status => BeginInvokeOnMainThread(() => ShowStatus(status));
        _runner.SessionEnded += Console.WriteLine;
        _runner.Start();
    }

    private void ShowStatus(SessionStatus status)
    {
        Console.WriteLine(status.Text + (status.Warning is null ? "" : " - " + status.Warning));
        _connectionItem!.Title = status.Text;
        _warningItem!.Title = status.Warning ?? "";
        _warningItem.Hidden = status.Warning is null;
        _unapproved = status.Unapproved;
        _approveItem!.Title = $"Use “{_unapproved?.Name}”";
        _approveItem.Hidden = _unapproved is null;

        // Without this, macOS slows down a menu-bar app that shows no window (App Nap).
        if (status.IsConnected && _activity is null)
        {
            _activity = NSProcessInfo.ProcessInfo.BeginActivity(
                NSActivityOptions.UserInitiated | NSActivityOptions.LatencyCritical, "Receiving pen input");
        }
        else if (!status.IsConnected && _activity is not null)
        {
            NSProcessInfo.ProcessInfo.EndActivity(_activity);
            _activity = null;
        }
    }

    private void Approve()
    {
        if (_unapproved is not null)
        {
            ApprovedDevices.Add(_unapproved.Id);
        }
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
