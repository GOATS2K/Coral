"""Writes Coral.ico (Windows) and Coral.icns (macOS) from Assets/logo.png, the window's own icon. Both formats hold
the 256 px PNG as it is (ICO since Windows Vista, ICNS type ic08), so this needs only Python's standard library.

Usage: python3 -I icons.py <output folder>
"""
import struct
import sys
from pathlib import Path

logo = Path(__file__).resolve().parent.parent / "Assets" / "logo.png"


def main() -> None:
    out = Path(sys.argv[1])
    out.mkdir(parents=True, exist_ok=True)
    png = logo.read_bytes()
    if png[:8] != b"\x89PNG\r\n\x1a\n":
        sys.exit(f"{logo} is not a PNG")
    width, height = struct.unpack(">II", png[16:24])
    if (width, height) != (256, 256):
        sys.exit(f"{logo} is {width}x{height}; the icons need 256x256")
    # ICONDIR, then one ICONDIRENTRY (0 means 256 px), then the image.
    ico = struct.pack("<HHH", 0, 1, 1) + struct.pack("<BBBBHHII", 0, 0, 0, 0, 1, 32, len(png), 6 + 16) + png
    (out / "Coral.ico").write_bytes(ico)
    icns = b"ic08" + struct.pack(">I", 8 + len(png)) + png
    (out / "Coral.icns").write_bytes(b"icns" + struct.pack(">I", 8 + len(icns)) + icns)
    print(f"Wrote {out / 'Coral.ico'} and {out / 'Coral.icns'}")


if __name__ == "__main__":
    main()
