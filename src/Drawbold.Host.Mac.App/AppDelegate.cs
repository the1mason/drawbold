// SPDX-License-Identifier: GPL-3.0-or-later

using Drawbold.Core.Session.Display;
using Drawbold.Core.Session.Sessions;
using Drawbold.Core.Transport;
using Drawbold.Core.Transport.Usb;
using Drawbold.Host.Mac.Capture;
using Drawbold.Host.Mac.Display;
using Drawbold.Host.Mac.Input;

namespace Drawbold.Host.Mac.App;

[Register("AppDelegate")]
internal sealed class AppDelegate : NSApplicationDelegate
{
    private NSStatusItem? _statusItem;
    private NSMenuItem? _connectionItem;
    private NSMenuItem? _warningItem;
    private NSMenuItem? _approveItem;
    private NSMenuItem? _displayItem;
    private NSMenuItem? _accessibilityItem;
    private NSMenuItem? _screenRecordingItem;
    private StatisticsWindow? _statistics;
    private Panel? _panel;
    private DeviceInfo? _unapproved;
    private SessionRunner? _runner;
    private NSObject? _activity;

    public override void DidFinishLaunching(NSNotification notification)
    {
        _connectionItem = new NSMenuItem("Starting") { Enabled = false };
        _warningItem = new NSMenuItem("") { Enabled = false, Hidden = true };
        _approveItem = new NSMenuItem("", (_, _) => Approve()) { Hidden = true };
        _displayItem = new NSMenuItem("Display Size") { Hidden = true };
        _accessibilityItem = new NSMenuItem("", (_, _) => AccessibilityAccess.Request());
        _screenRecordingItem = new NSMenuItem("", (_, _) => ScreenRecordingAccess.Request());
        _statistics = new StatisticsWindow(() => _runner?.Report());

        var menu = new NSMenu { AutoEnablesItems = false };
        menu.AddItem(_connectionItem);
        menu.AddItem(_warningItem);
        menu.AddItem(_approveItem);
        menu.AddItem(_displayItem);
        menu.AddItem(new NSMenuItem("Statistics…", (_, _) => _statistics.Show()));
        menu.AddItem(NSMenuItem.SeparatorItem);
        menu.AddItem(_accessibilityItem);
        menu.AddItem(_screenRecordingItem);
        menu.AddItem(NSMenuItem.SeparatorItem);
        menu.AddItem(new NSMenuItem("Quit Drawbold", "q", (_, _) => NSApplication.SharedApplication.Terminate(this)));
        menu.Delegate = new MenuRefresher(RefreshPermissions);

        _statusItem = NSStatusBar.SystemStatusBar.CreateStatusItem(NSStatusItemLength.Variable);
        _statusItem.Button!.Title = "Drawbold";
        _statusItem.Menu = menu;
        RefreshPermissions();
        Console.WriteLine($"Accessibility granted: {AccessibilityAccess.IsGranted}");
        Console.WriteLine($"Screen Recording granted: {ScreenRecordingAccess.IsGranted}");

        StartSessions();
    }

    public override void WillTerminate(NSNotification notification) => _runner?.Dispose();

    private void StartSessions()
    {
        var version = NSBundle.MainBundle.ObjectForInfoDictionary("CFBundleShortVersionString")?.ToString() ?? "?";
        var transport = new AoaTransport(new LibUsbBus(), ApprovedDevices.Contains, TimeProvider.System);
        _runner = new SessionRunner(
            transport, new CGEventPenInjector(), new MacDisplayPlatform(), DisplayModeSetting.For, version);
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

        if (_panel != status.Panel)
        {
            _panel = status.Panel;
            FillDisplayMenu();
        }

        // Without this, macOS slows down a menu-bar app that shows no window (App Nap).
        if (status.IsConnected && _activity is null)
        {
            _activity = NSProcessInfo.ProcessInfo.BeginActivity(
                NSActivityOptions.UserInitiated | NSActivityOptions.LatencyCritical, "Showing the tablet's display");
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

    private void FillDisplayMenu()
    {
        _displayItem!.Hidden = _panel is null;
        if (_panel is not { } panel)
        {
            return;
        }

        var menu = new NSMenu();
        foreach (var mode in DisplayMode.For(panel))
        {
            var isNative = mode == DisplayMode.NativeFor(panel);
            var title = $"Looks like {DisplayModeSetting.Name(mode)}{(isNative ? " (sharpest)" : "")}";
            menu.AddItem(new NSMenuItem(title, (_, _) =>
            {
                DisplayModeSetting.Save(mode);
                _runner!.SetMode(mode);
                FillDisplayMenu();
            })
            {
                State = mode == DisplayModeSetting.For(panel) ? NSCellStateValue.On : NSCellStateValue.Off,
            });
        }

        _displayItem.Submenu = menu;
    }

    private void RefreshPermissions()
    {
        Refresh(_accessibilityItem!, "Accessibility", AccessibilityAccess.IsGranted);
        Refresh(_screenRecordingItem!, "Screen Recording", ScreenRecordingAccess.IsGranted);

        static void Refresh(NSMenuItem item, string name, bool granted)
        {
            item.Title = granted ? $"{name}: granted" : $"Grant {name}…";
            item.Enabled = !granted;
        }
    }

    private sealed class MenuRefresher(Action refresh) : NSMenuDelegate
    {
        public override void MenuWillOpen(NSMenu menu) => refresh();

        public override void MenuWillHighlightItem(NSMenu menu, NSMenuItem item)
        {
        }
    }
}
