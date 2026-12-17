#!/usr/bin/env python3
"""Copy the published AAK Studio assets into the packaging project and record their version (ADR-006).

Usage: python3 studio/packaging/stage_assets.py studio/artifacts/browser
"""

from __future__ import annotations

import json
import re
import shutil
import sys
from pathlib import Path

PACKAGING = Path(__file__).resolve().parent
REPOSITORY = PACKAGING.parents[1]
MANIFEST = "aak-studio.json"


def _version(path: Path, pattern: str) -> str:
    match = re.search(pattern, path.read_text(encoding="utf-8"), re.MULTILINE)
    if not match:
        raise SystemExit(f"stage_assets: no version found in {path}")
    return match.group(1)


def versions() -> dict[str, str]:
    return {
        "kit": _version(REPOSITORY / "pyproject.toml", r'^version = "([^"]+)"'),
        "packaging": _version(PACKAGING / "pyproject.toml", r'^version = "([^"]+)"'),
        "package": _version(PACKAGING / "agentic_architecture_kit_studio" / "__init__.py", r'^__version__ = "([^"]+)"'),
    }


def stage(source: Path, target: Path | None = None) -> Path:
    found = versions()
    if len(set(found.values())) != 1:
        raise SystemExit(f"stage_assets: versions differ: {found}")
    if not (source / "index.html").is_file():
        raise SystemExit(f"stage_assets: {source} has no index.html; run dotnet publish first")
    if not any(source.glob("browser/*.wasm")):
        raise SystemExit(f"stage_assets: {source} has no WebAssembly bundle under browser/")
    destination = target or PACKAGING / "agentic_architecture_kit_studio" / "assets"
    if destination.exists():
        shutil.rmtree(destination)
    shutil.copytree(source, destination, symlinks=False, ignore=shutil.ignore_patterns("fixture-*.json"))
    (destination / MANIFEST).write_text(json.dumps({"name": "AAK Studio", "version": found["kit"]}, indent=2) + "\n", encoding="utf-8")
    return destination


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit(__doc__)
    print(stage(Path(sys.argv[1]).resolve()))
