"""Packs a Linux portable folder into a .tar.gz with explicit Unix permissions (a Windows zip loses the exec bit).
Usage: python build/pack-linux.py <folder> <archive.tar.gz>
Programs (no extension) and .so libraries are 755, directories 755, everything else 644; the archive root is the folder's name.
"""
import sys
import tarfile
from pathlib import Path


def main() -> None:
    folder, archive = Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve()

    def fix(info: tarfile.TarInfo) -> tarfile.TarInfo:
        info.uid = info.gid = 0
        info.uname = info.gname = ""
        info.mtime = int(info.mtime)
        real = folder.parent / info.name
        info.mode = 0o755 if info.isdir() or real.name == "SecureNotePortable" or ".so" in real.suffixes or real.suffix == ".so" else 0o644
        return info

    with tarfile.open(archive, "w:gz") as tar:
        tar.add(folder, arcname=folder.name, filter=fix)
        count = len(tar.getnames())
    print(f"{archive} ({archive.stat().st_size / 1048576:.0f} Mo, {count} entrees)")


if __name__ == "__main__":
    main()
