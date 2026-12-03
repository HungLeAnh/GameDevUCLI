import socket
import struct

import pytest

from ucli import framing


@pytest.fixture
def pair():
    a, b = socket.socketpair()
    yield a, b
    a.close()
    b.close()


def test_frame_round_trips_utf8_payload(pair):
    a, b = pair
    payload = '{"type":"ping","note":"héllo"}'.encode("utf-8")
    framing.send_frame(a, payload)
    assert framing.recv_frame(b) == payload


def test_frame_header_is_eight_byte_big_endian_length(pair):
    a, b = pair
    framing.send_frame(a, b"abc")
    assert b.recv(11) == struct.pack(">Q", 3) + b"abc"


def test_recv_frame_rejects_zero_length_frame(pair):
    a, b = pair
    a.sendall(struct.pack(">Q", 0))
    with pytest.raises(framing.FramingError, match="zero-length"):
        framing.recv_frame(b)


def test_recv_frame_rejects_absurd_length(pair):
    a, b = pair
    a.sendall(struct.pack(">Q", 1 << 40))
    with pytest.raises(framing.FramingError, match="too large"):
        framing.recv_frame(b)


def test_recv_frame_reassembles_a_frame_arriving_in_pieces(pair):
    a, b = pair
    body = b"x" * 1000
    wire = struct.pack(">Q", len(body)) + body
    for start in range(0, len(wire), 7):
        a.sendall(wire[start:start + 7])
    assert framing.recv_frame(b) == body


def test_recv_frame_fails_when_peer_closes_mid_frame(pair):
    a, b = pair
    a.sendall(struct.pack(">Q", 100) + b"short")
    a.close()
    with pytest.raises(framing.FramingError, match="closed"):
        framing.recv_frame(b)


def test_read_handshake_returns_the_welcome_line_without_newline(pair):
    a, b = pair
    a.sendall(b"WELCOME UNITY-MCP 1 FRAMING=1\n")
    assert framing.read_handshake(b) == "WELCOME UNITY-MCP 1 FRAMING=1"


def test_read_handshake_fails_when_peer_closes_before_newline(pair):
    a, b = pair
    a.sendall(b"WELC")
    a.close()
    with pytest.raises(framing.FramingError):
        framing.read_handshake(b)
