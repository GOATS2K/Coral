"""Writes an M4A whose index (the moov atom) is compressed, as old QuickTime files have it: a cmov atom with zlib data.
FFmpeg reads these only with zlib, and can't write them. The input's moov must be its last atom, as ffmpeg writes it.

Usage: python3 -I make-cmov.py <input.m4a> <output.m4a>
"""
import struct
import sys
import zlib
from pathlib import Path


def atom(kind, content):
    return struct.pack(">I4s", 8 + len(content), kind) + content


data = Path(sys.argv[1]).read_bytes()
start = 0
while data[start + 4:start + 8] != b"moov":
    start += struct.unpack(">I", data[start:start + 4])[0]
moov = data[start:]
assert struct.unpack(">I", moov[:4])[0] == len(moov), "moov must be the last atom"
compressed = atom(b"cmvd", struct.pack(">I", len(moov)) + zlib.compress(moov))
Path(sys.argv[2]).write_bytes(data[:start] + atom(b"moov", atom(b"cmov", atom(b"dcom", b"zlib") + compressed)))
