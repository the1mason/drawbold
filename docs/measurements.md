# Drawbold: measurements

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
