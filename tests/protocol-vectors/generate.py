#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Writes one binary example per message of docs/protocol.md, independently of both apps.

The values are repeated in the C# and Kotlin tests. Run after changing the protocol.
"""
import pathlib
import struct

HERE = pathlib.Path(__file__).parent


def string(text):
    data = text.encode()
    return struct.pack("<H", len(data)) + data


def write(name, message_type, payload):
    (HERE / f"{name}.bin").write_bytes(struct.pack("<HHI", message_type, 0, len(payload)) + payload)


def sample(time, x, y, pressure, tilt, orientation, bits):
    return struct.pack("<q5fB3x", time, x, y, pressure, tilt, orientation, bits)


write("hello", 1, struct.pack("<HH", 0, 2) + string("0.1.0"))
write("hello-ack", 2, struct.pack("<HH", 0, 2) + string("0.1.0-é") + struct.pack("<HH", 2800, 1752))
write("error", 3, struct.pack("<H", 1) + string("Update the app"))
write("bye", 4, b"")
write("ping", 5, struct.pack("<q", 1234567890123))
write("pong", 6, struct.pack("<qq", 1234567890123, -5))
write("sync", 7, b"\x89DRW\r\n\x1a\n")
write("bench-request", 240, struct.pack("<ii", 65536, 1000))
write("pen-samples", 16, struct.pack("<HH", 2, 0)
      + sample(1000000, 0.25, 0.75, 0.5, 0.125, -1.5, 0b01)
      + sample(2000000, 1.0, 0.0, 0.0, 0.0, 0.0, 0b10))
write("pen-leave", 17, struct.pack("<q", 3000000))
