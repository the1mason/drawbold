# Drawbold: protocol

Version 0.2 · 2026-12-23

How the Mac host and the Android client talk. The binary examples in `tests/protocol-vectors/` are part of this specification; both apps are tested against them.

## 1. Connection

The connection is Android Open Accessory (AOA) over USB:

1. The host finds an Android device that the user has chosen (D19) and asks it to switch to accessory mode (control requests 51, 52 and 53), as manufacturer `the1mason`, model `Drawbold`.
2. The device reconnects as an accessory (vendor `18D1`, product `2D00`, or `2D01` with USB debugging on). Android opens the client app, which matches these names.
3. The host claims interface 0. It has one bulk pipe in each direction:

| Pipe | Carries |
|---|---|
| Tablet → host | Pen input and answers |
| Host → tablet | Control messages; from phase 3 also the picture |

The two directions do not block each other, so the picture never delays pen input. Within the host → tablet pipe, large data is split into messages of at most 64 KB, so that small ones can go in between. A small message then waits about 1 ms at the measured speed ([measurements.md](measurements.md)).

The connection lasts as long as the cable is plugged in. Either app may restart meanwhile, so one connection can carry several sessions.

On Android, every read from the accessory must offer a buffer of 16 KB, because the driver drops what does not fit.

## 2. Framing

All numbers are little-endian; `f32` is IEEE 754. Every message is a header followed by its payload:

| Offset | Type | Field |
|---|---|---|
| 0 | u16 | Message type |
| 2 | u16 | Flags; 0, ignored by the receiver |
| 4 | u32 | Payload length in bytes |

- A string is a `u16` byte length followed by UTF-8, at most 256 bytes.
- The payload is at most 1024 bytes, except for `PenSamples` (8196) and `BenchData` (1 MiB). For a type the receiver does not know, the limit is 65536.
- A receiver ignores extra bytes after the fields it knows, and skips message types it does not know.

## 3. Handshake

1. The host sends `Sync`, then `Hello`.
2. The client answers with `Sync`, then `HelloAck`, or `Error` if the versions are not compatible.
3. The host checks the version in `HelloAck` too.

The pipes may still hold bytes from an earlier session, even half a message. So:

- The host skips everything up to and including the 16 bytes of `Sync`.
- The host sends `Sync` as a USB transfer of its own. A USB transfer ends a read on the tablet, so the client finds `Sync` by checking whether what a read returned ends with those 16 bytes. It does this for every read, also in the middle of a message, because the host may have stopped there. `Sync` ends the current session and starts a new one.

Nothing else is sent before the handshake is complete. It must finish within 3 seconds.

Before version 1.0, only equal versions are compatible. From 1.0 on, a new major version is incompatible. A new minor version only adds message types or fields at the end of a payload.

## 4. Messages

| Type | Name | Direction | Payload |
|---|---|---|---|
| 1 | `Hello` | host → client | u16 major, u16 minor, string app version |
| 2 | `HelloAck` | client → host | u16 major, u16 minor, string app version, u16 panel width, u16 panel height |
| 3 | `Error` | both | u16 code, string message; ends the session |
| 4 | `Bye` | both | empty; ends the session |
| 5 | `Ping` | host → client | i64 host time |
| 6 | `Pong` | client → host | i64 host time from the ping, i64 client time |
| 7 | `Sync` | both | 8 bytes: `89 44 52 57 0D 0A 1A 0A` |
| 16 | `PenSamples` | client → host | u16 count (1–256), u16 zero, then the samples |
| 17 | `PenLeave` | client → host | i64 client time |
| 18 | `MouseSamples` | client → host | Reserved for finger drawing (FR-27), phase 3 |
| 240 | `BenchRequest` | host → client | i32 size, i32 count: asks for that many `BenchData` messages |
| 241 | `BenchData` | both | Zeros, ignored by the receiver; used only by `tools/Drawbold.UsbBench` |

Error codes: 1 is a version mismatch, 2 is a malformed message.

### Pen sample (32 bytes)

| Offset | Type | Field |
|---|---|---|
| 0 | i64 | Client time |
| 8 | f32 | X, fraction of the display, 0 is left |
| 12 | f32 | Y, fraction of the display, 0 is top |
| 16 | f32 | Pressure, 0–1 |
| 20 | f32 | Tilt from the panel's normal, radians |
| 24 | f32 | Orientation, where the tip points, radians; 0 is up, positive is clockwise |
| 28 | u8 | Bit 0: in contact. Bit 1: side button held |
| 29 | u8[3] | Zero |

Samples are in time order. A `PenSamples` message implies that the pen is in range; `PenLeave` says that it left. If the connection ends, the host treats it as `PenLeave`.

## 5. Clocks and liveness

Times are nanoseconds on each side's own monotonic clock (on Android, `System.nanoTime()`, the clock of `MotionEvent`).

The host sends a `Ping` every 2 seconds, starting right after the handshake. With `t1` when it was sent, `t2` the client time and `t3` when the answer arrived, the client's clock is ahead by `t2 − (t1 + t3) / 2`. The host uses the exchange with the shortest round trip among the last 8.

A side that receives nothing for 6 seconds, which is three missed pings, ends the session.

## 6. Errors

A malformed message (too long, too short, a count out of range, or a number that is not finite) ends the session: the receiver sends `Error` with code 2 if it can, and skips to the next `Sync`. The host starts a new session after a second.
