// SPDX-License-Identifier: GPL-3.0-or-later

using Drawbold.Core.Session.Display;
using Drawbold.Host.Mac.Capture;
using Drawbold.Host.Mac.Encoder;

namespace Drawbold.Host.Mac.Display;

public sealed class MacDisplayPlatform : IDisplayPlatform
{
    public IVirtualDisplay CreateDisplay(Panel panel, DisplayMode mode) => new VirtualDisplay(panel, mode);

    public IFrameSource Capture(
        IVirtualDisplay display, Panel panel, Action<ICapturedFrame> onFrame, Action<string> onStopped) =>
        new ScreenCapture(((VirtualDisplay)display).Id, panel, onFrame, onStopped);

    public IEncoder CreateEncoder(Panel panel, int bitsPerSecond, Action<EncodedFrame> onEncoded) =>
        new HevcEncoder(panel, bitsPerSecond, onEncoded);
}
