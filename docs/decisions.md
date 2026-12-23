# Drawbold: decisions

Every decision that shapes the project, with its reason. A decision changes only by a new entry that supersedes it; old entries stay for history. If this file grows too large, split it into one file per decision under `docs/decisions/`.

D1–D13 come from the project's initial research (the "research doc", not published); all were confirmed on 2026-12-23.

| ID | Decision | Status |
|---|---|---|
| D1 | macOS host first; Windows host later | Accepted |
| D2 | OS-specific code behind five interfaces | Accepted |
| D3 | Host in C# on .NET 11 | Accepted |
| D4 | Develop, build and test on the Mac | Accepted |
| D5 | Virtual display via private `CGVirtualDisplay`; dummy HDMI plug as fallback | Accepted |
| D6 | Capture with ScreenCaptureKit | Accepted |
| D7 | Hybrid codec: lossless tiles, HEVC for large motion, lossless refinement | Accepted |
| D8 | Transport: AOA over libusb; ADB for development and fallback | ADB part superseded by D18 |
| D9 | Pen injection via CGEvent tablet events | Accepted |
| D10 | Android client in Kotlin, hot path in C++ | Accepted |
| D11 | Mac UI: thin native menu-bar app via .NET macOS bindings | Accepted |
| D12 | Self-signed certificate in development; Developer ID later | Accepted |
| D13 | Windows drivers (later) stay user-mode | Accepted |
| D14 | USB only; no Wi-Fi, ever | Accepted |
| D15 | Open source under GPL-3.0-or-later | Accepted |
| D16 | Name Drawbold; `com.the1mason.drawbold`; `Drawbold.*` | Accepted |
| D17 | Build our own; no further evaluation of existing products | Accepted |
| D18 | AOA is the only transport | Accepted |
| D19 | The host uses only devices the user has chosen | Accepted |
| D20 | The build target decides the minimum macOS version | Accepted |

---

### D1 · macOS host first; Windows host later

2026-12-23 · Accepted

- **Decision:** Build the macOS host first. The Windows host comes after the Mac version works.
- **Why:** SuperDisplay already covers Windows well; no product covers Mac + Android + pressure + extended display + lossless image.
- **Consequences:** Windows-only work (IddCx driver, Windows Ink, Desktop Duplication) is deferred, but D2 keeps the door open.

### D2 · OS-specific code behind five interfaces

2026-12-23 · Accepted

