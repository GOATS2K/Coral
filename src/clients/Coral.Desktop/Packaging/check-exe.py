"""Checks that Coral.Desktop.exe has the app icon and a version resource for this version: package.sh runs it on the
Windows build, which is made on Linux. Reads the PE resource table with Python's standard library only.

Usage: python3 -I check-exe.py <Coral.Desktop.exe> <version>
"""
import struct
import sys

RT_ICON, RT_GROUP_ICON, RT_VERSION = 3, 14, 16


def main() -> None:
    exe, version = sys.argv[1], sys.argv[2]
    data = open(exe, "rb").read()
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    if data[pe:pe + 4] != b"PE\0\0":
        sys.exit(f"{exe} is not a PE file")
    sections, optional_size = struct.unpack_from("<H", data, pe + 6)[0], struct.unpack_from("<H", data, pe + 20)[0]
    optional = pe + 24
    directories = optional + (96 if struct.unpack_from("<H", data, optional)[0] == 0x10B else 112)
    resource_rva = struct.unpack_from("<I", data, directories + 2 * 8)[0]
    table = optional + optional_size

    def offset(rva: int) -> int:
        for i in range(sections):
            virtual_size, virtual_address, raw_size, raw = struct.unpack_from("<IIII", data, table + i * 40 + 8)
            if virtual_address <= rva < virtual_address + max(virtual_size, raw_size):
                return rva - virtual_address + raw
        sys.exit(f"{exe}: RVA {rva:#x} is in no section")

    if not resource_rva:
        sys.exit(f"{exe} has no resources")
    root = offset(resource_rva)

    def entries(directory: int):
        named, ids = struct.unpack_from("<HH", data, directory + 12)
        for i in range(named + ids):
            yield struct.unpack_from("<II", data, directory + 16 + i * 8)

    def first_leaf(entry: int) -> bytes:
        while entry & 0x80000000:
            entry = next(entries(root + (entry & 0x7FFFFFFF)))[1]
        rva, size = struct.unpack_from("<II", data, root + entry)
        return data[offset(rva):offset(rva) + size]

    types = dict(entries(root))
    if RT_ICON not in types or RT_GROUP_ICON not in types:
        sys.exit(f"{exe} has no icon")
    group = first_leaf(types[RT_GROUP_ICON])
    sizes = [struct.unpack_from("<B", group, 6 + i * 14)[0] or 256 for i in range(struct.unpack_from("<H", group, 4)[0])]
    if 256 not in sizes:
        sys.exit(f"{exe}'s icon has no 256 px image ({sizes})")
    if RT_VERSION not in types:
        sys.exit(f"{exe} has no version resource")
    text = first_leaf(types[RT_VERSION]).decode("utf-16-le", "ignore")

    def value(key: str) -> str:
        i = text.find(key + "\0")
        return text[i + len(key):].lstrip("\0").split("\0")[0] if i >= 0 else ""

    product, product_version = value("ProductName"), value("ProductVersion")
    if product != "Coral" or product_version.split("+")[0] != version:
        sys.exit(f"{exe}'s version resource is {product} {product_version}; expected Coral {version}")
    print(f"{exe}: icon {sizes} px, {product} {product_version}, file version {value('FileVersion')}")


if __name__ == "__main__":
    main()
