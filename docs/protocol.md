# Drawbold: protocol

Version 0.1 · 2026-12-23

How the Mac host and the Android client talk. The binary examples in `tests/protocol-vectors/` are part of this specification; both apps are tested against them.

## 1. Connection

The client listens and the host connects. Over ADB, the client listens on local abstract sockets, which the host reaches through the adb server on the Mac:

| Socket | Carries | Since |
|---|---|---|
| `drawbold.input` | Pen, session and clock messages | 0.1 |
| `drawbold.video` | Display and frame messages | Phase 3 |

The host opens the socket through the adb server's own protocol (`host:transport:<serial>`, then `localabstract:drawbold.input`). This is the same tunnel as `adb forward`, without a local port to pick and clean up. The host sets `TCP_NODELAY` on its side. The client accepts only connections from adb itself (the `shell` or `root` user), so other apps on the tablet cannot connect.

The AOA mapping is added in phase 2.

## 2. Framing

All numbers are little-endian; `f32` is IEEE 754. Every message is a header followed by its payload:

| Offset | Type | Field |
|---|---|---|
| 0 | u16 | Message type |
| 2 | u16 | Flags; 0, ignored by the receiver |
| 4 | u32 | Payload length in bytes |

- A string is a `u16` byte length followed by UTF-8, at most 256 bytes.
- The payload is at most 1024 bytes, except for `PenSamples` (8196). For a type the receiver does not know, the limit is 65536.
- A receiver ignores extra bytes after the fields it knows, and skips message types it does not know.

## 3. Handshake

1. The host sends `Hello`.
2. The client answers with `HelloAck`, or with `Error` if the major version differs.
3. The host checks the major version in `HelloAck` too.

Nothing else is sent before the handshake is complete. It must finish within 3 seconds.

A new major version is incompatible. A new minor version only adds message types or fields at the end of a payload.

## 4. Messages

| Type | Name | Direction | Payload |
|---|---|---|---|
| 1 | `Hello` | host → client | u16 major, u16 minor, string app version |
| 2 | `HelloAck` | client → host | u16 major, u16 minor, string app version, u16 panel width, u16 panel height |
| 3 | `Error` | both | u16 code, string message; the sender then closes |
| 4 | `Bye` | both | empty; the sender then closes |
| 5 | `Ping` | host → client | i64 host time |
| 6 | `Pong` | client → host | i64 host time from the ping, i64 client time |
| 16 | `PenSamples` | client → host | u16 count (1–256), u16 zero, then the samples |
| 17 | `PenLeave` | client → host | i64 client time |
| 18 | `MouseSamples` | client → host | Reserved for finger drawing (FR-27), phase 3 |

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

A side that receives nothing for 6 seconds, which is three missed pings, closes the connection.

## 6. Errors

A malformed message (too long, too short, a count out of range, or a number that is not finite) ends the session: the receiver sends `Error` with code 2 if it can and closes the connection. The host then tries to connect again.
