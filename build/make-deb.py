"""Builds a Debian package (.deb) without dpkg: a .deb is an ar archive of debian-binary, control.tar.gz, data.tar.gz.

Usage: python build/make-deb.py <published folder> <version> <amd64|arm64> <icon.png> <output.deb>
The program goes to /opt/securenote-portable, with /usr/bin/securenote-portable, a menu entry and an icon.
Vaults and settings are kept in ~/.local/share/SecureNotePortable (the program folder is read-only).
"""
import gzip
import io
import sys
import tarfile
import time
from pathlib import Path

folder, version, arch, icon, out = Path(sys.argv[1]), sys.argv[2], sys.argv[3], Path(sys.argv[4]), Path(sys.argv[5])
NOW = int(time.time())

DESKTOP = """[Desktop Entry]
Type=Application
Name=SecureNote Portable
Comment=Bloc-notes chiffré hors ligne
Exec=/opt/securenote-portable/SecureNotePortable
Icon=securenote-portable
Terminal=false
Categories=Utility;TextEditor;Security;
"""


def add(tar, name, data=b"", mode=0o644, kind=tarfile.REGTYPE, link=""):
    info = tarfile.TarInfo(name)
    info.mtime, info.mode, info.uid, info.gid, info.uname, info.gname, info.type = NOW, mode, 0, 0, "root", "root", kind
    if kind == tarfile.SYMTYPE:
        info.linkname = link
    elif kind == tarfile.REGTYPE:
        info.size = len(data)
    tar.addfile(info, io.BytesIO(data) if kind == tarfile.REGTYPE else None)


def data_tar():
    buf = io.BytesIO()
    size = 0
    with tarfile.open(fileobj=buf, mode="w:gz", format=tarfile.GNU_FORMAT) as tar:
        for d in ["./opt/", "./opt/securenote-portable/", "./usr/", "./usr/bin/", "./usr/share/", "./usr/share/applications/",
                  "./usr/share/icons/", "./usr/share/icons/hicolor/", "./usr/share/icons/hicolor/256x256/", "./usr/share/icons/hicolor/256x256/apps/"]:
            add(tar, d, mode=0o755, kind=tarfile.DIRTYPE)
        for f in sorted(folder.rglob("*")):
            rel = f.relative_to(folder).as_posix()
            if f.is_dir():
                add(tar, f"./opt/securenote-portable/{rel}/", mode=0o755, kind=tarfile.DIRTYPE)
            else:
                data = f.read_bytes()
                size += len(data)
                exe = f.suffix in (".so", "") and "." not in f.name.replace(".so", "") or f.name == "SecureNotePortable"
                add(tar, f"./opt/securenote-portable/{rel}", data, 0o755 if exe or f.suffix == ".so" else 0o644)
        add(tar, "./usr/bin/securenote-portable", kind=tarfile.SYMTYPE, link="/opt/securenote-portable/SecureNotePortable", mode=0o777)
        add(tar, "./usr/share/applications/securenote-portable.desktop", DESKTOP.encode(), 0o644)
        add(tar, "./usr/share/icons/hicolor/256x256/apps/securenote-portable.png", icon.read_bytes(), 0o644)
    return buf.getvalue(), size // 1024 + 1


def control_tar(installed_kb):
    control = f"""Package: securenote-portable
Version: {version}
Section: utils
Priority: optional
Architecture: {arch}
Installed-Size: {installed_kb}
Depends: libx11-6, libice6, libsm6, libfontconfig1, libicu72 | libicu76 | libicu74 | libicu70 | libicu67
Recommends: fonts-liberation
Maintainer: SecureNote Portable <noreply@example.invalid>
Homepage: https://github.com/courgettes975/SecureNote-Portable
Description: Bloc-notes chiffré, hors ligne
 SecureNote Portable range ses notes dans un seul coffre chiffré (AES-256-GCM, Argon2id).
 Aucun compte, aucune télémétrie, aucun accès réseau. Les coffres sont conservés dans
 ~/.local/share/SecureNotePortable. Logiciel personnel non audité par un tiers.
""".encode()
    postrm = b"#!/bin/sh\nset -e\n# Les coffres de l'utilisateur ne sont jamais supprimes.\nexit 0\n"
    buf = io.BytesIO()
    with tarfile.open(fileobj=buf, mode="w:gz", format=tarfile.GNU_FORMAT) as tar:
        add(tar, "./", mode=0o755, kind=tarfile.DIRTYPE)
        add(tar, "./control", control)
        add(tar, "./postrm", postrm, 0o755)
    return buf.getvalue()


def ar_member(name, data):
    header = f"{name:<16}{NOW:<12}{0:<6}{0:<6}{'100644':<8}{len(data):<10}`\n".encode()
    return header + data + (b"\n" if len(data) % 2 else b"")


data, kb = data_tar()
with open(out, "wb") as f:
    f.write(b"!<arch>\n")
    f.write(ar_member("debian-binary", b"2.0\n"))
    f.write(ar_member("control.tar.gz", control_tar(kb)))
    f.write(ar_member("data.tar.gz", data))
print(f"{out} ({out.stat().st_size / 1048576:.0f} Mo)")
