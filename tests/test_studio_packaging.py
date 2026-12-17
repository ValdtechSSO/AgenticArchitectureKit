"""AAK Studio assets distribution (ADR-006): matching versions, staged assets, and refusal of a mismatch."""

from __future__ import annotations

import importlib
import importlib.util
import json
import re
import sys
import tempfile
import unittest
from pathlib import Path

REPOSITORY_ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(REPOSITORY_ROOT / "src"))

from agentic_architecture_kit import __version__  # noqa: E402
from agentic_architecture_kit.studio_cli import resolve_assets  # noqa: E402

# Loaded by path: putting studio/packaging on sys.path would also expose a locally staged assets package.
_spec = importlib.util.spec_from_file_location("stage_assets", REPOSITORY_ROOT / "studio" / "packaging" / "stage_assets.py")
stage_assets = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(stage_assets)

PACKAGE = "agentic_architecture_kit_studio"


def _published(base: Path, version: str | None = None) -> Path:
    assets = base / "published"
    (assets / "browser").mkdir(parents=True)
    (assets / "index.html").write_text("<!doctype html>", encoding="utf-8")
    (assets / "browser" / "AakStudio.Browser.wasm").write_bytes(b"\0asm")
    if version is not None:
        (assets / "aak-studio.json").write_text(json.dumps({"version": version}), encoding="utf-8")
    return assets


class StudioPackagingTests(unittest.TestCase):
    def setUp(self) -> None:
        self.directory = tempfile.TemporaryDirectory()
        self.base = Path(self.directory.name)
        self._forget_package()

    def tearDown(self) -> None:
        self._forget_package()
        self.directory.cleanup()

    def _forget_package(self) -> None:
        sys.modules.pop(PACKAGE, None)
        sys.path[:] = [entry for entry in sys.path if not entry.startswith(str(getattr(self, "base", "\0")))]
        importlib.invalidate_caches()

    def _install(self, version: str, with_assets: bool = True) -> None:
        site = self.base / "site"
        package = site / PACKAGE
        package.mkdir(parents=True)
        source = (REPOSITORY_ROOT / "studio/packaging" / PACKAGE / "__init__.py").read_text(encoding="utf-8")
        (package / "__init__.py").write_text(re.sub(r'__version__ = "[^"]+"', f'__version__ = "{version}"', source), encoding="utf-8")
        if with_assets:
            stage_assets.stage(_published(self.base), package / "assets")
            if version != __version__:
                (package / "assets" / "aak-studio.json").write_text(json.dumps({"version": version}), encoding="utf-8")
        sys.path.insert(0, str(site))
        importlib.invalidate_caches()

    def test_kit_packaging_and_extra_share_one_version(self) -> None:
        found = stage_assets.versions()
        self.assertEqual({__version__}, set(found.values()), found)
        pyproject = (REPOSITORY_ROOT / "pyproject.toml").read_text(encoding="utf-8")
        self.assertIn(f'ui = ["agentic-architecture-kit-studio=={__version__}"]', pyproject)

    def test_staging_copies_the_published_assets_and_records_their_version(self) -> None:
        target = stage_assets.stage(_published(self.base), self.base / "staged")
        self.assertTrue((target / "index.html").is_file())
        self.assertTrue((target / "browser" / "AakStudio.Browser.wasm").is_file())
        self.assertEqual(__version__, json.loads((target / "aak-studio.json").read_text(encoding="utf-8"))["version"])

    def test_staging_refuses_an_unpublished_directory(self) -> None:
        empty = self.base / "empty"
        empty.mkdir()
        with self.assertRaises(SystemExit):
            stage_assets.stage(empty, self.base / "staged")

    def test_installed_assets_of_the_same_version_are_served(self) -> None:
        self._install(__version__)
        path, problem = resolve_assets(None)
        self.assertIsNone(problem)
        self.assertEqual((self.base / "site" / PACKAGE / "assets").resolve(), path)

    def test_installed_assets_of_another_version_are_refused(self) -> None:
        self._install("0.0.1")
        path, problem = resolve_assets(None)
        self.assertIsNone(path)
        self.assertIn(f'agentic-architecture-kit[ui]=={__version__}', problem)
        self.assertIn("0.0.1", problem)

    def test_an_installation_without_assets_is_reported(self) -> None:
        self._install(__version__, with_assets=False)
        path, problem = resolve_assets(None)
        self.assertIsNone(path)
        self.assertIn("without its assets", problem)

    def test_missing_distribution_names_the_install_command(self) -> None:
        path, problem = resolve_assets(None)
        self.assertIsNone(path)
        self.assertIn('pip install "agentic-architecture-kit[ui]', problem)

    def test_an_assets_directory_for_another_version_is_refused(self) -> None:
        path, problem = resolve_assets(str(_published(self.base, "9.9.9")))
        self.assertIsNone(path)
        self.assertIn("9.9.9", problem)

        other = self.base / "other"
        other.mkdir()
        same, problem = resolve_assets(str(stage_assets.stage(_published(other), other / "staged")))
        self.assertIsNone(problem)
        self.assertIsNotNone(same)


if __name__ == "__main__":
    unittest.main()
