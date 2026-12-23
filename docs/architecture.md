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
    HT[Protocol + transport<br/>AOA via libusb / ADB]
    INJ[Input injector<br/>CGEvent tablet events]
    VD --> CAP --> ENC --> HT
    HT --> INJ
    INJ -. apps redraw .-> VD
  end
  subgraph Client["Android client · Kotlin + C++"]
    CT[Transport<br/>USB accessory / ADB]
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

1. **Input never waits for video.** Pen samples travel in the opposite USB direction on their own endpoint (AOA) or their own socket (ADB), and are handled on their own threads at both ends.
2. **Only changes travel.** The host sends changed tiles, not frames. With no change on screen, nothing is captured, encoded or sent.

## 2. Modules

### Host (.NET)

| Project | Target | Scope | Depends on |
|---|---|---|---|
| `Drawbold.Core.Protocol` | `net11.0` | Message types, framing, versioning, clock sync. No I/O. | — |
| `Drawbold.Core.Transport` | `net11.0` | `ITransport`; AOA (libusb P/Invoke) and ADB implementations. | Protocol |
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
| `app` (`com.the1mason.drawbold`) | Kotlin | Activity with full-screen `SurfaceView`, USB accessory handling, ADB socket server, foreground service, pen capture, settings. |
| `app/src/main/cpp` | C++ (NDK, CMake) | Receive loop, protocol parsing of video messages, LZ4/zstd decompression, `AMediaCodec` decode, GLES compositor, local cursor, frame pacing. |

## 3. Platform interfaces

Defined in `Drawbold.Core.Session`. Sketches; the exact signatures settle during phase 1–3.

```csharp
public interface IVirtualDisplay : IAsyncDisposable
{
    DisplayInfo Info { get; }                     // id, pixel size, point size, scale, refresh, origin in global space, rotation
    IReadOnlyList<DisplayMode> Modes { get; }
    ValueTask CreateAsync(DisplayMode mode, CancellationToken ct);
    ValueTask SetModeAsync(DisplayMode mode, CancellationToken ct);
    event Action<DisplayInfo> Changed;            // rearranged, mode changed, removed by the OS
}

public interface IFrameSource : IAsyncDisposable
{
    ValueTask StartAsync(DisplayInfo display, CaptureOptions options, CancellationToken ct);
    ChannelReader<CapturedFrame> Frames { get; }  // latest-wins channel, capacity 1
}

// A frame stays on the GPU. ChangedTiles comes from the GPU tile diff.
public sealed class CapturedFrame : IDisposable
{
    public long CaptureTimestamp { get; }         // host monotonic clock, ns
    public TileMask ChangedTiles { get; }
    public IFrameSurface Surface { get; }          // read tile pixels; hand to IEncoder
}

public interface IEncoder : IDisposable           // hardware video encoder for motion regions
{
    void Configure(VideoConfig config);           // size, bitrate, low-latency mode
    void Encode(IFrameSurface surface, RegionSet regions, IVideoSink sink);
    void ForceKeyframe();
}

public interface IInputInjector : IDisposable
{
    void Proximity(in PenProximity proximity);    // enter/leave, pen or eraser
    void Inject(in PenSample sample, in DisplayInfo target);
}

public interface ITransport : IAsyncDisposable
{
    string Name { get; }                          // "aoa", "adb"
    IAsyncEnumerable<DeviceInfo> WatchDevicesAsync(CancellationToken ct);
    ValueTask<IConnection> ConnectAsync(DeviceInfo device, CancellationToken ct);
}

public interface IConnection : IAsyncDisposable
{
    LinkInfo Link { get; }                        // negotiated USB speed
    IMessageWriter Video { get; }                 // host → client, bulk
    IMessageReader Input { get; }                 // client → host, small and urgent
    IMessageWriter ControlOut { get; }            // host → client, multiplexed with video
}
```

| Interface | macOS (now) | Windows (later) |
|---|---|---|
| `IVirtualDisplay` | `CGVirtualDisplay` via the Objective-C runtime | IddCx user-mode driver |
| `IFrameSource` | ScreenCaptureKit + Metal compute tile diff | Desktop Duplication API + D3D11 compute |
| `IEncoder` | VideoToolbox HEVC | NVENC / AMF / Media Foundation |
| `IInputInjector` | CGEvent tablet events | `InjectSyntheticPointerInput` (`PT_PEN`) |
| `ITransport` | AOA (libusb), ADB | same code; WinUSB driver binding |

