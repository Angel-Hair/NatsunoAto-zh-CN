"""Unit tests for build/package.py (no game files or network required)."""
from __future__ import annotations

import contextlib
import io
import json
import shutil
import sys
import tempfile
import unittest
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "build"))

import package as pkg  # noqa: E402


class PackageFixture(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory(prefix="natsunoato-package-")
        self.addCleanup(self._tmp.cleanup)
        self.root = Path(self._tmp.name)

        source_dir = self.root / pkg.SRC_REL
        source_dir.mkdir(parents=True)
        (source_dir / "Plugin.cs").write_text(
            'public const string PluginVersion = "1.2.3";\n', encoding="utf-8"
        )
        (source_dir / "Other.cs").write_text("// source\n", encoding="utf-8")
        (source_dir / "bin").mkdir()
        (source_dir / "bin" / "generated.txt").write_text("ignored\n", encoding="utf-8")

        artifact_dir = self.root / pkg.ARTIFACT_REL
        artifact_dir.mkdir(parents=True)
        (artifact_dir / pkg.DLL_NAME).write_bytes(b"fake-dll")

        translations_dir = self.root / pkg.TRANSLATIONS_REL
        translations_dir.mkdir(parents=True)
        (translations_dir / "u0.jsonl").write_text(
            '{"id":"u0","original":"あ","text":"啊"}\n', encoding="utf-8"
        )

        font_dir = self.root / pkg.FONT_REL
        font_dir.mkdir(parents=True)
        font_path = font_dir / pkg.FONT_NAME
        font_path.write_bytes(b"fake-font")
        (font_dir / "SHA256.txt").write_text(
            pkg.sha256_file(font_path) + "\n", encoding="utf-8"
        )
        (font_dir / "OFL.txt").write_text("OFL\n", encoding="utf-8")

        bepinex_dir = self.root / pkg.BEPINEX_REL
        (bepinex_dir / "6.0.0-be.697").mkdir(parents=True)
        (bepinex_dir / "6.0.0-be.697" / "BepInEx.cfg").write_text(
            "[General]\n", encoding="utf-8"
        )
        (bepinex_dir / "licenses").mkdir()
        (bepinex_dir / "licenses" / "MIT.txt").write_text("MIT\n", encoding="utf-8")

        archive_dir = self.root / pkg.BEPINEX_CACHE_REL
        archive_dir.mkdir(parents=True)
        self.archive = archive_dir / "BepInEx-test.zip"
        files = {
            ".doorstop_version": "4.5.0",
            "doorstop_config.ini": "[General]\n",
            "winhttp.dll": "dll",
            "dotnet/coreclr.dll": "dll",
            "BepInEx/core/BepInEx.Unity.IL2CPP.dll": "dll",
        }
        with zipfile.ZipFile(self.archive, "w") as handle:
            for name, content in files.items():
                handle.writestr(name, content)
        manifest = {
            "version": "6.0.0-be.697",
            "commit": "test",
            "url": "https://example.invalid/BepInEx-test.zip",
            "archive": self.archive.name,
            "sha256": pkg.sha256_file(self.archive),
            "config": "6.0.0-be.697/BepInEx.cfg",
        }
        (bepinex_dir / "manifest.json").write_text(
            json.dumps(manifest), encoding="utf-8"
        )

        (self.root / "build").mkdir()
        (self.root / "build" / "INSTALL.txt").write_text("install\n", encoding="utf-8")
        (self.root / "LICENSE").write_text("license\n", encoding="utf-8")
        (self.root / "THIRD-PARTY-NOTICES.md").write_text(
            "notices\n", encoding="utf-8"
        )

        with contextlib.redirect_stdout(io.StringIO()):
            pkg.write_build_info(self.root)

    def test_read_version(self) -> None:
        self.assertEqual(pkg.read_version(self.root), "1.2.3")

    def test_source_hash_tracks_source_changes_but_ignores_bin(self) -> None:
        initial = pkg.source_hash(self.root)
        (self.root / pkg.SRC_REL / "bin" / "generated.txt").write_text(
            "still ignored\n", encoding="utf-8"
        )
        self.assertEqual(pkg.source_hash(self.root), initial)
        (self.root / pkg.SRC_REL / "Other.cs").write_text(
            "// changed\n", encoding="utf-8"
        )
        self.assertNotEqual(pkg.source_hash(self.root), initial)

    def test_verify_artifact_reports_version_mismatch(self) -> None:
        errors = pkg.verify_artifact(self.root, expected_version="9.9.9")
        self.assertTrue(any("expected version" in error for error in errors))

    def test_verify_artifact_detects_stale_source_and_dll(self) -> None:
        (self.root / pkg.SRC_REL / "Other.cs").write_text(
            "// changed\n", encoding="utf-8"
        )
        errors = pkg.verify_artifact(self.root)
        self.assertTrue(any("sourceSha256" in error for error in errors))

        with contextlib.redirect_stdout(io.StringIO()):
            pkg.write_build_info(self.root)
        (self.root / pkg.ARTIFACT_REL / pkg.DLL_NAME).write_bytes(b"other-dll")
        errors = pkg.verify_artifact(self.root)
        self.assertTrue(any("dllSha256" in error for error in errors))

    def test_package_release_creates_zip_and_checksum(self) -> None:
        out_dir = self.root / "out"
        stage_dir = self.root / "stage"
        archive = pkg.package_release(self.root, out_dir, stage_dir)
        self.assertIsNotNone(archive)
        assert archive is not None
        self.assertEqual(archive.name, "NatsunoAtoZh-1.2.3.zip")
        self.assertTrue(archive.is_file())
        digest = pkg.sha256_file(archive)
        sidecar = archive.with_name(archive.name + ".sha256")
        self.assertEqual(
            sidecar.read_text(encoding="utf-8"),
            f"{digest}  {archive.name}\n",
        )

        with zipfile.ZipFile(archive) as handle:
            names = set(handle.namelist())
            self.assertIn("BepInEx/plugins/NatsunoAtoZh/NatsunoAtoZh.dll", names)
            self.assertIn("BepInEx/plugins/NatsunoAtoZh/build-info.json", names)
            self.assertIn(
                "BepInEx/plugins/NatsunoAtoZh/translations/zh-CN/u0.jsonl", names
            )
            self.assertIn("BepInEx/plugins/NatsunoAtoZh/fonts/NotoSansSC-Regular.ttf", names)
            self.assertIn("BepInEx/config/BepInEx.cfg", names)
            self.assertIn("LICENSES/NotoSansSC-OFL.txt", names)
            self.assertIn("LICENSES/MIT.txt", names)
            self.assertIn("INSTALL.txt", names)
            self.assertIn("LICENSE", names)
            self.assertIn("THIRD-PARTY-NOTICES.md", names)
            self.assertEqual(
                handle.read("BepInEx/plugins/NatsunoAtoZh/NatsunoAtoZh.dll"),
                b"fake-dll",
            )
            info = json.loads(
                handle.read("BepInEx/plugins/NatsunoAtoZh/build-info.json")
            )
            self.assertEqual(info["version"], "1.2.3")
            self.assertFalse(any(name.startswith("src/") for name in names))

    def test_package_release_dry_run_does_not_create_zip(self) -> None:
        out_dir = self.root / "out"
        archive = pkg.package_release(
            self.root, out_dir, self.root / "stage", dry_run=True
        )
        self.assertIsNone(archive)
        self.assertFalse(out_dir.exists())

    def test_bepinex_override_hash_is_checked(self) -> None:
        bad = self.root / "bad.zip"
        bad.write_bytes(b"not the archive")
        with self.assertRaises(pkg.PackageError):
            pkg.ensure_bepinex_archive(
                self.root, pkg.load_bepinex_manifest(self.root), str(bad)
            )


if __name__ == "__main__":
    unittest.main()
