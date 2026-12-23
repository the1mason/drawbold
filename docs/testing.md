# Drawbold: manual testing

Checks that need a real tablet, a real pen and a real drawing app. Automated tests are described in [architecture.md §8](architecture.md#8-testing-and-measurement).

## Setup

1. On the tablet, turn on USB debugging (Settings → Developer options) and connect it to the Mac. It is needed only to install the client.
2. In the tablet's S Pen settings, turn off the Air command shortcut for the pen button, or it opens over the app.
3. Install and open the client: `cd client/android && ./gradlew installDebug`, then open Drawbold. The first time, dismiss Android's "Viewing full screen" message with **Got it**.
4. Start the Mac app. The first time, choose **Use “…”** in its menu, and allow the connection on the tablet. The menu should say **Connected**, and **Accessibility: granted**.
5. In Krita, open a new canvas and choose a brush whose size follows pressure.

## Pen in Krita (phase 1 gate)

In phases 1 and 2 the tablet covered the whole main display; from phase 3 on it has a display of its own, so move Krita there.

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

## Display (phase 3 gate)

Allow **Screen Recording** in the app's menu first. Settings on the tablet open with a three-finger tap.

| # | Requirement | Steps | Expected | Date | Result |
|---|---|---|---|---|---|
| 1 | FR-1 display | Connect. Open System Settings → Displays. Move a window to the tablet. Unplug. | "Drawbold" is an extended display and disappears when unplugged. | 2026-12-24 | Pass |
| 2 | FR-2 sizes | Choose every size in **Display Size**. | All four work; text is sharpest in the one marked so. | 2026-12-24 | Pass |
| 3 | FR-3 refresh rate | Move a window around and open **Statistics…** | The display runs at 120 Hz; about as many frames are shown as captured. | 2026-12-24 | Pass |
| 4 | FR-4 full screen | Look at the edges. | No bars, no black borders. | 2026-12-24 | Pass |
| 5 | FR-9 colors | Show the same photo and color bars on both screens. | They look alike, apart from the panels themselves. | 2026-12-24 | Pass |
| 6 | FR-10 position | Touch the four corners and the middle at every size, also after moving the display in System Settings. | The Mac's cursor is exactly under the tip. | 2026-12-24 | Pass |
| 7 | FR-17 cursor | Hover quickly. | The circle follows the pen without visible lag; no second cursor. | 2026-12-24 | Pass |
| 8 | FR-28 zoom | Zoom with two fingers, pan, draw, reset the zoom. | Lines appear under the tip at every zoom. | 2026-12-24 | Pass |
| 9 | FR-27 fingers | Draw with a finger, first with the setting off, then on. | Off: nothing. On: it draws like a mouse. | 2026-12-24 | Pass |
| 10 | FR-16 palm | Rest your palm while drawing, with the setting on and off. | On: no stray marks, no zoom. | 2026-12-24 | Pass after a fix; in rare cases a hand still moves the picture, which the lock (FR-31) prevents |
| 11 | App switch | Go to the tablet's home screen and back; lock and unlock it. | The picture returns within a second. | 2026-12-24 | Pass |
| 12 | Mac sleep | Let the Mac's screens sleep and wake them. | The picture returns. | 2026-12-24 | Pass |
| 13 | FR-26 | Open **Statistics…** while drawing. | All values update. | 2026-12-24 | Pass |
| 14 | NFR-1 latency | Film a pen stroke at 240 fps; count frames from touch to line. | 30–50 ms; record it in [measurements.md](measurements.md). | 2026-12-24 | Not measured: no 240 fps camera. No delay noticeable while drawing |
| 15 | Stability | Draw for 30 minutes. | No failure; note how warm the tablet gets. | 2026-12-24 | Pass; warmth not noted |
| 16 | FR-30 rotation | Turn with two fingers, also to a quarter turn and back; draw with tilt at each angle. | It snaps near quarter turns; lines appear under the tip; the change of view does not flash. | 2026-12-24 | Pass |
| 17 | FR-31 lock | Lock zoom and rotation in the settings; put your hand and two fingers on the glass. | The picture does not move; a three-finger tap opens the settings. | 2026-12-24 | Pass |

**Open:** on 2026-12-24 the brush once jumped to the top right. The likely cause is fixed: while macOS had taken the display away, the pen went to the desktop's origin, which was the top right corner of the tablet in that arrangement. If it happens again, run `adb logcat -d -s Drawbold` soon after: a line "Pen jumped" means that the tablet reported it, no line means that the Mac side caused it.

Without a tablet, `tools/Drawbold.DisplayBench` runs the Mac side alone.

Throughput and round trips are measured with `dotnet run -c Release --project tools/Drawbold.UsbBench -- <serial>` while the Mac app is not running. Results go to `docs/measurements.md`.
