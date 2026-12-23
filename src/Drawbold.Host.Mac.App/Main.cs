// SPDX-License-Identifier: GPL-3.0-or-later

using Drawbold.Host.Mac.App;

NSApplication.Init();
var app = NSApplication.SharedApplication;
using var appDelegate = new AppDelegate();
app.Delegate = appDelegate;
app.Run();
