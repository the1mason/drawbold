# Drawbold: roadmap

Status: draft · 2026-12-23

The riskiest parts go first: pen compatibility, then the USB link, then the display, then the codec. Each phase ends with a gate; the next phase starts only when the gate passes. Requirement IDs refer to [requirements.md](requirements.md).

```mermaid
flowchart TD
  P0[Phase 0 · Setup] --> G0{Gate: empty solution builds,<br/>signed app keeps permissions}
  G0 --> P1[Phase 1 · Pen input over ADB]
  P1 --> G1{Gate: pressure, tilt, hover<br/>in the drawing-app matrix}
  G1 --> P2[Phase 2 · USB transport, AOA]
  P2 --> G2{Gate: link measured;<br/>sets the codec budget}
  G2 --> P3[Phase 3 · Display v1]
  P3 --> G3{Gate: end-to-end latency<br/>measured with 240 fps camera}
  G3 --> P4[Phase 4 · Hybrid lossless codec]
  P4 --> G4{Gate: static content lossless,<br/>refinement ≤ 100 ms}
  G4 --> P5[Phase 5 · v1 release]
  P5 --> L[Later: multiple tablets, Windows host]
```

## Phase 0 · Setup

**Status:** done, 2026-12-23.

**Goal:** a working toolchain and an empty but buildable repository.

- Install Xcode (version required by the .NET 11 macOS workload), Android Studio with NDK and CMake, Homebrew `libusb` and `android-platform-tools`.
- Create `Drawbold.slnx`, the projects from [architecture.md §2](architecture.md#2-modules), `Directory.Build.props`, `.gitignore`, `.editorconfig`.
- Create the Android Gradle project `com.the1mason.drawbold` with an empty C++ library.
- Add `LICENSE` (GPL-3.0) and SPDX headers (D15).
- Create the self-signed "Drawbold Development" certificate and sign the Mac app with it on every build (D12); a script in `tools/`.
- Architecture test for the reference rules.

**Gate:** host and client build from the command line; the signed app keeps a granted Accessibility permission across two rebuilds (NFR-7).

## Phase 1 · Pen input over ADB

**Status:** done, 2026-12-23. Results are in [testing.md](testing.md).

**Goal:** prove pen compatibility, the most compatibility-sensitive part, before any video work. The tablet works as a graphics tablet mapped onto the main Mac display.

- `docs/protocol.md` v0: framing, handshake, clock sync, pen messages; shared test vectors.
- Android: full-screen pen surface, unbuffered `MotionEvent` capture with history, hover, side button, palm rejection; ADB socket server.
- Host: ADB transport (`adb forward`), input reader thread, `IInputInjector` over CGEvent with correct proximity events, pen mapping, pressure curve.
- Minimal menu-bar app: connect state, Accessibility onboarding.
- `docs/testing.md` with the drawing-app checklist.

**Covers:** FR-11–FR-16, FR-18, FR-20, FR-24 (Accessibility), NFR-2.
**Settles risk:** pen compatibility and proximity handling (research risk 3).
**Gate:** pressure, tilt, hover and side button work in every app of the test matrix; pen receive → event post under 2 ms.

## Phase 2 · USB transport (AOA)

**Status:** done, 2026-12-23. Results are in [measurements.md](measurements.md) and [testing.md](testing.md).

**Goal:** the real transport, and real numbers for the codec.

- Host: AOA over libusb: detect the tablet, switch it to accessory mode, open the bulk endpoints, reconnect on unplug.
- Android: accessory intent filter, foreground service (`connectedDevice`), accessory I/O.
- Pen input moved to AOA; the ADB transport of phase 1 is removed (D18).
- The user chooses the tablet once in the menu (D19).
- Throughput and latency bench in `tools/`, both directions, with large and small messages.
- Link-speed detection and USB 2.0 warning.
- Check whether Image Capture or Android File Transfer grabs the device.

**Covers:** FR-19, FR-21, FR-22, FR-29.
**Settles risk:** SuperSpeed in accessory mode, real AOA throughput (research risk 4).
**Gate:** measured throughput and latency recorded in `docs/measurements.md`; this sets the codec's bandwidth budget for phase 4. 20 plug/unplug cycles without a restart (8 accepted).

## Phase 3 · Display v1

**Status:** works on the tablet, 2026-12-24. The 30-minute session passed. End-to-end latency is not measured, because there is no 240 fps camera; in use, no delay is noticeable and quick movement does not stutter. Still open: the latency measurement, the minimum macOS version, and the palm, rotation and lock checks in [testing.md](testing.md).

**Goal:** a working extended display, lossy for now, to measure end to end.

- `IVirtualDisplay` over `CGVirtualDisplay`: native 2800×1752, scaled HiDPI modes, 120 Hz if supported; find which modes macOS 27 allows.
- `IFrameSource` over ScreenCaptureKit; Screen Recording onboarding.
- `IEncoder` over VideoToolbox HEVC, low-latency mode, whole frame.
- Android: `AMediaCodec` decode to a `SurfaceView`, low-latency keys for MediaTek, frame pacing, local hover cursor, sRGB.
- Pen mapped onto the virtual display.
- Android: native receive loop that keeps its core awake while a frame arrives (see [measurements.md](measurements.md)); check heat over a long session.
- Android: zoom, pan and rotation of the virtual display; settings for palm rejection, view lock and finger drawing.
- Menu-bar: display mode selection; stats view.
- Set the minimum supported macOS version.

**Covers:** FR-1–FR-5, FR-9, FR-10, FR-17, FR-23, FR-24 (Screen Recording), FR-26–FR-28, FR-30, FR-31.
**Settles risk:** `CGVirtualDisplay` on the current macOS (research risk 2), decoder latency on MediaTek (risk 5), color (risk 7).
**Gate:** end-to-end latency measured with a 240 fps camera and recorded; 30-minute session without failure.

## Phase 4 · Hybrid lossless codec

**Goal:** pixel-exact static image within the bandwidth budget from phase 2.

- Metal compute tile diff, change mask.
- Lossless tile path: XOR, LZ4/zstd, client tile upload into the framebuffer texture.
- Motion-region detection, HEVC for motion regions only, compositing on the client.
- Lossless refinement when motion stops.
- Coalescing under backpressure.
- Codec budget from phase 2: about 65 MB/s, or about 170 MB/s with a core of the tablet kept awake.
- Loopback test with a pixel-exact check; debug overlay showing lossy regions.
- Optional: AVC444-style 4:4:4 packing, only if motion quality is not good enough.

**Covers:** FR-6–FR-8, NFR-3, NFR-4.
**Settles risk:** lossless vs bandwidth vs decoder support (research risk 1).
**Gate:** static content checksum-exact; refinement ≤ 100 ms (p95); latency no worse than phase 3 and within 30–50 ms (NFR-1).

## Phase 5 · v1 release

**Goal:** something to use every day, and that others can build.

- Settings persistence, side-button mapping UI, pressure-curve UI.
- Reconnect and error handling polish; 2-hour soak test (NFR-5).
- Version mismatch handling (NFR-8).
- Build and install instructions in the README.
- Decide whether to get a Developer ID and notarize (D12) for others to install.

**Covers:** FR-14, FR-15, FR-25, NFR-5, NFR-8.
**Gate:** all v1 requirements pass on the target devices.

## Later

- More than one tablet at a time.
- Portrait orientation (FR-5).
- Windows host (D1, D13): IddCx display driver, Desktop Duplication, Windows Ink injection, NVENC/AMF, WinUSB for AOA.
- Not planned, ever: Wi-Fi (D14).
