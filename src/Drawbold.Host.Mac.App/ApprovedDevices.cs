// SPDX-License-Identifier: GPL-3.0-or-later

namespace Drawbold.Host.Mac.App;

/// <summary>The devices that the user chose with “Use this tablet” (D19), kept across restarts.</summary>
internal static class ApprovedDevices
{
    private const string Key = "ApprovedDevices";

    // NSUserDefaults is thread-safe; the session thread reads while the menu writes.
    public static bool Contains(string id) => All().Contains(id);

    public static void Add(string id)
    {
        if (!Contains(id))
        {
            using var ids = NSArray.FromStrings([.. All(), id]);
            NSUserDefaults.StandardUserDefaults[Key] = ids;
        }
    }

    private static string[] All() => NSUserDefaults.StandardUserDefaults.StringArrayForKey(Key) ?? [];
}
