// SPDX-License-Identifier: GPL-3.0-or-later

using Drawbold.Core.Session.Display;

namespace Drawbold.Host.Mac.App;

/// <summary>The display mode that the user chose in the menu, kept across restarts.</summary>
internal static class DisplayModeSetting
{
    private const string Key = "DisplayMode";

    // Safe to call from the session thread, like ApprovedDevices.
    public static DisplayMode For(Panel panel)
    {
        var saved = NSUserDefaults.StandardUserDefaults.StringForKey(Key);
        var modes = DisplayMode.For(panel);
        return modes.Any(m => Name(m) == saved) ? modes.First(m => Name(m) == saved) : DisplayMode.NativeFor(panel);
    }

    public static void Save(DisplayMode mode) => NSUserDefaults.StandardUserDefaults.SetString(Name(mode), Key);

    public static string Name(DisplayMode mode) => $"{mode.Width}×{mode.Height}";
}