- **Decision:** All OS-specific code sits behind `IVirtualDisplay`, `IFrameSource`, `IEncoder`, `IInputInjector` and `ITransport`. The shared core does not reference any OS-specific project.
- **Why:** The Windows host then becomes new implementations, not a redesign.
- **Consequences:** The core must build and test as plain `net11.0` (NFR-6). See [architecture.md §3](architecture.md#3-platform-interfaces).

### D3 · Host in C# on .NET 11

2026-12-23 · Accepted

- **Decision:** Shared core is `net11.0`; the Mac host is `net11.0-macos`.
- **Why:** C# is the developer's main language; the core is reusable on Windows.
- **Consequences:** Native APIs (ScreenCaptureKit, VideoToolbox, CoreGraphics, Metal) are used through the .NET macOS bindings, or the Objective-C runtime where no binding exists.

### D4 · Develop, build and test on the Mac

2026-12-23 · Accepted

- **Decision:** The Mac is the development machine for both host and client.
- **Why:** ScreenCaptureKit, CGEvent and USB testing need it; Android Studio and the .NET macOS workload both run there.
- **Consequences:** Needs Xcode (for the macOS workload), Android Studio with NDK, Homebrew libusb and adb.

### D5 · Virtual display via private `CGVirtualDisplay`

2026-12-23 · Accepted

- **Decision:** Create the display with the private `CGVirtualDisplay` API, called through the Objective-C runtime. A dummy HDMI plug plus capture is the fallback.
- **Why:** The only way to create a real display on macOS without a driver. BetterDisplay and DeskPad use it.
- **Consequences:** No App Store. May break on a macOS update: track betas, keep the fallback working. Notarization is not blocked by it.

### D6 · Capture with ScreenCaptureKit

2026-12-23 · Accepted

- **Decision:** Capture the virtual display with ScreenCaptureKit.
- **Why:** Returns IOSurface-backed GPU frames and per-frame dirty regions, with low latency.
- **Consequences:** Needs the Screen Recording permission (FR-24, NFR-7).

### D7 · Hybrid codec

2026-12-23 · Accepted

- **Decision:** Changed 64×64 tiles go lossless (XOR against the previous frame, then LZ4 or zstd). Large motion regions go as HEVC via VideoToolbox. When motion stops, those regions are refined losslessly within about 100 ms.
- **Why:** Android hardware decoders handle only 4:2:0 color and cannot decode lossless video; full-frame lossless does not fit USB.
- **Consequences:** The codec is the hardest engineering. It is built last (phase 4), sized to the throughput measured in phase 2.

### D8 · Transport: AOA over libusb; ADB for development and fallback

2026-12-23 · Accepted; the ADB part is superseded by D18

- **Decision:** Primary transport is Android Open Accessory, with libusb on the host. ADB port forwarding is used for development and as a fallback.
- **Why:** AOA needs no developer mode on the tablet and gives raw bulk pipes; on macOS libusb needs no driver.
- **Consequences:** Must keep Image Capture and Android File Transfer from grabbing the device. The ADB path uses local TCP sockets with `TCP_NODELAY`.

### D9 · Pen injection via CGEvent tablet events

2026-12-23 · Accepted

- **Decision:** Inject pen input as CGEvent mouse events with the tablet-point subtype, bracketed by tablet-proximity events.
- **Why:** This is how Mac tablet apps already work; no driver needed.
- **Consequences:** Needs the Accessibility permission. Proximity events must be exact for Qt apps such as Krita; built and tested first (phase 1).

### D10 · Android client in Kotlin, hot path in C++

2026-12-23 · Accepted

- **Decision:** UI, USB and pen capture in Kotlin; decode, tile decompression and GPU compositing in C++ (NDK).
- **Why:** The best-documented route for MediaCodec, GLES/Vulkan and stylus APIs.
- **Consequences:** The protocol has two implementations (C# and C++/Kotlin), kept in sync by shared test vectors.

### D11 · Mac UI: thin native menu-bar app

2026-12-23 · Accepted

- **Decision:** A small menu-bar app written with AppKit through the .NET macOS bindings. No cross-platform UI framework for now.
- **Why:** The UI is small; mixing UI frameworks with `net11.0-macos` adds friction.
- **Consequences:** The Windows host will need its own UI; acceptable, as it is small.

### D12 · Self-signed certificate in development; Developer ID later

2026-12-23 · Accepted

- **Decision:** Sign development builds with a self-signed code-signing certificate in the login Keychain. Move to Developer ID with notarization and the hardened runtime when other people install the app.
- **Why:** Screen Recording and Accessibility grants are tied to the signing identity; ad-hoc signatures change every build and reset them.
- **Consequences:** Phase 0 sets up the certificate and signs every build with it.

### D13 · Windows drivers stay user-mode

2026-12-23 · Accepted

- **Decision:** On Windows (later), drivers are user-mode only: IddCx for the display, UMDF HID if a virtual digitizer is needed.
- **Why:** A self-signed trusted catalog works for user-mode drivers without an EV certificate or test mode.
- **Consequences:** No kernel-mode driver work.

### D14 · USB only; no Wi-Fi, ever

2026-12-23 · Accepted

- **Decision:** Drawbold connects only over USB. No Wi-Fi or other wireless transport, now or later. This supersedes the research doc's "Wi-Fi as a secondary mode" requirement.
- **Why:** Wireless jitter defeats the latency target; one wired path keeps the transport layer and its testing simple.
- **Consequences:** `ITransport` has two implementations: AOA, and ADB (whose local TCP sockets run over USB). No discovery, pairing over network, or network security work.

### D15 · Open source under GPL-3.0-or-later

2026-12-23 · Accepted

- **Decision:** The project is open source under the GNU GPL, version 3 or later.
- **Why:** Chosen by the project owner.
- **Consequences:** Every dependency and any forked code (for example DeskPad, Windows display driver samples) must be GPL-3.0-compatible: MIT, BSD, Apache-2.0, LGPL and GPL-3.0 are fine; GPL-2.0-only is not. A `LICENSE` file and SPDX headers are added in phase 0.

### D16 · Name Drawbold

2026-12-23 · Accepted

- **Decision:** The project is called Drawbold. Android package `com.the1mason.drawbold`; .NET projects and namespaces `Drawbold.*` (for example `Drawbold.Core.Protocol`); repository folder `drawbold`.
- **Why:** Chosen by the project owner.
- **Consequences:** None beyond naming.

### D17 · Build our own; no further evaluation of existing products

2026-12-23 · Accepted

- **Decision:** EL Display Hub (EasyCanvas) and other existing products are not evaluated further.
- **Why:** Decided by the project owner; the research doc found no product that meets all hard requirements on the Mac.
- **Consequences:** The research doc's open question about EL Display Hub is closed.

### D18 · AOA is the only transport

2026-12-23 · Accepted · supersedes the ADB part of D8

- **Decision:** Drawbold connects only through Android Open Accessory. The ADB transport used in phase 1 is removed.
- **Why:** ADB has too many compromises: it needs developer mode, and on a 5 Gb/s link it reached only 19 MB/s from the tablet and 25 MB/s to it.
- **Consequences:** `ITransport` has one implementation, and there is no fallback if AOA fails. adb remains a development tool for installing the client and reading its log.

### D19 · The host uses only devices the user has chosen

2026-12-23 · Accepted

- **Decision:** The host leaves an unknown Android device alone and offers it in the menu. Once the user clicks it, the host remembers its serial number and connects by itself from then on.
- **Why:** Over USB a phone looks much like a tablet. Switching every Android device to accessory mode would interrupt a phone that is only plugged in to charge.
- **Consequences:** One extra click the first time. To show a name, the host reads the name and serial number of connected Android devices, and nothing else.

### D20 · The build target decides the minimum macOS version

2026-12-24 · Accepted

- **Decision:** The minimum macOS version is the app's build target, now macOS 14. The docs do not claim it as a supported minimum; they list the versions that were tested, now macOS 27.
- **Why:** Decided by the project owner. Drawbold has only run on macOS 27, so nothing is known about older versions.
- **Consequences:** Older versions may install the app and find that something does not work, most likely the private `CGVirtualDisplay`. A version is added to the tested ones once someone has run Drawbold on it.
