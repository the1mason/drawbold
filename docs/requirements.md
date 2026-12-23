# Drawbold: requirements

Status: draft · 2026-12-23

Drawbold turns a Samsung Galaxy Tab into a pen display for a Mac: a real extended display with S Pen pressure, tilt and hover, connected over USB.

Decisions referenced as Dn are in [decisions.md](decisions.md).

## 1. Scope

**In scope (v1)**

- macOS host app (Apple Silicon) and Android client app.
- One tablet connected over USB-C.
- Extended display with lossless static image and S Pen input into drawing apps.

**Out of scope for v1, planned later**

- Windows host (D1). The architecture must allow it (NFR-6).
- More than one tablet at a time.
- Notarized releases for other users (D12); v1 is signed for development.

**Never**

- Wi-Fi or any wireless transport (D14).
- Mirroring mode as the main mode; the tablet is always its own display.
- App Store distribution (the private display API rules it out, D5).

## 2. Terms

| Term | Meaning |
|---|---|
| Host | The Mac app: virtual display, capture, encode, pen injection. |
| Client | The Android app on the tablet: decode, show, capture the pen. |
| Virtual display | A macOS display created by `CGVirtualDisplay` that the tablet shows. |
| Tile | A 64×64 pixel block of the frame, the unit of change detection and lossless transfer. |
| Motion region | An area with large or fast change (pan, zoom, video) sent as HEVC. |
| Refinement | Re-sending motion regions as lossless tiles once motion stops. |
| AOA | Android Open Accessory: USB mode where the host talks to the app over raw bulk endpoints. |
| Pen sample | One stylus reading: position, pressure, tilt, orientation, distance, buttons, timestamp. |

## 3. Target devices

| Role | Device | Relevant facts |
|---|---|---|
| Client | Samsung Galaxy Tab | 2800×1752, 120 Hz AMOLED; USB 3.2 Gen 1 (5 Gbps) over USB-C; MediaTek chip; S Pen |
| Host | Apple Silicon Mac | macOS 27.2 |

Tablets with other specifications and older macOS versions are not targets for v1. The minimum supported macOS is set in phase 3 by what `CGVirtualDisplay` and ScreenCaptureKit need.

**Drawing-app test matrix:** Krita. Every pen requirement is verified in it. Other apps can be added later.

## 4. Functional requirements

Each requirement has an acceptance check; a requirement is done when its check passes on the target devices.

### Display

| ID | Requirement | Acceptance |
|---|---|---|
| FR-1 | The host creates a virtual display that macOS treats as a real extended display (arrangeable in System Settings, windows can move to it). | Display appears in System Settings → Displays while connected and disappears on disconnect. |
| FR-2 | The user can choose among several scaled modes ("looks like" sizes) of the native 2800×1752 panel, including HiDPI. Capture and transfer always use native panel pixels. | At least three modes selectable; the tablet shows each with no resampling blur at native pixels. |
| FR-3 | The display runs at 120 Hz where macOS allows it, else 60 Hz. | Refresh rate shown in System Settings; measured frame cadence on the client matches. |
| FR-4 | The tablet shows the display full-screen, edge to edge, with no system bars. | Visual check. |
| FR-5 | Orientation: landscape in v1; the host display matches the tablet's orientation. | Portrait is a later item unless trivial. |

### Image quality

| ID | Requirement | Acceptance |
|---|---|---|
| FR-6 | Static content is pixel-exact on the tablet (lossless). | Checksum of the client framebuffer equals the host frame after content stops changing. |
| FR-7 | During large motion the host may send lossy HEVC for the moving region only; unchanged regions stay lossless. | Debug overlay shows lossy regions limited to the motion area. |
| FR-8 | When motion stops, lossy regions are refined to lossless within about 100 ms. | Measured refinement time ≤ 100 ms (p95) in the test scenes. |
| FR-9 | Colors are shown as sRGB on the tablet. | Test pattern compared side by side with the Mac display. |

### Pen input

| ID | Requirement | Acceptance |
|---|---|---|
| FR-10 | Pen position maps exactly onto the virtual display, including after display rearrangement and mode changes. | Crosshair test: tip and cursor within 1 display pixel in all corners. |
| FR-11 | Pressure reaches drawing apps as tablet pressure. | Pressure-sensitive brush varies width in every app in the matrix. |
| FR-12 | Tilt (X/Y) and orientation reach drawing apps. | Tilt-sensitive brush responds in apps that support tilt. |
| FR-13 | Hover moves the cursor without drawing; proximity enter and leave are reported. | Cursor follows hover; Krita shows correct proximity behaviour (no stuck strokes). |
| FR-14 | The S Pen side button maps to a configurable action (default: right click). | Mapping works and can be changed in settings. |
| FR-15 | A configurable pressure curve. | Curve change is visible in a pressure brush. |
| FR-16 | Palm rejection: finger touches are ignored while the pen is in proximity. On by default; can be turned off in the Android app. | On: resting a palm while drawing produces no stray input. Off: touches are handled even with the pen in proximity. |
| FR-17 | The hover cursor is drawn locally on the tablet, without waiting for the host. | Cursor tracks the pen with no visible lag at hover. |
| FR-18 | All pen samples are delivered, including historical (batched) samples. | Fast strokes show no gaps compared with drawing on the tablet natively. |

