# Drawbold: measurements

## Picture on the Mac (phase 3)

2026-12-24 · Mac (macOS 27.2.1), no tablet. The display, capture and encoder run as in the app; `tools/Drawbold.DisplayBench` shows a page of text with a moving block and measures.

`CGVirtualDisplay` on macOS 27 gives 120 Hz in every mode. HiDPI modes appear only up to half of the maximum pixel size given to the display, so that is set to twice the largest mode.

At 2800×1752, one capture setting, moving picture, 200 Mb/s limit:

| Frames inside the encoder | Captured / sent per second | Encode (p50 / p95) | Capture to sent (p50 / p95) |
|---|---|---|---|
| 1 | 110 / 92 | 10.7 / 12.1 ms | 15.7 / 19.6 ms |
| 2 (used) | 110 / 111 | 11.8 / 17.4 ms | 11.9 / 17.6 ms |

The encoder needs slightly more than one 120 Hz interval per frame, so the times drift: over a longer run through all display sizes, encoding rose from 11.6 to 15.9 ms (p50), p95 17.8 ms, at 107–109 frames per second.

"Sent" here means handed over; there is no USB in this test. With a still picture nothing is captured or encoded.

Encoder modes, 2800×1752, artificial frames:

| Mode | 15 frames per second (p50) | 120 frames per second (p50) |
|---|---|---|
| HEVC, real time (used) | 10.7 ms | 9.2 ms |
| HEVC, low-latency rate control | 10.7 ms | 48.5 ms |

The real-time mode does not hold a frame back until the next one comes: single frames take as long as a steady stream.

### End-to-end latency

Not measured: it needs a 240 fps camera, which is not available. On 2026-12-24 the project owner drew on the tablet for 30 minutes and noticed no delay, and no stutter during quick movement. That is an impression and does not show that NFR-1 (30–50 ms) is met.

## USB link over AOA (phase 2)

2026-12-23 · Tablet (Android 17), Mac (macOS 27.2.1), 5 Gb/s link through a USB 3 hub. Measured with `tools/Drawbold.UsbBench`, 400 MB per run.

The tablet keeps the 5 Gb/s link in accessory mode.

| Message size | Mac → tablet | Tablet → Mac | Round trip behind 1 MB of data (p50 / p95) |
|---|---|---|---|
| 4 KB | 20 MB/s | 199 MB/s | 52.5 / 59.4 ms |
| 16 KB | 41 MB/s | 290 MB/s | 24.7 / 36.1 ms |
| 64 KB | 57 MB/s | 304 MB/s | 19.5 / 21.3 ms |
| 256 KB | 65 MB/s | 330 MB/s | 17.3 / 23.6 ms |
| 1 MB | 69 MB/s | 345 MB/s | 16.1 / 17.0 ms |

Round trip on an idle link: p50 0.52 ms, p95 1.07 ms.

For comparison, ADB on the same link reached 25 MB/s from the Mac to the tablet and 19 MB/s back.

### What limits Mac → tablet

The picture travels in this direction, and it is five times slower than the other. Android's accessory driver reads one piece of at most 16 KB at a time and waits for it to complete. Each read takes about 240 µs, of which the data needs only about 40 µs. Most of the rest is the processor waking up from idle.

Temporary builds of the client, 1 MB messages:

| Reader thread | Mac → tablet | Time per read | Idle round trip (p50) |
|---|---|---|---|
| As it is | 61–65 MB/s | 237 µs | 0.55 ms |
| Pinned to the fastest core | 58 MB/s | 250 µs | 0.52 ms |
| Pinned, another core kept busy | 70 MB/s | 198 µs | 0.51 ms |
| Pinned, its core kept awake by an idle-priority thread | 172 MB/s | 89 µs | 0.45 ms |
| On the four fast cores, all kept awake the same way | 179 MB/s | 88 µs | 0.24 ms |

Keeping one core awake gives almost the whole gain. It costs power, so it should run only while a frame is arriving. Not measured: heat and battery over a long session.