## 4. Data flow and threading

### Frame path (host)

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
- Mapping: tablet pixel → fraction of the virtual display → point in global desktop space. The client does the first step and undoes its own zoom and pan there (FR-28), so the host never knows about them. The host does the second step using the virtual display's current bounds (`CGDisplayBounds`), which handles mode changes and rearrangement (FR-10).
- Palm rejection (FR-16), finger drawing (FR-27) and the local hover cursor (FR-17) are handled on the tablet. The host never sees rejected touches; an accepted drawing finger is sent like a pen.

### Threads

| Side | Thread | Job |
|---|---|---|
| Host | Capture callback | Receive frames, dispatch the Metal diff |
| Host | Codec | Classify, compress, feed VideoToolbox |
| Host | USB writer | Write video and control messages |
| Host | USB reader | Read pen and control messages, inject pen |
| Host | Main (AppKit) | UI only |
| Client | UI (Kotlin main) | Activity, pen `MotionEvent`s, write pen batches |
| Client | Receive (C++) | Read and parse video messages, decompress tiles |
| Client | MediaCodec callbacks | Decoded output |
| Client | Render (C++, EGL) | Upload tiles, draw decoded video, draw cursor, present on vsync (`AChoreographer`) |

## 5. Protocol

The full specification will live in `docs/protocol.md`, written in phase 1. This is its outline.

- **Framing:** each message is a little-endian header `{u16 type, u16 flags, u32 length}` followed by `length` bytes of payload. Hand-written serialization over `Span<T>` in C#, plain structs in C++/Kotlin.
- **Versioning:** the first exchange is `Hello { protocolVersion, appVersion, capabilities }` and `HelloAck`. A different major version ends the session with an error message shown on both sides (NFR-8). Minor versions add message types or trailing fields only; unknown message types are skipped by length.
- **Channels:** video and control (host → client) share the bulk OUT pipe; pen and control (client → host) use the bulk IN pipe. Over ADB, two sockets: one for video, one for input, both with `TCP_NODELAY`.
- **Clock sync:** `Ping`/`Pong` with timestamps on both clocks, NTP-style, repeated every few seconds. All latency figures use synced timestamps.
- **Message families:** session (`Hello`, `HelloAck`, `Bye`, `Error`), display (`DisplayConfig`, `FullRefresh`), frame (`FrameBegin`, `TileBatch`, `VideoData`, `FrameEnd`), input (`PenProximity`, `PenSamples`, `TouchSamples` reserved), control (`Ping`, `Pong`, `Stats`, `KeyframeRequest`, `Settings`).
- **Shared test vectors:** binary examples of every message under `tests/protocol-vectors/`, checked by tests on both sides, so the C# and C++/Kotlin implementations cannot drift.

## 6. Android client

- **Entry:** an accessory intent filter starts the app when the host switches the tablet into AOA mode; the app can also be opened by hand and wait for ADB.
- **Foreground service** of type `connectedDevice` holds the accessory file descriptor and keeps the session alive (Android 14+ rule, declared from day one).
- **Hand-off to native:** the accessory `ParcelFileDescriptor` is passed to C++; the receive loop reads it directly. Pen writes go from Kotlin to the same descriptor's output stream.
- **Compositor:** one persistent framebuffer texture the size of the panel. Lossless tiles are uploaded with `glTexSubImage2D`; HEVC output goes to a `SurfaceTexture` (or `AHardwareBuffer`) and is drawn into its region, about 1 ms per pass. The framebuffer is then drawn to the `SurfaceView` through the current zoom and pan transform (FR-28), with the local cursor on top.
- **Decoder:** `AMediaCodec` HEVC with `KEY_LOW_LATENCY` and the vendor low-latency keys for MediaTek chips (see Moonlight-Android's decoder setup).
- **Display:** immersive full-screen, 120 Hz requested via `Surface.setFrameRate`, sRGB output (FR-9).

## 7. macOS host details

- **Virtual display:** `CGVirtualDisplayDescriptor`, `CGVirtualDisplaySettings`, `CGVirtualDisplayMode` and `CGVirtualDisplay` are reached through `objc_msgSend` and `ObjCRuntime.Class`. A small wrapper class keeps the private API in one file. DeskPad (MIT) is the reference for its use.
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
| Device | Throughput and latency benches over AOA and ADB | `tools/` |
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
