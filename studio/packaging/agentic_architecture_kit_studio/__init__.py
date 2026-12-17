"""Published AAK Studio browser assets for `aak studio` (ADR-006). This package only locates its files."""

from __future__ import annotations

from pathlib import Path

__version__ = "0.5.0"


def assets() -> Path:
    """The directory that holds index.html and the WebAssembly bundle."""
    return Path(__file__).resolve().parent / "assets"
