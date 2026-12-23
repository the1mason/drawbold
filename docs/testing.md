# Drawbold: manual testing

Checks that need a real tablet, a real pen and a real drawing app. Automated tests are described in [architecture.md §8](architecture.md#8-testing-and-measurement).

## Setup

1. On the tablet, turn on USB debugging (Settings → Developer options) and connect it to the Mac.
2. In the tablet's S Pen settings, turn off the Air command shortcut for the pen button, or it opens over the app.
3. Install and open the client: `cd client/android && ./gradlew installDebug`, then open Drawbold. The first time, dismiss Android's "Viewing full screen" message with **Got it**.
4. Start the Mac app. Its menu should say **Connected**, and **Accessibility: granted**.
5. In Krita, open a new canvas and choose a brush whose size follows pressure.

## Pen in Krita (phase 1 gate)

The tablet covers the whole main display, so shapes are slightly stretched until phase 3.

| # | Requirement | Steps | Expected | Date | Result |
|---|---|---|---|---|---|
| 1 | FR-11 pressure | Draw one stroke from light to hard. | Line width grows smoothly. | 2026-12-23 | Pass |
| 2 | FR-12 tilt | Choose a brush that follows tilt. Tilt the pen left, right, towards you and away. | The brush leans the same way as the pen. | 2026-12-23 | Pass |
| 3 | FR-13 hover | Move the pen just above the glass. | The cursor follows, nothing is drawn. | 2026-12-23 | Pass |
| 4 | FR-13 proximity | Draw, lift the pen far away, come back and draw. Repeat 10 times. | No stuck strokes, no line joining two strokes, pressure works every time. | 2026-12-23 | Pass |
| 5 | FR-14 side button | Press the side button while hovering. | Krita's right-click palette opens. | 2026-12-23 | Pass |
| 6 | FR-16 palm | Rest your palm on the glass while drawing. | No stray marks or cursor jumps. | 2026-12-23 | Pass |
| 7 | FR-18 fast strokes | Scribble quick circles. | Smooth curves with no gaps or straight segments. | 2026-12-23 | Pass |
| 8 | Lost connection | Pull the cable in the middle of a stroke. | The stroke ends and the Mac's mouse works normally. | 2026-12-23 | Pass |
| 9 | FR-20 reconnect | Plug the cable back in. | The menu says **Connected** again without restarting either app. | 2026-12-23 | Pass |

## Pen latency on the host (NFR-2)

Start the Mac app from a terminal with its output saved, draw for a minute, then choose Quit:

```sh
open --stdout /tmp/drawbold.log src/Drawbold.Host.Mac.App/bin/Debug/net11.0-macos/osx-arm64/Drawbold.app
```

The log shows the time from receiving a pen message to posting its last event. The 95th percentile must be under 2 ms.

| Date | Devices | Receive to post | Pen to Mac (over ADB) |
|---|---|---|---|
| 2026-12-23 | Tablet (Android 17), Mac (macOS 27.2.1) | p50 0.021 ms, p95 0.054 ms, max 0.411 ms | p50 2.0 ms, p95 5.1 ms, max 28.1 ms |

Percentiles cover the last 8192 of 37181 messages. "Pen to Mac" runs from the time Android gives the sample to its arrival on the Mac, using the synced clocks.
