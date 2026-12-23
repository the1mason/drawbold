# Drawbold: architecture

Status: draft · 2026-12-23

How the host and client are built. What they must do is in [requirements.md](requirements.md); why it is built this way is in [decisions.md](decisions.md).

## 1. Overview

The Mac host creates a virtual display, captures it, encodes it, and sends it to the tablet over USB. The tablet decodes and shows it, captures the S Pen, and sends pen samples back. The host injects them as tablet events, apps redraw, and the loop closes.

```mermaid
flowchart LR
  subgraph Host["macOS host · C# .NET 11"]
    VD[Virtual display<br/>CGVirtualDisplay]
    CAP[Capture<br/>ScreenCaptureKit + Metal tile diff]
    ENC[Frame codec<br/>lossless tiles + VideoToolbox HEVC]
    HT[Protocol + transport<br/>AOA via libusb]
    INJ[Input injector<br/>CGEvent tablet events]
    VD --> CAP --> ENC --> HT
    HT --> INJ
    INJ -. apps redraw .-> VD
  end
  subgraph Client["Android client · Kotlin + C++"]
    CT[Transport<br/>USB accessory]
    DEC[Decoder<br/>LZ4 tiles + MediaCodec HEVC]
    COMP[Compositor<br/>one framebuffer texture, GLES]
    PANEL[Panel<br/>SurfaceView 120 Hz, local cursor]
    PEN[Pen capture<br/>unbuffered MotionEvent]
    CT --> DEC --> COMP --> PANEL
    PEN --> CT
  end
  HT == "video + tiles (bulk OUT)" ==> CT
  CT == "pen samples (bulk IN)" ==> HT
```

Two rules shape everything:

1. **Input never waits for video.** Pen samples travel in the opposite USB direction on their own endpoint, and are handled on their own threads at both ends.
2. **Only changes travel.** The host sends changed tiles, not frames. With no change on screen, nothing is captured, encoded or sent.

## 2. Modules

### Host (.NET)

| Project | Target | Scope | Depends on |
|---|---|---|---|
| `Drawbold.Core.Protocol` | `net11.0` | Message types, framing, versioning, clock sync. No I/O. | — |
| `Drawbold.Core.Transport` | `net11.0` | `ITransport`; AOA through libusb (P/Invoke). | Protocol |
| `Drawbold.Core.Codec` | `net11.0` | Tile codec CPU side: tile selection, XOR + LZ4/zstd, motion detection, refinement scheduling. | Protocol |
| `Drawbold.Core.Session` | `net11.0` | Session lifecycle: handshake, wiring the pipelines, pen mapping and pressure curve, settings, stats. Owns the five interfaces. | Protocol, Transport, Codec |
| `Drawbold.Host.Mac` | `net11.0-macos` | macOS implementations, one folder each: `Display`, `Capture` (incl. Metal shaders), `Encoder`, `Input`. | Core.Session |
| `Drawbold.Host.Mac.App` | `net11.0-macos` | Menu-bar app, onboarding, settings UI. The composition root. | Host.Mac |

The module names from the research doc (Host.Mac.Display, Host.Mac.Capture, …) become namespaces inside one `Drawbold.Host.Mac` project, to keep the macOS build simple. Split into projects if one grows large.

Libusb is technically platform code, but libusb itself is cross-platform, so the AOA transport lives in the core. On Windows it needs WinUSB bound to the accessory interface (later).

Reference rules, enforced by an architecture test:

- No `Drawbold.Core.*` project references a `Drawbold.Host.*` project or any `net11.0-macos` assembly.
- `Drawbold.Core.Protocol` references nothing but the BCL.

### Client (Android)

| Part | Language | Scope |
|---|---|---|
| `app` (`com.the1mason.drawbold`) | Kotlin | Activity with full-screen `SurfaceView`, USB accessory handling, foreground service, pen capture, settings. |
| `app/src/main/cpp` | C++ (NDK, CMake) | Receive loop, protocol parsing of video messages, LZ4/zstd decompression, `AMediaCodec` decode, GLES compositor, local cursor, frame pacing. |

