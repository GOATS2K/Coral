"""Writes Coral.ico (Windows) from Assets/logo.png, the window's own icon, and Coral.icns (macOS) from mac-icon.png.
Both formats hold the PNG as it is (ICO since Windows Vista, ICNS type ic10), so this needs only Python's standard
library.

mac-icon.png is the iOS app's icon in the Mac's shape: macOS doesn't round an icon's corners itself, so the rounded
824 px square, its shadow and the 100 px margin around it are in the 1024 px picture.

Usage: python3 -I icons.py <output folder>
"""
import struct
import sys
from pathlib import Path

here = Path(__file__).resolve().parent
logo = here.parent / "Assets" / "logo.png"
mac_icon = here / "mac-icon.png"


def read_png(path: Path, size: int) -> bytes:
    png = path.read_bytes()
    if png[:8] != b"\x89PNG\r\n\x1a\n":
        sys.exit(f"{path} is not a PNG")
    width, height = struct.unpack(">II", png[16:24])
    if (width, height) != (size, size):
        sys.exit(f"{path} is {width}x{height}; the icon needs {size}x{size}")
    return png


def main() -> None:
    out = Path(sys.argv[1])
    out.mkdir(parents=True, exist_ok=True)
    png = read_png(logo, 256)
    # ICONDIR, then one ICONDIRENTRY (0 means 256 px), then the image.
    ico = struct.pack("<HHH", 0, 1, 1) + struct.pack("<BBBBHHII", 0, 0, 0, 0, 1, 32, len(png), 6 + 16) + png
    (out / "Coral.ico").write_bytes(ico)
    mac = read_png(mac_icon, 1024)
    icns = b"ic10" + struct.pack(">I", 8 + len(mac)) + mac
    (out / "Coral.icns").write_bytes(b"icns" + struct.pack(">I", 8 + len(icns)) + icns)
    print(f"Wrote {out / 'Coral.ico'} and {out / 'Coral.icns'}")


if __name__ == "__main__":
    main()
