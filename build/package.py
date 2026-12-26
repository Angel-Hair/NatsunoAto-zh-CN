#!/usr/bin/env python3
"""Package the NatsunoAtoZh release archive from a locally built DLL.

The plugin references game-generated interop assemblies, so it cannot be
compiled on public CI runners. Build locally, commit the DLL and its
build-info.json, then let CI verify and package that same artifact.

Commands:
  python build/package.py --write-build-info
  python build/package.py --verify-source
  python build/package.py --out dist
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import shutil
import sys
import urllib.request
import zipfile
from pathlib import Path

SRC_REL = Path("src") / "NatsunoAtoZh"
ARTIFACT_REL = Path("dist") / "BepInEx" / "plugins" / "NatsunoAtoZh"
TRANSLATIONS_REL = Path("translations") / "zh-CN"
FONT_REL = Path("vendor") / "fonts"
BEPINEX_REL = Path("vendor") / "bepinex"
BEPINEX_LICENSES_REL = BEPINEX_REL / "licenses"
BEPINEX_CACHE_REL = BEPINEX_REL / "downloads"
DLL_NAME = "NatsunoAtoZh.dll"
BUILD_INFO_NAME = "build-info.json"
FONT_NAME = "NotoSansSC-Regular.ttf"
DEFAULT_OUT = Path("dist")
DEFAULT_STAGE = Path("build") / "gen" / "package"
DEFAULT_ROOT = Path(__file__).resolve().parent.parent


class PackageError(Exception):
    """A user-facing packaging failure."""


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1 << 20), b""):
            digest.update(chunk)
    return digest.hexdigest()


def read_version(root: Path) -> str:
    path = root / SRC_REL / "Plugin.cs"
    try:
        text = path.read_text(encoding="utf-8")
    except OSError as exc:
        raise PackageError(f"cannot read {path}: {exc}") from exc
    match = re.search(r'PluginVersion\s*=\s*"([^"]+)"', text)
    if not match:
        raise PackageError(f"PluginVersion not found in {path}")
    return match.group(1)


def _source_files(root: Path) -> list[tuple[str, Path]]:
    base = root / SRC_REL
    if not base.is_dir():
        raise PackageError(f"missing source directory: {base}")
    files: list[tuple[str, Path]] = []
    for dirpath, dirnames, filenames in os.walk(base):
        dirnames[:] = sorted(name for name in dirnames if name not in ("bin", "obj"))
        for name in sorted(filenames):
            full = Path(dirpath) / name
            if full.is_file():
                files.append((full.relative_to(root).as_posix(), full))
    files.sort()
    return files


def source_hash(root: Path) -> str:
    digest = hashlib.sha256()
    for rel, full in _source_files(root):
        digest.update(rel.encode("utf-8"))
        digest.update(b"\0")
        digest.update(full.read_bytes())
        digest.update(b"\0")
    return digest.hexdigest()


def load_bepinex_manifest(root: Path) -> dict:
    path = root / BEPINEX_REL / "manifest.json"
    try:
        manifest = json.loads(path.read_text(encoding="utf-8"))
    except FileNotFoundError as exc:
        raise PackageError(f"missing BepInEx manifest: {path}") from exc
    except json.JSONDecodeError as exc:
        raise PackageError(f"invalid BepInEx manifest {path}: {exc}") from exc
    if not isinstance(manifest, dict):
        raise PackageError(f"BepInEx manifest must be an object: {path}")
    for key in ("version", "url", "sha256", "archive", "config"):
        if not isinstance(manifest.get(key), str) or not manifest[key].strip():
            raise PackageError(f"BepInEx manifest is missing {key!r}: {path}")
    archive = manifest["archive"]
    if Path(archive).name != archive:
        raise PackageError(f"BepInEx manifest archive must be a file name: {archive}")
    return manifest


def build_info(root: Path) -> dict:
    dll = root / ARTIFACT_REL / DLL_NAME
    if not dll.is_file():
        raise PackageError(
            f"missing built DLL: {dll}; run build/build.ps1 before packaging"
        )
    manifest = load_bepinex_manifest(root)
    return {
        "schema": 1,
        "version": read_version(root),
        "sourceSha256": source_hash(root),
        "dllSha256": sha256_file(dll),
        "bepInEx": {
            "version": manifest["version"],
            "sha256": manifest["sha256"],
        },
    }


def write_build_info(root: Path) -> Path:
    info = build_info(root)
    out = root / ARTIFACT_REL / BUILD_INFO_NAME
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(
        json.dumps(info, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
        newline="\n",
    )
    print(f"build-info -> {out.relative_to(root).as_posix()}")
    print("  version     ", info["version"])
    print("  sourceSha256", info["sourceSha256"])
    print("  dllSha256   ", info["dllSha256"])
    return out


def verify_artifact(root: Path, expected_version: str | None = None) -> list[str]:
    errors: list[str] = []
    try:
        version = read_version(root)
    except PackageError as exc:
        return [str(exc)]
    if expected_version and version != expected_version:
        errors.append(
            f"PluginVersion {version} does not match expected version {expected_version}"
        )

    artifact = root / ARTIFACT_REL
    dll = artifact / DLL_NAME
    info_path = artifact / BUILD_INFO_NAME
    if not dll.is_file():
        errors.append(f"missing built DLL: {dll}")
    if not info_path.is_file():
        errors.append(f"missing build info: {info_path}")
    if errors:
        errors.append("run build/build.ps1 and commit the updated artifact")
        return errors

    try:
        saved = json.loads(info_path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exc:
        return [f"invalid build info {info_path}: {exc}"]
    try:
        expected = build_info(root)
    except PackageError as exc:
        return [str(exc)]

    for key in ("schema", "version", "sourceSha256", "dllSha256"):
        if saved.get(key) != expected[key]:
            errors.append(
                f"build-info {key} mismatch: saved={saved.get(key)!r} "
                f"expected={expected[key]!r}"
            )
    if errors:
        errors.append("run build/build.ps1 and commit the updated artifact")
    return errors


def verify_font(root: Path) -> Path:
    font = root / FONT_REL / FONT_NAME
    if not font.is_file():
        raise PackageError(f"missing bundled Chinese font: {font}")
    hash_file = root / FONT_REL / "SHA256.txt"
    if hash_file.is_file():
        expected = hash_file.read_text(encoding="utf-8").strip().lower()
        actual = sha256_file(font).lower()
        if expected != actual:
            raise PackageError(
                f"bundled font SHA256 mismatch: expected {expected}, got {actual}"
            )
    return font


def ensure_bepinex_archive(
    root: Path,
    manifest: dict,
    override: str | None = None,
    offline: bool = False,
) -> Path:
    if override:
        archive = Path(override)
        if not archive.is_absolute():
            archive = root / archive
    else:
        archive = root / BEPINEX_CACHE_REL / manifest["archive"]
        if not archive.is_file():
            if offline:
                raise PackageError(
                    f"missing BepInEx archive: {archive}; download it or pass --bepinex-zip"
                )
            print(f"==> download BepInEx {manifest['version']}")
            archive.parent.mkdir(parents=True, exist_ok=True)
            partial = archive.with_name(archive.name + ".part")
            request = urllib.request.Request(
                manifest["url"], headers={"User-Agent": "NatsunoAtoZh-packager"}
            )
            try:
                with urllib.request.urlopen(request, timeout=120) as response:
                    with partial.open("wb") as handle:
                        shutil.copyfileobj(response, handle)
                partial.replace(archive)
            except Exception as exc:  # noqa: BLE001 - report download failures
                partial.unlink(missing_ok=True)
                raise PackageError(
                    f"failed to download BepInEx archive from {manifest['url']}: {exc}"
                ) from exc

    if not archive.is_file():
        raise PackageError(f"missing BepInEx archive: {archive}")
    expected = str(manifest["sha256"]).lower()
    actual = sha256_file(archive).lower()
    if expected != actual:
        raise PackageError(
            f"BepInEx archive SHA256 mismatch: expected {expected}, got {actual} ({archive})"
        )
    return archive


def _copy_required_file(root: Path, name: str, destination: Path) -> None:
    for candidate in (root / "build" / name, root / name):
        if candidate.is_file():
            shutil.copy2(candidate, destination)
            return
    raise PackageError(f"missing {name} in build/ or repository root")


def _extract_zip(archive: Path, destination: Path) -> None:
    destination_resolved = destination.resolve()
    with zipfile.ZipFile(archive) as handle:
        for member in handle.infolist():
            target = (destination / member.filename).resolve()
            if target != destination_resolved and destination_resolved not in target.parents:
                raise PackageError(f"unsafe path in BepInEx archive: {member.filename}")
        handle.extractall(destination)


def stage_package(
    root: Path,
    version: str,
    manifest: dict,
    archive: Path,
    stage_dir: Path,
) -> None:
    if stage_dir.exists():
        shutil.rmtree(stage_dir)
    stage_dir.mkdir(parents=True)

    _extract_zip(archive, stage_dir)

    config_src = root / BEPINEX_REL / manifest["config"]
    if not config_src.is_file():
        raise PackageError(f"missing preset config: {config_src}")
    config_dst = stage_dir / "BepInEx" / "config" / "BepInEx.cfg"
    config_dst.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(config_src, config_dst)

    plugin_dir = stage_dir / "BepInEx" / "plugins" / "NatsunoAtoZh"
    translations_dst = plugin_dir / "translations" / "zh-CN"
    fonts_dst = plugin_dir / "fonts"
    translations_dst.mkdir(parents=True, exist_ok=True)
    fonts_dst.mkdir(parents=True, exist_ok=True)

    shutil.copy2(root / ARTIFACT_REL / DLL_NAME, plugin_dir / DLL_NAME)
    shutil.copy2(
        root / ARTIFACT_REL / BUILD_INFO_NAME, plugin_dir / BUILD_INFO_NAME
    )
    jsonl_files = sorted((root / TRANSLATIONS_REL).glob("*.jsonl"))
    if not jsonl_files:
        raise PackageError(f"no translation JSONL files in {root / TRANSLATIONS_REL}")
    for path in jsonl_files:
        shutil.copy2(path, translations_dst / path.name)
    shutil.copy2(root / FONT_REL / FONT_NAME, fonts_dst / FONT_NAME)

    _copy_required_file(root, "INSTALL.txt", stage_dir / "INSTALL.txt")
    _copy_required_file(root, "LICENSE", stage_dir / "LICENSE")
    _copy_required_file(
        root, "THIRD-PARTY-NOTICES.md", stage_dir / "THIRD-PARTY-NOTICES.md"
    )

    licenses_dst = stage_dir / "LICENSES"
    licenses_dst.mkdir(parents=True, exist_ok=True)
    licenses_src = root / BEPINEX_LICENSES_REL
    if licenses_src.is_dir():
        for path in sorted(licenses_src.iterdir()):
            if path.is_file():
                shutil.copy2(path, licenses_dst / path.name)
    ofl_src = root / FONT_REL / "OFL.txt"
    if not ofl_src.is_file():
        raise PackageError(f"missing font license: {ofl_src}")
    shutil.copy2(ofl_src, licenses_dst / "NotoSansSC-OFL.txt")

    required = [
        ".doorstop_version",
        "doorstop_config.ini",
        "winhttp.dll",
        "dotnet/coreclr.dll",
        "BepInEx/core/BepInEx.Unity.IL2CPP.dll",
        "BepInEx/config/BepInEx.cfg",
        f"BepInEx/plugins/NatsunoAtoZh/{DLL_NAME}",
        f"BepInEx/plugins/NatsunoAtoZh/{BUILD_INFO_NAME}",
        f"BepInEx/plugins/NatsunoAtoZh/fonts/{FONT_NAME}",
        "LICENSES/NotoSansSC-OFL.txt",
        "INSTALL.txt",
        "LICENSE",
        "THIRD-PARTY-NOTICES.md",
    ]
    for rel in required:
        if not (stage_dir / rel).is_file():
            raise PackageError(f"staged package is missing {rel}")

    print(
        f"staged {version}: {len(jsonl_files)} translation files -> "
        f"{stage_dir.relative_to(root).as_posix()}"
    )


def make_zip(stage_dir: Path, out_zip: Path) -> str:
    out_zip.parent.mkdir(parents=True, exist_ok=True)
    if out_zip.exists():
        out_zip.unlink()
    with zipfile.ZipFile(out_zip, "w", zipfile.ZIP_DEFLATED) as handle:
        for path in sorted(stage_dir.rglob("*")):
            if path.is_file():
                handle.write(path, path.relative_to(stage_dir).as_posix())
    digest = sha256_file(out_zip)
    sidecar = out_zip.with_name(out_zip.name + ".sha256")
    sidecar.write_text(f"{digest}  {out_zip.name}\n", encoding="utf-8", newline="\n")
    print(f"zip -> {out_zip} ({out_zip.stat().st_size} bytes)")
    print(f"sha256 -> {digest}")
    return digest


def package_release(
    root: Path,
    out_dir: Path,
    stage_root: Path,
    bepinex_zip: str | None = None,
    expected_version: str | None = None,
    offline: bool = False,
    dry_run: bool = False,
) -> Path | None:
    errors = verify_artifact(root, expected_version)
    if errors:
        raise PackageError("\n".join(errors))
    version = read_version(root)
    manifest = load_bepinex_manifest(root)
    verify_font(root)
    archive = ensure_bepinex_archive(root, manifest, bepinex_zip, offline)
    stage_dir = stage_root / f"NatsunoAtoZh-{version}"
    stage_package(root, version, manifest, archive, stage_dir)
    if dry_run:
        for path in sorted(stage_dir.rglob("*")):
            if path.is_file():
                print(" ", path.relative_to(stage_dir).as_posix())
        print("(dry-run) no zip created")
        return None
    out_zip = out_dir / f"NatsunoAtoZh-{version}.zip"
    make_zip(stage_dir, out_zip)
    return out_zip


def _resolve(root: Path, value: Path) -> Path:
    return value if value.is_absolute() else root / value


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--write-build-info", action="store_true", help="write build-info.json"
    )
    parser.add_argument(
        "--verify-source",
        action="store_true",
        help="verify committed DLL/build-info against current source",
    )
    parser.add_argument(
        "--expect-version", default=None, help="fail unless PluginVersion equals this"
    )
    parser.add_argument("--out", default=str(DEFAULT_OUT), help="zip output directory")
    parser.add_argument(
        "--stage", default=str(DEFAULT_STAGE), help="staging directory root"
    )
    parser.add_argument("--bepinex-zip", default=None, help="local BepInEx archive")
    parser.add_argument(
        "--offline", action="store_true", help="never download the BepInEx archive"
    )
    parser.add_argument(
        "--dry-run", action="store_true", help="stage files but do not create a zip"
    )
    args = parser.parse_args(argv)
    root = DEFAULT_ROOT
    try:
        if args.write_build_info:
            write_build_info(root)
            return 0

        errors = verify_artifact(root, args.expect_version)
        if args.verify_source:
            if errors:
                for error in errors:
                    print(error, file=sys.stderr)
                return 1
            print(f"artifact OK for source hash {source_hash(root)}")
            return 0
        if errors:
            raise PackageError("\n".join(errors))

        package_release(
            root,
            _resolve(root, Path(args.out)),
            _resolve(root, Path(args.stage)),
            bepinex_zip=args.bepinex_zip,
            expected_version=args.expect_version,
            offline=args.offline,
            dry_run=args.dry_run,
        )
        return 0
    except PackageError as exc:
        print(f"FAIL {exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