## 3. Platform interfaces

Defined in `Drawbold.Core.Session`, except `ITransport`, which is in `Drawbold.Core.Transport`. As built in phase 3; phase 4 adds the tile diff to `ICapturedFrame` and regions to `IEncoder`. `IDisplayPlatform` creates the three that belong to the picture.

```csharp
public interface IVirtualDisplay : IDisposable    // exists until disposed
{
    DesktopArea Area { get; }                     // in global desktop space; read for every pen sample
    double RefreshRate { get; }
    void SetMode(DisplayMode mode);               // a "looks like" size in points
}

public interface IFrameSource : IDisposable       // delivers ICapturedFrame through a callback
{
    bool ShowsCursor { set; }                     // off while the tablet draws its own cursor
}

public interface ICapturedFrame : IDisposable     // stays on the GPU
{
    long CaptureTime { get; }                     // host monotonic clock, ns
}

public interface IEncoder : IDisposable           // delivers EncodedFrame through a callback, in order
{
    void Encode(ICapturedFrame frame, bool keyframe);
}

public interface IInputInjector
{
    void SetProximity(bool inRange);
    void Inject(in PenEvent penEvent);            // already mapped to the desktop by PenInput
    void InjectMouse(PenPhase phase, double x, double y);
}

// Blocking on purpose: the input path runs on its own thread, without the thread pool in between.
public interface ITransport
{
    DeviceInfo? FindDevice();
    Stream Open(DeviceInfo device);               // two-way; one thread reads while another writes
}
```

| Interface | macOS (now) | Windows (later) |
|---|---|---|
| `IVirtualDisplay` | `CGVirtualDisplay` via the Objective-C runtime | IddCx user-mode driver |
| `IFrameSource` | ScreenCaptureKit + Metal compute tile diff | Desktop Duplication API + D3D11 compute |
| `IEncoder` | VideoToolbox HEVC | NVENC / AMF / Media Foundation |
| `IInputInjector` | CGEvent tablet events | `InjectSyntheticPointerInput` (`PT_PEN`) |
| `ITransport` | AOA (libusb) | same code; WinUSB driver binding |

## 4. Data flow and threading

### Frame path (host)

In phase 3 the path is simpler: `VideoPipeline` encodes whole frames as HEVC. It keeps only the newest captured frame, has at most two frames in the encoder, and stops encoding while 1 MB waits for the link. `PictureSession` owns the display and the pipeline and starts them again after a failure, for example when the Mac's screens slept. The rest of this section is the target of phase 4.

```mermaid
flowchart LR
  SCK[ScreenCaptureKit<br/>callback thread] --> DIFF[Metal tile diff<br/>GPU]
  DIFF --> CH[(latest-wins<br/>channel)]
  CH --> CODEC[Codec thread<br/>classify tiles]
  CODEC -->|small changes| LZ[XOR + LZ4/zstd]
  CODEC -->|motion regions| VT[VideoToolbox HEVC]
  LZ --> Q[(send queue)]
  VT --> Q
  Q --> W[USB writer thread]
```

1. ScreenCaptureKit delivers an IOSurface when the display changes. Its dirty rectangles are a hint only.
2. A Metal compute shader compares the frame with the previous one per 64×64 tile and writes a change mask. The frame never leaves the GPU unless a tile must be sent.
3. The codec thread classifies changed tiles. A region whose area and change rate cross a threshold over a few frames becomes a motion region and goes to HEVC; everything else goes lossless. When a motion region stops changing, its tiles are scheduled for refinement (FR-8).
4. Lossless tiles are read from the IOSurface, XORed against the client's known copy, compressed with LZ4 (or zstd at a low level), and queued.
5. The USB writer drains the queue in order.

**Backpressure.** The capture channel holds only the latest frame. If the send queue is still busy, frames are coalesced: the change masks of skipped frames are OR'ed into the next one, so no change is ever lost, only intermediate states. The queue is bounded by bytes, not messages.

**Buffers.** Pooled (`ArrayPool`, pinned buffers for libusb); no allocation per frame or per pen sample on the hot paths.

### Pen path

