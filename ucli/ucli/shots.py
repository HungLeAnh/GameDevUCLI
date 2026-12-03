"""Where screenshots land: `<temp>/ucli/shots/<yyyyMMdd-HHmmss>.<ext>`. Used by `shot` (agent) and `dev` (device)."""
from __future__ import annotations

import tempfile
from datetime import datetime
from pathlib import Path


def shot_timestamp() -> str:
    return datetime.now().strftime("%Y%m%d-%H%M%S")


def write_shot(image: bytes, extension: str = ".jpg") -> Path:
    """`<temp>/ucli/shots/<yyyyMMdd-HHmmss>.jpg`; a second shot within the same second gets a `-N` suffix."""
    folder = Path(tempfile.gettempdir()) / "ucli" / "shots"
    folder.mkdir(parents=True, exist_ok=True)
    stamp = shot_timestamp()
    path = folder / f"{stamp}{extension}"
    counter = 1
    while path.exists():
        path = folder / f"{stamp}-{counter}{extension}"
        counter += 1
    path.write_bytes(image)
    return path
