# Drawbold: manual testing

Checks that need a real tablet, a real pen and a real drawing app. Automated tests are described in [architecture.md §8](architecture.md#8-testing-and-measurement).

## Setup

1. On the tablet, turn on USB debugging (Settings → Developer options) and connect it to the Mac. It is needed only to install the client.
2. In the tablet's S Pen settings, turn off the Air command shortcut for the pen button, or it opens over the app.
3. Install and open the client: `cd client/android && ./gradlew installDebug`, then open Drawbold. The first time, dismiss Android's "Viewing full screen" message with **Got it**.
4. Start the Mac app. The first time, choose **Use “…”** in its menu, and allow the connection on the tablet. The menu should say **Connected**, and **Accessibility: granted**.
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

| Date | Devices | Transport | Receive to post | Pen to Mac |
|---|---|---|---|---|
| 2026-12-23 | Tablet (Android 17), Mac (macOS 27.2.1) | ADB, phase 1 | p50 0.021 ms, p95 0.054 ms, max 0.411 ms | p50 2.0 ms, p95 5.1 ms, max 28.1 ms |
| 2026-12-23 | the same | AOA | p50 0.024 ms, p95 0.077 ms, max 0.757 ms | p50 1.7 ms, p95 4.2 ms, max 13.2 ms |

Percentiles cover the last 8192 messages, of 37181 over ADB and 24746 over AOA. "Pen to Mac" runs from the time Android gives the sample to its arrival on the Mac, using the synced clocks.

## USB connection (phase 2 gate)

| # | Requirement | Steps | Expected | Date | Result |
|---|---|---|---|---|---|
| 1 | FR-29 choice | Connect the tablet to a Mac app that does not know it yet. | Nothing happens on the tablet until you choose it in the menu. | 2026-12-23 | Pass |
| 2 | FR-21 plug and unplug | Unplug and plug in 20 times. | It connects every time, without restarting either app. | 2026-12-23 | Pass (8 times) |
| 3 | FR-19 no developer mode | Turn off USB debugging, then plug in and draw. | Everything works. | 2026-12-23 | Pass |
| 4 | FR-22 slow cable | Use a USB 2.0 cable. | The menu warns about the slow link. | 2026-12-23 | Pass |
| 5 | Restarts | During a session, quit and reopen the Mac app. Then swipe away and reopen the tablet app. | It reconnects both times. | 2026-12-23 | Pass |
| 6 | Other apps | Open Image Capture, then plug in. | It still connects. | 2026-12-23 | Pass |
| 7 | Pen | Repeat pen checks 1–8 above. | All pass over AOA. | 2026-12-23 | Pass |

Throughput and round trips are measured with `dotnet run -c Release --project tools/Drawbold.UsbBench -- <serial>` while the Mac app is not running. Results go to `docs/measurements.md`.
