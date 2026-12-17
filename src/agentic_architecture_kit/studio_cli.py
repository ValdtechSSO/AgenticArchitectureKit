"""`aak studio`: serve AAK Studio for one repository on a loopback address (ADR-004, ADR-005)."""

from __future__ import annotations

import argparse
import errno
import os
import signal
import sys
import threading
from pathlib import Path

from .studio_server import DEFAULT_TIMEOUT_SECONDS, StudioServer, StudioSession

# The same port on every launch keeps the page's origin, and so its browser storage, stable for a repository.
DEFAULT_PORT = 8735
ASSETS_ENVIRONMENT = "AAK_STUDIO_ASSETS"


def _parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        prog="aak studio",
        description="Serve AAK Studio on a loopback address and run AAK on one repository from the browser.",
    )
    parser.add_argument("--root", default=".", help="Repository to validate (default: current directory).")
    parser.add_argument(
        "--assets",
        help=f"Directory of the published AAK Studio assets (default: ${ASSETS_ENVIRONMENT}).",
    )
    ports = parser.add_mutually_exclusive_group()
    ports.add_argument("--port", type=int, default=DEFAULT_PORT, help=f"Stable loopback port (default: {DEFAULT_PORT}).")
    ports.add_argument(
        "--temporary",
        action="store_true",
        help="Use a free port chosen by the system. Data the page keeps in the browser does not carry over to later sessions.",
    )
    parser.add_argument(
        "--timeout",
        type=float,
        default=DEFAULT_TIMEOUT_SECONDS,
        help=f"Seconds a validation may run before it is stopped (default: {int(DEFAULT_TIMEOUT_SECONDS)}).",
    )
    return parser


def _assets(value: str | None) -> Path | None:
    candidate = value or os.environ.get(ASSETS_ENVIRONMENT)
    if not candidate:
        return None
    path = Path(candidate).expanduser().resolve()
    return path if (path / "index.html").is_file() else None


def create_server(root: Path, assets: Path, port: int, timeout: float = DEFAULT_TIMEOUT_SECONDS) -> StudioServer:
    return StudioServer(("127.0.0.1", port), StudioSession(root, assets, timeout))


def run(arguments: list[str] | None = None) -> int:
    args = _parser().parse_args(arguments)
    root = Path(args.root).expanduser().resolve()
    if not root.is_dir():
        print(f"aak studio: the repository root does not exist: {root}", file=sys.stderr)
        return 2
    assets = _assets(args.assets)
    if assets is None:
        print(
            "aak studio: the AAK Studio assets were not found. Publish them with "
            "`dotnet publish studio/src/Hosts/Browser -c Release -o studio/artifacts/browser` from a kit checkout, "
            f"then pass `--assets studio/artifacts/browser` or set {ASSETS_ENVIRONMENT}.",
            file=sys.stderr,
        )
        return 2
    if args.timeout <= 0:
        print("aak studio: --timeout must be a positive number of seconds.", file=sys.stderr)
        return 2
    port = 0 if args.temporary else args.port
    if not 0 <= port <= 65535:
        print("aak studio: --port must be between 1 and 65535.", file=sys.stderr)
        return 2

    try:
        server = create_server(root, assets, port, args.timeout)
    except OSError as error:
        if error.errno in (errno.EADDRINUSE, errno.EACCES):
            print(
                f"aak studio: port {port} is not available. Stop the program using it, choose another with --port, "
                "or start a temporary session with --temporary (data the page keeps in the browser will not carry over).",
                file=sys.stderr,
            )
            return 2
        raise

    session = server.session
    # The secret travels in the fragment, which the browser never sends to a server or writes to its history requests.
    print(f"AAK Studio for {root}", flush=True)
    print(f"Open {server.url}#session={session.secret}", flush=True)
    if args.temporary:
        print("Temporary session: data the page keeps in the browser will not carry over to later sessions.", flush=True)
    print("Press Ctrl+C to stop.", flush=True)

    stopped = threading.Event()

    def stop(*_: object) -> None:
        if not stopped.is_set():
            stopped.set()
            threading.Thread(target=server.shutdown, daemon=True).start()

    previous = signal.signal(signal.SIGTERM, stop)
    try:
        server.serve_forever(poll_interval=0.2)
    except KeyboardInterrupt:
        pass
    finally:
        signal.signal(signal.SIGTERM, previous)
        session.shutdown()
        server.server_close()
        print("AAK Studio stopped.", flush=True)
    return 0