### Tablet app

These are handled entirely in the Android app; the host needs no changes for them.

| ID | Requirement | Acceptance |
|---|---|---|
| FR-27 | Drawing with fingers can be enabled in the Android app (off by default). A finger acts as a mouse: position and left button, no pressure or tilt. | On: a finger draws in Krita as a mouse does. Off: a finger never draws. |
| FR-28 | The user can zoom in on the virtual display on the tablet, and pan while zoomed. This magnifies the picture on the tablet only; the Mac's display mode and resolution do not change. With finger drawing on, one finger draws and two fingers zoom and pan. | Zoom in, pan and return to 1:1; the pen still hits the exact spot under its tip at every zoom level (FR-10). |
| FR-30 | The same two-finger gesture turns the picture to any angle. Near a quarter turn it snaps to it. Like zoom, this happens on the tablet only. | Turn, draw and turn back; lines appear under the tip and tilt keeps its direction at every angle. |
| FR-31 | Zoom, pan and rotation can be locked in the Android app (off by default). Without the lock, a gesture that the pen interrupts right after it began is undone, because it was a hand. | Locked: a hand never moves the picture, and three fingers still open the settings. |

### Connection

| ID | Requirement | Acceptance |
|---|---|---|
| FR-19 | The transport is AOA over USB (D18); the tablet needs no developer mode. | Works on a tablet with USB debugging off. |
| FR-20 | Withdrawn: there is no ADB transport (D18). | — |
| FR-29 | The host uses only a device that the user has chosen once in the menu (D19). | A phone plugged in to charge is not touched; the chosen tablet connects by itself after a restart. |
| FR-21 | Plug-in starts a session without manual steps once the tablet is chosen and permissions are granted; unplugging ends it cleanly and removes the virtual display. | Plug/unplug 20 times without restarting either app. |
| FR-22 | The host shows the negotiated USB speed and warns when the link is USB 2.0 (for example, a charging-only cable). | Warning shown with a USB 2.0 cable. |

### Host app

| ID | Requirement | Acceptance |
|---|---|---|
| FR-23 | Menu-bar app with connection state, display mode, pen settings and quit. | Visual check. |
| FR-24 | First-run onboarding for the Screen Recording and Accessibility permissions, with a check that each is granted. | Fresh user account can reach a working session by following the app. |
| FR-25 | Settings persist across restarts. | Change, restart, verify. |
| FR-26 | A stats view: link speed, bandwidth, frame rate, latency figures. | Values shown and updating during a session. |

## 5. Quality requirements

| ID | Requirement | Measure |
|---|---|---|
| NFR-1 | Latency from pen touch to updated pixels on the tablet: 30–50 ms. | 240 fps camera, plus protocol timestamps with clock sync; p50 and p95 reported. |
| NFR-2 | Pen events are never delayed by video: input travels on its own pipe, and receiving a pen sample to posting the macOS event takes under 2 ms. | Protocol timestamps. |
| NFR-3 | Bandwidth fits the measured link. A typical brush stroke costs tens to hundreds of KB per frame; full-frame sends only on mode change or reconnect. | Stats view during test scenes. |
| NFR-4 | Capture, diff and encode stay on the GPU; host CPU use stays low while idle (no change → no work). | Activity Monitor: idle session near 0% CPU. |
| NFR-5 | Stability: a 2-hour drawing session without crash, leak or stuck stroke. | Soak test. |
| NFR-6 | Portability: OS-specific code sits behind `IVirtualDisplay`, `IFrameSource`, `IEncoder`, `IInputInjector`, `ITransport` (D2). The shared core builds as `net11.0` with no macOS references. | Core projects build and test on Linux or Windows. |
| NFR-7 | Permissions survive rebuilds during development (stable signing identity, D12). | Rebuild does not reset Screen Recording or Accessibility. |
| NFR-8 | Protocol is versioned; mismatched host and client versions fail with a clear message, never with garbage on screen. | Test with a bumped version. |

## 6. Constraints

- Host in C# on .NET 11: shared core `net11.0`, Mac app `net11.0-macos` (D3). Mac UI through the .NET macOS bindings, no cross-platform UI framework (D11).
- Android client in Kotlin with a C++ (NDK) hot path (D10).
- No kernel extension or driver on the Mac (D5, D9).
- USB only (D14).
- Licence GPL (D15): every dependency must be compatible with it.

## 7. Open questions

- The minimum supported macOS version. The app is built for macOS 14 but was only run on macOS 27.
