"""Packs a macOS portable folder into a .tar.gz with explicit Unix permissions.

A Windows zip loses the executable bit, and a macOS app without it does not start. Here every mode is set by hand:
directories 755, programs and shell scripts 755, everything else 644, owner root-free (uid/gid 0, no names).
Usage: python build/pack-macos.py <folder> <archive.tar.gz>
The archive root is the folder's name.
"""
import sys
import tarfile
from pathlib import Path

EXECUTABLE_SUFFIXES = {".dylib", ".command", ".sh"}


def is_executable(path: Path, folder: Path) -> bool:
    if path.suffix in EXECUTABLE_SUFFIXES:
        return True
    # The main program of the bundle: Contents/MacOS/<name> without extension.
    parts = path.relative_to(folder).parts
    return len(parts) >= 3 and parts[-2] == "MacOS" and path.suffix == "" and parts[-3] == "Contents"


def main() -> None:
    folder, archive = Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve()

    def fix(info: tarfile.TarInfo) -> tarfile.TarInfo:
        info.uid = info.gid = 0
        info.uname = info.gname = ""
        info.mtime = int(info.mtime)
        if info.isdir():
            info.mode = 0o755
        else:
            real = folder.parent / info.name
            info.mode = 0o755 if is_executable(real, folder) else 0o644
        return info

    count = 0
    with tarfile.open(archive, "w:gz") as tar:
        tar.add(folder, arcname=folder.name, filter=fix)
        count = len(tar.getnames())
    print(f"{archive} ({archive.stat().st_size / 1048576:.0f} Mo, {count} entrees)")


if __name__ == "__main__":
    main()
