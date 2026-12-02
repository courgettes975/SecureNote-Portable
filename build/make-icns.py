"""Builds src/SecureNote.App/Assets/app.icns from app-icon.png (256x256) without any macOS tool.

ICNS is a sequence of (type, length, PNG data) blocks. Sizes up to 256 are produced from the 256 px source:
there is no upscaling, so no blurred 512/1024 variants.
Usage: python build/make-icns.py
"""
import io
import struct
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT / "src" / "SecureNote.App" / "Assets" / "app-icon.png"
DST = ROOT / "src" / "SecureNote.App" / "Assets" / "app.icns"

# (icns type, pixel size). ic11 = 16@2x, ic12 = 32@2x, ic13 = 128@2x.
BLOCKS = [("icp4", 16), ("icp5", 32), ("icp6", 64), ("ic07", 128), ("ic08", 256), ("ic11", 32), ("ic12", 64), ("ic13", 256)]

image = Image.open(SRC).convert("RGBA")
if image.size != (256, 256):
    raise SystemExit(f"Source attendue en 256x256, trouvée {image.size}")

body = b""
for kind, size in BLOCKS:
    buf = io.BytesIO()
    image.resize((size, size), Image.LANCZOS).save(buf, format="PNG")
    data = buf.getvalue()
    body += kind.encode("ascii") + struct.pack(">I", len(data) + 8) + data

DST.write_bytes(b"icns" + struct.pack(">I", len(body) + 8) + body)
print(f"{DST} ({DST.stat().st_size} octets, {len(BLOCKS)} images)")