```mermaid
sequenceDiagram
  participant Pen as Pen capture (Kotlin)
  participant USB as USB (bulk IN)
  participant Rd as Host input reader thread
  participant Inj as IInputInjector
  participant App as Drawing app
  Pen->>USB: PenSamples batch (incl. historical samples)
  USB->>Rd: read
  Rd->>Inj: map to display, apply pressure curve
  Inj->>App: CGEvent tablet proximity / point events
  App-->>App: redraws, picked up by the frame path
```

- The client calls `requestUnbufferedDispatch()` and sends every sample, including `MotionEvent` history, as soon as it arrives.
- The host has a dedicated input reader thread that injects directly. Nothing in this path waits on the frame path or takes its locks.
- Mapping: tablet pixel → fraction of the virtual display → point in global desktop space. The client does the first step and undoes its own zoom, pan and rotation there (FR-28, FR-30), also in the pen's orientation, so the host never knows about them. The host does the second step using the virtual display's current bounds (`CGDisplayBounds`), which handles mode changes and rearrangement (FR-10).
- Palm rejection (FR-16), finger drawing (FR-27) and the local hover cursor (FR-17) are handled on the tablet. The host never sees rejected touches; an accepted drawing finger is sent as mouse input, and the host injects plain mouse events for it.

### Threads

| Side | Thread | Job |
|---|---|---|
| Host | Capture callback | Receive frames, feed VideoToolbox; from phase 4 dispatch the Metal diff |
| Host | Codec (phase 4) | Classify, compress |
| Host | Picture | Create the display, write the picture |
| Host | USB reader | Read pen and control messages, inject pen |
| Host | Main (AppKit) | UI only |
| Client | UI (Kotlin main) | Activity, pen `MotionEvent`s, write pen batches |
| Client | Receive (Kotlin) | Read and parse messages, feed the decoder |
| Client | Decoder output (C++) | Show decoded frames, report `FrameShown` |
| Client | Render (C++, EGL; phase 4) | Upload tiles, draw decoded video, draw cursor, present on vsync (`AChoreographer`) |

## 5. Protocol

The full specification is [protocol.md](protocol.md). In short:

- **Framing:** each message is a little-endian header `{u16 type, u16 flags, u32 length}` followed by `length` bytes of payload. Hand-written serialization over `Span<T>` in C#, plain structs in C++/Kotlin.
- **Versioning:** the first exchange is `Hello { protocolVersion, appVersion, capabilities }` and `HelloAck`. A different major version ends the session with an error message shown on both sides (NFR-8). Minor versions add message types or trailing fields only; unknown message types are skipped by length.
- **Channels:** video and control (host → client) share the bulk OUT pipe; pen and control (client → host) use the bulk IN pipe.
- **Clock sync:** `Ping`/`Pong` with timestamps on both clocks, NTP-style, repeated every few seconds. All latency figures use synced timestamps.
- **Message families:** session (`Hello`, `HelloAck`, `Bye`, `Error`), picture (`VideoStart`, `VideoData`, `FrameShown`, `KeyframeRequest`; phase 4 adds lossless tiles), input (`PenSamples`, `PenLeave`, `MouseSamples`), control (`Ping`, `Pong`).
- **Shared test vectors:** binary examples of every message under `tests/protocol-vectors/`, checked by tests on both sides, so the C# and C++/Kotlin implementations cannot drift.

## 6. Android client

