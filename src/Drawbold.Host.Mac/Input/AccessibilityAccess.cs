// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;

namespace Drawbold.Host.Mac.Input;

/// <summary>The Accessibility permission, which macOS requires before the app may post pen events.</summary>
public static partial class AccessibilityAccess
{
    private const string ApplicationServices =
        "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";

    public static bool IsGranted => AXIsProcessTrusted() != 0;

    /// <summary>Checks the permission and, if it is missing, shows the system prompt.</summary>
    public static bool Request()
    {
        // Value of kAXTrustedCheckOptionPrompt.
        using var key = new NSString("AXTrustedCheckOptionPrompt");
        using var options = NSDictionary.FromObjectAndKey(NSNumber.FromBoolean(true), key);
        var granted = AXIsProcessTrustedWithOptions(options.Handle) != 0;
        GC.KeepAlive(options);
        return granted;
    }

    [LibraryImport(ApplicationServices)]
    private static partial byte AXIsProcessTrusted();

    [LibraryImport(ApplicationServices)]
    private static partial byte AXIsProcessTrustedWithOptions(nint options);
}
