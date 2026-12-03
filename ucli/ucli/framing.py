"""Wire framing shared by the bridge (MCP for Unity) and the agent: 8-byte big-endian length + payload."""
from __future__ import annotations

import socket
import struct

HEADER = struct.Struct(">Q")
MAX_FRAME_BYTES = 64 * 1024 * 1024
MAX_HANDSHAKE_BYTES = 256


class FramingError(Exception):
    """The peer broke the framing contract (bad length, bad handshake)."""


class ConnectionClosedError(FramingError):
    """The peer went away before a handshake line or frame was complete."""


def read_handshake(sock: socket.socket) -> str:
    """Read the ASCII greeting line the server sends on connect; returns it without the newline."""
    line = bytearray()
    while len(line) < MAX_HANDSHAKE_BYTES:
        chunk = sock.recv(1)
        if not chunk:
            raise ConnectionClosedError("connection closed before the handshake line ended")
        if chunk == b"\n":
            return line.decode("ascii", errors="replace").strip()
        line += chunk
    raise FramingError("handshake line too long")


def send_frame(sock: socket.socket, payload: bytes) -> None:
    sock.sendall(HEADER.pack(len(payload)) + payload)


def recv_frame(sock: socket.socket) -> bytes:
    (length,) = HEADER.unpack(_recv_exactly(sock, HEADER.size))
    if length == 0:
        raise FramingError("zero-length frame")
    if length > MAX_FRAME_BYTES:
        raise FramingError(f"frame too large ({length} bytes)")
    return _recv_exactly(sock, length)


def _recv_exactly(sock: socket.socket, count: int) -> bytes:
    buffer = bytearray()
    while len(buffer) < count:
        chunk = sock.recv(min(65536, count - len(buffer)))
        if not chunk:
            raise ConnectionClosedError(f"connection closed mid-frame ({len(buffer)}/{count} bytes)")
        buffer += chunk
    return bytes(buffer)