- **Entry:** an accessory intent filter starts the app when the host switches the tablet into AOA mode; the app can also be opened by hand.
- **Foreground service** of type `connectedDevice` holds the accessory file descriptor and keeps the session alive (Android 14+ rule, declared from day one).
- **Hand-off to native:** the receive loop is in Kotlin and passes the picture data to the C++ decoder. While a frame larger than 64 KB arrives, `CoreAwake` keeps the core of the receiving thread awake ([measurements.md](measurements.md)). Pen writes go from Kotlin to the same descriptor's output stream.
- **Picture (phase 3):** `AMediaCodec` decodes straight to a `SurfaceView`, showing the newest frame at once. Zoom scales and moves that view; the pen view on top draws the cursor. Android cannot turn a `SurfaceView`, so while the picture is turned the decoder writes to a `TextureView` instead, which the app has to draw and which therefore shows frames later.
- **Compositor (phase 4):** one persistent framebuffer texture the size of the panel. Lossless tiles are uploaded with `glTexSubImage2D`; HEVC output goes to a `SurfaceTexture` (or `AHardwareBuffer`) and is drawn into its region, about 1 ms per pass. The framebuffer is then drawn to the `SurfaceView` through the current zoom, pan and rotation transform (FR-28, FR-30), with the local cursor on top.
- **Decoder:** `AMediaCodec` HEVC with `KEY_LOW_LATENCY` and the vendor low-latency keys for MediaTek chips (see Moonlight-Android's decoder setup).
- **Display:** immersive full-screen, 120 Hz requested via `Surface.setFrameRate`, sRGB output (FR-9).

## 7. macOS host details

- **Virtual display:** `CGVirtualDisplayDescriptor`, `CGVirtualDisplaySettings`, `CGVirtualDisplayMode` and `CGVirtualDisplay` are reached through `objc_msgSend` and `ObjCRuntime.Class`. A small wrapper class keeps the private API in one file. DeskPad (MIT) is the reference for its use; see [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md).
- **Capture:** `SCStream` filtered to the virtual display, pixel format BGRA, `minimumFrameInterval` set to the display refresh, queue depth kept small.
- **Pen injection:** mouse down/drag/up and move events with subtype `kCGEventMouseSubtypeTabletPoint`, fields `kCGTabletEventPointPressure`, `TiltX`, `TiltY`, `Rotation`. Strokes are bracketed by `kCGEventTabletProximity` events with pointer type, capability mask and a stable device ID. The side button maps to the configured action (FR-14).
- **Permissions:** Screen Recording (checked with `CGPreflightScreenCaptureAccess`) and Accessibility (`AXIsProcessTrustedWithOptions`); onboarding opens the right System Settings pane.
- **Signing:** every build is signed with the self-signed "Drawbold Development" certificate (D12). libusb is bundled inside the app and signed with the same identity.
- **USB ownership:** if Image Capture or Android File Transfer claims the tablet, the host shows how to stop it.

## 8. Testing and measurement

| Level | What | Where |
|---|---|---|
| Unit | Protocol encode/decode, tile codec round-trips, motion classification, pen mapping, pressure curve | `tests/Drawbold.Core.*.Tests` (xUnit), run on any OS |
| Contract | Shared protocol vectors | C# tests and Android unit tests |
| Loopback | Whole core session against an in-memory transport and a fake client: synthetic frames in, reconstructed framebuffer checked pixel-exact | `tests/Drawbold.Core.Session.Tests` |
| Architecture | Reference rules from §2 | `tests/Drawbold.Architecture.Tests` |
| Device | Throughput and latency bench over AOA | `tools/` |
| Manual | Drawing-app test matrix, soak test | checklist in `docs/testing.md` (phase 1) |

Latency: every message carries a timestamp; with clock sync the host and client compute each stage (pen → inject, capture → send, receive → present). End-to-end latency is checked with a 240 fps camera (NFR-1). Results are recorded in `docs/measurements.md`.

## 9. Repository layout

```
drawbold/
  Drawbold.slnx
  Directory.Build.props        shared settings: nullable, warnings as errors, analyzers
  LICENSE                      GPL-3.0
  src/
    Drawbold.Core.Protocol/
    Drawbold.Core.Transport/
    Drawbold.Core.Codec/
    Drawbold.Core.Session/
    Drawbold.Host.Mac/
    Drawbold.Host.Mac.App/
  tests/
    Drawbold.Core.*.Tests/
    Drawbold.Architecture.Tests/
    protocol-vectors/
  client/android/              Gradle project, package com.the1mason.drawbold
  tools/                       benches, latency tools, scripts (signing setup)
  docs/
```

Later, the Windows host adds `src/Drawbold.Host.Win/`, `src/Drawbold.Host.Win.App/` and `drivers/windows/`.
