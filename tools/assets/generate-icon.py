#!/usr/bin/env python3
"""Build the multi-size NyanDesk application icon from the master PNG.

The master image (1024x1024 RGBA) lives next to this script as
`NyanDesk-icon-source.png`. The generated ICO is consumed by the WinUI project
(`ApplicationIcon`), the taskbar/tray and the WiX installer (ARP icon and
shortcut icon).

Layout: BMP (32-bit BGRA + AND mask) entries for sizes up to 48 px so legacy
shell surfaces render them, PNG-compressed entries for 64 px and above.

Requirements: Pillow (`python3 -m venv .venv && .venv/bin/pip install pillow`).

Usage:
    tools/assets/generate-icon.py [--source PATH] [--output PATH]
"""

from __future__ import annotations

import argparse
import struct
from io import BytesIO
from pathlib import Path

from PIL import Image

DEFAULT_SIZES = (16, 20, 24, 32, 40, 48, 64, 96, 128, 256)
PNG_THRESHOLD = 64


def encode_bmp(image: Image.Image) -> bytes:
    """Encodes RGBA pixels as a 32-bit bottom-up DIB with an empty AND mask."""
    width, height = image.size
    pixels = image.load()
    rows = []
    for y in range(height - 1, -1, -1):
        row = bytearray()
        for x in range(width):
            red, green, blue, alpha = pixels[x, y]
            row += bytes((blue, green, red, alpha))
        rows.append(bytes(row))
    xor_bitmap = b"".join(rows)

    mask_stride = ((width + 31) // 32) * 4
    and_mask = bytes(mask_stride * height)

    header = struct.pack(
        "<IiiHHIIiiII",
        40,  # biSize
        width,
        height * 2,  # XOR + AND
        1,  # biPlanes
        32,  # biBitCount
        0,  # biCompression = BI_RGB
        len(xor_bitmap) + len(and_mask),
        0,
        0,
        0,
        0,
    )
    return header + xor_bitmap + and_mask


def encode_png(image: Image.Image) -> bytes:
    buffer = BytesIO()
    image.save(buffer, format="PNG", optimize=True)
    return buffer.getvalue()


def main() -> int:
    script_dir = Path(__file__).resolve().parent
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=script_dir / "NyanDesk-icon-source.png")
    parser.add_argument(
        "--output",
        type=Path,
        default=script_dir.parent.parent / "src" / "NyanDesk.Desktop" / "Assets" / "NyanDesk.ico",
    )
    parser.add_argument("--sizes", type=int, nargs="+", default=list(DEFAULT_SIZES))
    args = parser.parse_args()

    if not args.source.exists():
        raise SystemExit(f"Source PNG not found: {args.source}")

    master = Image.open(args.source).convert("RGBA")
    if master.width != master.height:
        raise SystemExit("The master icon must be square.")

    sizes = sorted(set(args.sizes))
    entries: list[tuple[int, bytes]] = []
    for size in sizes:
        resized = master.resize((size, size), Image.Resampling.LANCZOS)
        payload = encode_png(resized) if size >= PNG_THRESHOLD else encode_bmp(resized)
        entries.append((size, payload))

    header_size = 6 + 16 * len(entries)
    offset = header_size
    directory = bytearray(struct.pack("<HHH", 0, 1, len(entries)))  # reserved, type=icon, count
    body = bytearray()
    for size, payload in entries:
        dimension = 0 if size >= 256 else size
        directory += struct.pack(
            "<BBBBHHII",
            dimension,
            dimension,
            0,  # palette entries
            0,  # reserved
            1,  # color planes
            32,  # bits per pixel
            len(payload),
            offset,
        )
        body += payload
        offset += len(payload)

    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_bytes(bytes(directory) + bytes(body))
    print(f"Wrote {args.output} with sizes: {', '.join(str(s) for s in sizes)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
