"""Writes two seconds of stereo DSD64 silence as .dsf and as .dff (DSDIFF, not compressed), for make-test-media.sh.
FFmpeg reads DSD but can't write it.

    python3 -I make-dsd.py <directory>
"""

import struct
import sys
from pathlib import Path

RATE = 2_822_400  # DSD64
CHANNELS = 2
SECONDS = 2
SILENCE = 0x69  # DSD's idle pattern


def dsf(path):
    block = 4096  # per channel, fixed by the format
    blocks = -(-RATE // 8 * SECONDS // block)
    data = bytes([SILENCE]) * (blocks * block * CHANNELS)
    with open(path, "wb") as f:
        f.write(b"DSD " + struct.pack("<QQQ", 28, 28 + 52 + 12 + len(data), 0))
        f.write(b"fmt " + struct.pack("<QIIIIIIQII", 52, 1, 0, 2, CHANNELS, RATE, 1, RATE * SECONDS, block, 0))
        f.write(b"data" + struct.pack("<Q", 12 + len(data)) + data)


def chunk(name, body):
    return name + struct.pack(">Q", len(body)) + body + (b"\0" if len(body) % 2 else b"")


def dff(path):
    data = bytes([SILENCE]) * (RATE // 8 * SECONDS * CHANNELS)  # one byte per channel in turn, MSB first
    name = b"not compressed"
    prop = b"SND " + chunk(b"FS  ", struct.pack(">I", RATE)) \
        + chunk(b"CHNL", struct.pack(">H", CHANNELS) + b"SLFTSRGT") \
        + chunk(b"CMPR", b"DSD " + bytes([len(name)]) + name + (b"\0" if (len(name) + 1) % 2 else b""))
    form = b"DSD " + chunk(b"FVER", struct.pack(">I", 0x01050000)) + chunk(b"PROP", prop) + chunk(b"DSD ", data)
    Path(path).write_bytes(chunk(b"FRM8", form))


if __name__ == "__main__":
    out = Path(sys.argv[1])
    dsf(out / "dsd.dsf")
    dff(out / "dsd.dff")
