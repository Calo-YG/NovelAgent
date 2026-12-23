#!/usr/bin/env python3
"""把 dotnet publish 输出打包为各平台发布包（Windows zip / Linux tar.gz / macOS .app zip）。

用法：
  python scripts/package.py --input dist/aot --rid win-x64 --version 1.0.2 --variant aot --out release
"""

import argparse
import os
import stat
import tarfile
import zipfile
from pathlib import Path


def add_dir_to_zip(zf: zipfile.ZipFile, src: Path, arc_prefix: str) -> None:
    for base, dirs, files in os.walk(src):
        rel = os.path.relpath(base, src).replace(os.sep, "/")
        arc_dir = arc_prefix + ("" if rel == "." else "/" + rel)
        if arc_dir:
            zi = zipfile.ZipInfo(arc_dir.rstrip("/") + "/")
            zi.external_attr = (0o755 << 16) | 0x10
            zf.writestr(zi, b"")
        for name in sorted(files):
            full = Path(base) / name
            arc = arc_dir + "/" + name if arc_dir else name
            zi = zipfile.ZipInfo(arc)
            mode = 0o644
            if rel == "." and name in ("NovelAgent", "NovelAgent.exe"):
                mode = 0o755
            zi.external_attr = mode << 16
            zi.compress_type = zipfile.ZIP_DEFLATED
            with open(full, "rb") as fh:
                zf.writestr(zi, fh.read())


def package_windows(src: Path, out: Path, rid: str, variant: str, version: str) -> Path:
    tag = f"{rid}-{variant}" if variant else rid
    dst = out / f"NovelAgent-{tag}-v{version}.zip"
    with zipfile.ZipFile(dst, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        add_dir_to_zip(zf, src, f"NovelAgent-{tag}")
    return dst


def package_linux(src: Path, out: Path, rid: str, variant: str, version: str) -> Path:
    tag = f"{rid}-{variant}" if variant else rid
    dst = out / f"NovelAgent-{tag}-v{version}.tar.gz"
    top = f"NovelAgent-{tag}"
    with tarfile.open(dst, "w:gz", compresslevel=9) as tf:
        ti = tarfile.TarInfo(top)
        ti.type = tarfile.DIRTYPE
        ti.mode = 0o755
        tf.addfile(ti)
        for base, dirs, files in os.walk(src):
            rel = os.path.relpath(base, src).replace(os.sep, "/")
            arc_dir = top + ("" if rel == "." else "/" + rel)
            if rel != ".":
                ti = tarfile.TarInfo(arc_dir)
                ti.type = tarfile.DIRTYPE
                ti.mode = 0o755
                tf.addfile(ti)
            for name in sorted(files):
                full = Path(base) / name
                arc = arc_dir + "/" + name
                ti = tarfile.TarInfo(arc)
                ti.size = full.stat().st_size
                ti.mode = 0o755 if (rel == "." and name == "NovelAgent") else 0o644
                ti.mtime = int(full.stat().st_mtime)
                with open(full, "rb") as fh:
                    tf.addfile(ti, fh)
    return dst


def macos_arch(rid: str) -> str:
    if rid.endswith("arm64"):
        return "macos-arm64"
    return "macos-x64"


def plist(version: str) -> str:
    return f"""<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>Novel Studio</string>
  <key>CFBundleDisplayName</key><string>Novel Studio</string>
  <key>CFBundleIdentifier</key><string>com.caloyg.novelagent</string>
  <key>CFBundleVersion</key><string>{version}</string>
  <key>CFBundleShortVersionString</key><string>{version}</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleExecutable</key><string>NovelAgent</string>
  <key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
  <key>LSMinimumSystemVersion</key><string>11.0</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
"""


def package_macos(src: Path, out: Path, rid: str, variant: str, version: str) -> Path:
    label = macos_arch(rid)
    tag = f"{label}-{variant}" if variant else label
    dst = out / f"NovelAgent-{tag}-v{version}.zip"
    app = "NovelAgent.app"
    exe = src / "NovelAgent"
    if not exe.exists():
        raise FileNotFoundError(f"未找到可执行文件：{exe}")
    with zipfile.ZipFile(dst, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        for d in (app, f"{app}/Contents", f"{app}/Contents/MacOS", f"{app}/Contents/Resources"):
            zi = zipfile.ZipInfo(d + "/")
            zi.external_attr = (0o755 << 16) | 0x10
            zf.writestr(zi, b"")
        zi = zipfile.ZipInfo(f"{app}/Contents/Info.plist")
        zi.external_attr = 0o644 << 16
        zf.writestr(zi, plist(version).encode("utf-8"))
        zi = zipfile.ZipInfo(f"{app}/Contents/PkgInfo")
        zi.external_attr = 0o644 << 16
        zf.writestr(zi, b"APPL????")
        zi = zipfile.ZipInfo(f"{app}/Contents/MacOS/NovelAgent")
        zi.external_attr = 0o755 << 16
        zi.compress_type = zipfile.ZIP_DEFLATED
        with open(exe, "rb") as fh:
            zf.writestr(zi, fh.read())
        skills = src / "Skills"
        if skills.exists():
            for base, dirs, files in os.walk(skills):
                rel = os.path.relpath(base, skills).replace(os.sep, "/")
                arc_dir = f"{app}/Contents/MacOS/Skills" + ("" if rel == "." else "/" + rel)
                zi = zipfile.ZipInfo(arc_dir.rstrip("/") + "/")
                zi.external_attr = (0o755 << 16) | 0x10
                zf.writestr(zi, b"")
                for name in sorted(files):
                    full = Path(base) / name
                    zi = zipfile.ZipInfo(arc_dir + "/" + name)
                    zi.external_attr = 0o644 << 16
                    zi.compress_type = zipfile.ZIP_DEFLATED
                    with open(full, "rb") as fh:
                        zf.writestr(zi, fh.read())
    return dst


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--input", required=True, help="dotnet publish 输出目录")
    parser.add_argument("--rid", required=True, help="Runtime Identifier，例如 win-x64 / linux-x64 / osx-arm64")
    parser.add_argument("--version", required=True, help="版本号，例如 1.0.2")
    parser.add_argument("--variant", default="", help="可选标识，例如 aot")
    parser.add_argument("--out", required=True, help="输出目录")
    args = parser.parse_args()

    src = Path(args.input).resolve()
    out = Path(args.out).resolve()
    if not src.is_dir():
        raise SystemExit(f"输入目录不存在：{src}")
    out.mkdir(parents=True, exist_ok=True)

    rid = args.rid.lower()
    variant = args.variant.strip().lower()
    if rid.startswith("win-"):
        dst = package_windows(src, out, rid, variant, args.version)
    elif rid.startswith("linux-"):
        dst = package_linux(src, out, rid, variant, args.version)
    elif rid.startswith("osx-"):
        dst = package_macos(src, out, rid, variant, args.version)
    else:
        raise SystemExit(f"不支持的 RID：{rid}")
    print(f"Packaged: {dst} ({dst.stat().st_size} bytes)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
