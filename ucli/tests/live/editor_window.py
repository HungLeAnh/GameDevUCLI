"""The Unity Editor's main window, moved for a live check and put back exactly (Windows only)."""
from __future__ import annotations

import ctypes
from contextlib import contextmanager
from ctypes import wintypes
from typing import Iterator

from tests.live.golden_state import foreground_window

SW_SHOWMINNOACTIVE = 7
VK_F24 = 0x87  # a key nothing is bound to
KEYEVENTF_KEYUP = 0x2


class WindowPlacement(ctypes.Structure):
    _fields_ = [("length", wintypes.UINT), ("flags", wintypes.UINT), ("showCmd", wintypes.UINT),
                ("ptMinPosition", wintypes.POINT), ("ptMaxPosition", wintypes.POINT),
                ("rcNormalPosition", wintypes.RECT)]


def main_window_of(pid: int) -> int | None:
    """The visible top-level window of process `pid` whose title names Unity (the Editor's main window)."""
    user32 = ctypes.windll.user32
    found: list[int] = []

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def visit(hwnd, _):
        owner = wintypes.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(owner))
        if owner.value == pid and user32.IsWindowVisible(hwnd) and "Unity" in _title(hwnd):
            found.append(hwnd)
            return False
        return True
    user32.EnumWindows(visit, 0)
    return found[0] if found else None


def _title(hwnd: int) -> str:
    buffer = ctypes.create_unicode_buffer(512)
    ctypes.windll.user32.GetWindowTextW(hwnd, buffer, len(buffer))
    return buffer.value


@contextmanager
def minimised(pid: int) -> Iterator[None]:
    """Minimises the Editor without activating it; afterwards restores its placement and the OS focus."""
    user32 = ctypes.windll.user32
    window = main_window_of(pid)
    if window is None:
        raise RuntimeError(f"no Unity main window for pid {pid}")
    placement = WindowPlacement(length=ctypes.sizeof(WindowPlacement))
    if not user32.GetWindowPlacement(window, ctypes.byref(placement)):
        raise RuntimeError("cannot read the Editor window's placement")
    focused = foreground_window()
    user32.ShowWindow(window, SW_SHOWMINNOACTIVE)
    try:
        yield
    finally:
        user32.SetWindowPlacement(window, ctypes.byref(placement))  # this activates the Editor
        if focused:
            give_focus_to(focused)


def give_focus_to(window: int) -> None:
    """Windows lets a process move the OS focus only right after it sent input: a tap of an unbound key is that input."""
    user32 = ctypes.windll.user32
    user32.keybd_event(VK_F24, 0, 0, 0)
    user32.keybd_event(VK_F24, 0, KEYEVENTF_KEYUP, 0)
    user32.SetForegroundWindow(window)
