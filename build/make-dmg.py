"""OBSOLETE: do not use. Recent macOS versions (checked on macOS 27) ignore the Rock Ridge names of such an image and
show ISO names (N0000001...). Use build/make-dmg-on-mac.ps1 (real hdiutil image, built on a Mac over SSH) instead.

Creates a .dmg from a macOS portable folder WITHOUT a Mac (needs: pip install pycdlib).

IMPORTANT: this is NOT a native UDIF/HFS+ disk image. It is an ISO 9660 image with Rock Ridge extensions (long names,
Unix permissions) saved with the .dmg extension. macOS mounts such an image on double-click (read-only). A real DMG
can only be produced on a Mac with hdiutil, e.g.:
    hdiutil create -volname "SecureNote Portable" -srcfolder <folder> -format UDZO out.dmg
The mounted image is read-only: the user must COPY the folder out (USB key or disk) before running the app, since
Data must be writable.

Usage: python build/make-dmg.py <package folder> <out.dmg>
The folder content is stored in a "SecureNote Portable" folder at the root of the image.
"""
import importlib.util
import sys
from pathlib import Path

import pycdlib

TOP = "SecureNote Portable"

# Reuse the permission rules of the tar packer.
_spec = importlib.util.spec_from_file_location("pack_macos", Path(__file__).with_name("pack-macos.py"))
_pack = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_pack)


def main() -> None:
    folder, out = Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve()
    iso = pycdlib.PyCdlib()
    iso.new(interchange_level=3, rock_ridge="1.12", vol_ident="SecureNote")

    counter = 0
    mapping: dict[Path, str] = {}  # real path -> ISO 9660 path (directories, without ';1')

    def next_name() -> str:
        nonlocal counter
        counter += 1
        return f"N{counter:07d}"

    # Top-level folder, then the package content below it.
    top_iso = "/" + next_name()
    iso.add_directory(top_iso, rr_name=TOP, file_mode=0o040755)
    mapping[folder] = top_iso

    entries = sorted(folder.rglob("*"), key=lambda p: (len(p.relative_to(folder).parts), str(p)))
    files = 0
    for path in entries:
        parent_iso = mapping[path.parent]
        name = next_name()
        if path.is_dir():
            iso_path = f"{parent_iso}/{name}"
            iso.add_directory(iso_path, rr_name=path.name, file_mode=0o040755)
            mapping[path] = iso_path
        else:
            mode = 0o100755 if _pack.is_executable(path, folder) else 0o100644
            iso.add_file(str(path), f"{parent_iso}/{name}.;1", rr_name=path.name, file_mode=mode)
            files += 1

    out.parent.mkdir(parents=True, exist_ok=True)
    iso.write(str(out))
    iso.close()
    print(f"{out} ({out.stat().st_size / 1048576:.0f} Mo, {files} fichiers)")


if __name__ == "__main__":
    main()
