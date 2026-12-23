// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;

namespace Drawbold.Host.Mac.Capture;

/// <summary>The Screen Recording permission, which macOS requires before the app may capture the virtual display.</summary>
public static partial class ScreenRecordingAccess
{
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

    public static bool IsGranted => CGPreflightScreenCaptureAccess() != 0;

    /// <summary>Checks the permission and, if it is missing, shows the system prompt.</summary>
    public static bool Request() => CGRequestScreenCaptureAccess() != 0;

    [LibraryImport(CoreGraphics)]
    private static partial byte CGPreflightScreenCaptureAccess();

    [LibraryImport(CoreGraphics)]
    private static partial byte CGRequestScreenCaptureAccess();
}
