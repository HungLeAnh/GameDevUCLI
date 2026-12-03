"""Slice 8: the `dev` group, adb discovery / selection / forward / logcat, and `-d` routing of agent commands.
No real adb ever runs: `adb.run` is replaced by FakeAdb."""
import json
import struct
import subprocess
import zlib

import pytest

from tests.fakes import FakeAgent
from ucli import adb, agent, cli, editors, project
from ucli.adb import Device
from ucli.context import UcliError
from ucli.groups.dev import agent_define_code

TWO_DEVICES = """List of devices attached
R58M12345A             device usb:1-1 product:o1sxeea model:SM_G991B device:o1s transport_id:2
emulator-5554          device product:sdk_gphone model:sdk_gphone64 device:emu64 transport_id:1
"""
ONE_DEVICE = "* daemon started successfully\nList of devices attached\nR58M12345A device usb:1-1 model:SM_G991B transport_id:2\n"
NO_DEVICE = "List of devices attached\n\n"
UNAUTHORIZED = "List of devices attached\nR58M12345A unauthorized usb:1-1 transport_id:3\n"

LOG_LINES = [
    "--------- beginning of main",
    "12-03 10:00:01.100  1234  1250 I Unity   : first",
    "12-03 10:00:02.200  1234  1250 E Unity   : NullReferenceException in Shop",
    "12-03 10:00:03.300  1234  1234 E AndroidRuntime: FATAL EXCEPTION: main",
]


REAL_RUN = adb.run  # captured before any test replaces it


def completed(stdout="", returncode=0, stderr=""):
    out = stdout if isinstance(stdout, bytes) else stdout.encode()
    return subprocess.CompletedProcess([], returncode, out, stderr.encode())


class FakeAdb:
    """Scripted `adb.run`: replies keyed by the first words of the command; records every call."""

    def __init__(self):
        self.calls: list[tuple[list[str], str | None]] = []
        self.replies: dict[tuple, object] = {}

    def reply(self, *prefix, stdout="", returncode=0, stderr=""):
        self.replies[prefix] = completed(stdout, returncode, stderr)

    def __call__(self, args, serial=None, timeout=30.0):
        self.calls.append((list(args), serial))
        for length in range(len(args), 0, -1):
            hit = self.replies.get(tuple(args[:length]))
            if hit is not None:
                return hit
        return completed()

    def commands(self, first):
        return [args for args, _ in self.calls if args[0] == first]


@pytest.fixture(autouse=True)
def fake_adb(monkeypatch):
    fake = FakeAdb()
    monkeypatch.setattr(adb, "run", fake)
    return fake


def run(capsys, *argv):
    code = cli.main(list(argv))
    return code, capsys.readouterr().out


# ---- find_adb: PATH -> ANDROID_HOME/ANDROID_SDK_ROOT -> project Editor's Android module ----------

def touch(path):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(b"")
    return path


@pytest.fixture
def adb_world(tmp_path, monkeypatch):
    """Every adb source empty; tests fill in the ones they need."""
    hub = tmp_path / "hub"
    hub.mkdir()
    monkeypatch.setattr(editors, "DEFAULT_HUB_EDITOR_DIR", hub)
    monkeypatch.setattr(adb.shutil, "which", lambda name: None)
    for name in adb.ANDROID_SDK_ENV_VARS + ("APPDATA",):
        monkeypatch.delenv(name, raising=False)
    root = tmp_path / "Game"
    (root / "ProjectSettings").mkdir(parents=True)
    (root / "ProjectSettings" / "ProjectVersion.txt").write_text("m_EditorVersion: 2022.3.62f3\n", encoding="utf-8")
    editor_adb = touch(hub / "2022.3.62f3" / "Editor" / adb.EDITOR_ADB_SUBPATH / adb.adb_filename())
    return {"root": root, "hub": hub, "editor_adb": editor_adb, "tmp": tmp_path}


def test_find_adb_prefers_path(adb_world, monkeypatch):
    on_path = touch(adb_world["tmp"] / "bin" / adb.adb_filename())
    monkeypatch.setattr(adb.shutil, "which", lambda name: str(on_path))
    assert adb.find_adb(adb_world["root"]) == on_path


def test_find_adb_uses_android_home_before_the_editor(adb_world, monkeypatch):
    sdk = adb_world["tmp"] / "sdk"
    touch(sdk / "platform-tools" / adb.adb_filename())
    monkeypatch.setenv("ANDROID_HOME", str(sdk))
    assert adb.find_adb(adb_world["root"]) == sdk / "platform-tools" / adb.adb_filename()


def test_find_adb_reads_android_sdk_root_when_android_home_is_absent(adb_world, monkeypatch):
    sdk = adb_world["tmp"] / "sdk2"
    touch(sdk / "platform-tools" / adb.adb_filename())
    monkeypatch.setenv("ANDROID_SDK_ROOT", str(sdk))
    assert adb.find_adb(adb_world["root"]).parent.parent == sdk


def test_find_adb_falls_back_to_the_editor_that_matches_the_project_version(adb_world):
    touch(adb_world["hub"] / "6000.0.1f1" / "Editor" / adb.EDITOR_ADB_SUBPATH / adb.adb_filename())
    assert adb.find_adb(adb_world["root"]) == adb_world["editor_adb"]


def test_find_adb_skips_an_android_home_without_adb(adb_world, monkeypatch):
    monkeypatch.setenv("ANDROID_HOME", str(adb_world["tmp"] / "empty-sdk"))
    assert adb.find_adb(adb_world["root"]) == adb_world["editor_adb"]


def test_find_adb_fails_with_exit_3_when_nothing_has_it(adb_world):
    adb_world["editor_adb"].unlink()
    with pytest.raises(UcliError) as raised:
        adb.find_adb(adb_world["root"])
    assert raised.value.exit_code == 3


def test_installed_editors_include_hubs_secondary_install_folder(adb_world, monkeypatch):
    secondary = adb_world["tmp"] / "second"
    (secondary / "2021.3.1f1" / "Editor").mkdir(parents=True)
    appdata = adb_world["tmp"] / "appdata"
    (appdata / "UnityHub").mkdir(parents=True)
    (appdata / "UnityHub" / "secondaryInstallPath.json").write_text(json.dumps(str(secondary)), encoding="utf-8")
    monkeypatch.setenv("APPDATA", str(appdata))
    found = editors.installed_editors()
    assert set(found) == {"2022.3.62f3", "2021.3.1f1"}
    assert found["2021.3.1f1"] == secondary / "2021.3.1f1" / "Editor"


def test_project_editor_version_comes_from_project_version_txt(adb_world):
    assert editors.project_editor_version(adb_world["root"]) == "2022.3.62f3"
    assert editors.project_editor_version(adb_world["tmp"] / "nowhere") is None


# ---- applicationIdentifier ---------------------------------------------------------------------

PROJECT_SETTINGS = """PlayerSettings:
  androidMaxAspectRatio: 2.1
  applicationIdentifier:
    Android: com.example.some.game
    Standalone: unity.DefaultCompany.Trunk
    iPhone: com.example.ios
  buildNumber:
    Android: 12
"""


def test_android_package_is_read_from_the_application_identifier_block(tmp_path):
    (tmp_path / "ProjectSettings").mkdir()
    (tmp_path / "ProjectSettings" / "ProjectSettings.asset").write_text(PROJECT_SETTINGS, encoding="utf-8")
    assert project.android_package(tmp_path) == "com.example.some.game"


def test_android_package_ignores_an_android_entry_of_another_block(tmp_path):
    (tmp_path / "ProjectSettings").mkdir()
    text = "PlayerSettings:\n  applicationIdentifier:\n    iPhone: com.example.ios\n  buildNumber:\n    Android: 12\n"
    (tmp_path / "ProjectSettings" / "ProjectSettings.asset").write_text(text, encoding="utf-8")
    assert project.android_package(tmp_path) is None


# ---- adb devices -l ----------------------------------------------------------------------------

def test_parse_devices_reads_serial_state_and_details():
    found = adb.parse_devices(TWO_DEVICES)
    assert [d.serial for d in found] == ["R58M12345A", "emulator-5554"]
    assert found[0].state == "device"
    assert "model:SM_G991B" in found[0].details


def test_parse_devices_skips_daemon_notices_and_blank_output():
    assert [d.serial for d in adb.parse_devices(ONE_DEVICE)] == ["R58M12345A"]
    assert adb.parse_devices(NO_DEVICE) == []


def test_dev_devices_prints_one_line_per_device(fake_adb, fake_project, capsys):
    fake_adb.reply("devices", stdout=TWO_DEVICES)
    code, out = run(capsys, "dev", "devices")
    assert code == 0
    assert out.splitlines()[0].startswith("R58M12345A device")
    assert len(out.splitlines()) == 2


def test_dev_devices_says_so_when_none_is_connected(fake_adb, fake_project, capsys):
    fake_adb.reply("devices", stdout=NO_DEVICE)
    assert run(capsys, "dev", "devices") == (0, "no devices\n")


# ---- serial selection --------------------------------------------------------------------------

def devices_of(text):
    return adb.parse_devices(text)


def test_select_serial_takes_the_only_ready_device():
    assert adb.select_serial(None, devices_of(ONE_DEVICE)) == "R58M12345A"


def test_select_serial_takes_the_named_device_among_several():
    assert adb.select_serial("emulator-5554", devices_of(TWO_DEVICES)) == "emulator-5554"


def test_select_serial_refuses_several_devices_and_lists_them():
    with pytest.raises(UcliError) as raised:
        adb.select_serial(None, devices_of(TWO_DEVICES))
    assert raised.value.exit_code == 2
    assert len(raised.value.details) == 2


def test_select_serial_errors_when_nothing_is_connected():
    with pytest.raises(UcliError) as raised:
        adb.select_serial(None, [])
    assert raised.value.exit_code == 3


def test_select_serial_refuses_an_unauthorized_device():
    with pytest.raises(UcliError, match="unauthorized"):
        adb.select_serial("R58M12345A", devices_of(UNAUTHORIZED))


def test_select_serial_ignores_unauthorized_devices_when_choosing_implicitly():
    with pytest.raises(UcliError, match="no device connected"):
        adb.select_serial(None, devices_of(UNAUTHORIZED))


def test_select_serial_rejects_an_unknown_serial():
    with pytest.raises(UcliError, match="not connected"):
        adb.select_serial("nope", devices_of(ONE_DEVICE))


# ---- forward -----------------------------------------------------------------------------------

def test_ensure_forward_adds_the_forward_when_missing(fake_adb):
    fake_adb.reply("forward", "--list", stdout="")
    adb.ensure_forward("R58M12345A", 17777, 7777)
    assert (["forward", "tcp:17777", "tcp:7777"], "R58M12345A") in fake_adb.calls


def test_ensure_forward_does_nothing_when_the_serial_already_has_it(fake_adb):
    fake_adb.reply("forward", "--list", stdout="R58M12345A tcp:17777 tcp:7777\n")
    adb.ensure_forward("R58M12345A", 17777, 7777)
    assert fake_adb.commands("forward") == [["forward", "--list"]]


def test_ensure_forward_moves_the_port_when_another_serial_owns_it(fake_adb):
    fake_adb.reply("forward", "--list", stdout="emulator-5554 tcp:17777 tcp:7777\n")
    adb.ensure_forward("R58M12345A", 17777, 7777)
    assert (["forward", "tcp:17777", "tcp:7777"], "R58M12345A") in fake_adb.calls


def test_a_failing_adb_call_becomes_a_one_line_error(fake_adb):
    fake_adb.reply("forward", returncode=1, stderr="error: closed\n")
    with pytest.raises(UcliError, match="adb forward failed: error: closed"):
        adb.ensure_forward("R58M12345A", 17777, 7777)


def test_dev_forward_reports_the_mapping(fake_adb, fake_project, capsys):
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    code, out = run(capsys, "dev", "forward")
    assert (code, out) == (0, "R58M12345A: tcp:17777 -> tcp:7777\n")


# ---- logcat ------------------------------------------------------------------------------------

def test_logcat_without_a_cursor_reads_the_tail_filtered_by_tag(fake_adb):
    fake_adb.reply("logcat", stdout="\n".join(LOG_LINES))
    lines = adb.logcat("R58M12345A", None, ["Unity", "CRASH"])
    args, serial = fake_adb.calls[-1]
    assert serial == "R58M12345A"
    assert args == ["logcat", "-d", "-v", "threadtime", "-t", "500", "Unity:V", "CRASH:V", "*:S"]
    assert lines == LOG_LINES[1:]  # the buffer header is dropped


def test_logcat_with_a_cursor_asks_since_that_timestamp_and_drops_the_already_seen_line(fake_adb):
    fake_adb.reply("logcat", stdout="\n".join(LOG_LINES))
    lines = adb.logcat("R58M12345A", "12-03 10:00:02.200", ["Unity"])
    assert fake_adb.calls[-1][0][4:6] == ["-T", "12-03 10:00:02.200"]
    assert lines == [LOG_LINES[1], LOG_LINES[3]]


def test_dev_log_prints_the_last_n_lines(fake_adb, fake_project, capsys):
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    fake_adb.reply("logcat", stdout="\n".join(LOG_LINES))
    code, out = run(capsys, "dev", "log", "--lines", "2")
    assert code == 0
    assert out.splitlines() == LOG_LINES[2:]


def test_dev_log_grep_filters_with_a_regex(fake_adb, fake_project, capsys):
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    fake_adb.reply("logcat", stdout="\n".join(LOG_LINES))
    code, out = run(capsys, "dev", "log", "--grep", "Null.*Shop")
    assert out.splitlines() == [LOG_LINES[2]]


def test_dev_log_crash_asks_only_for_the_crash_tags(fake_adb, fake_project, capsys):
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    fake_adb.reply("logcat", stdout=LOG_LINES[3])
    run(capsys, "dev", "log", "--crash")
    filters = fake_adb.commands("logcat")[-1][6:]
    assert filters == ["CRASH:V", "AndroidRuntime:V", "DEBUG:V", "libc:V", "*:S"]


def test_dev_log_new_keeps_a_cursor_per_device(fake_adb, fake_project, capsys):
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    fake_adb.reply("logcat", stdout="\n".join(LOG_LINES))
    run(capsys, "dev", "log", "--new")
    first = fake_adb.commands("logcat")[-1]
    assert first[4:6] == ["-t", "500"]
    fake_adb.reply("logcat", stdout="\n".join(LOG_LINES[3:] + ["12-03 10:00:04.400  1  1 I Unity   : later"]))
    code, out = run(capsys, "dev", "log", "--new")
    second = fake_adb.commands("logcat")[-1]
    assert second[4:6] == ["-T", "12-03 10:00:03.300"]
    assert out.splitlines() == ["12-03 10:00:04.400  1  1 I Unity   : later"]


def test_dev_log_new_says_so_when_nothing_arrived_and_keeps_the_cursor(fake_adb, fake_project, capsys, state_home):
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    fake_adb.reply("logcat", stdout="\n".join(LOG_LINES))
    run(capsys, "dev", "log", "--new")
    fake_adb.reply("logcat", stdout=LOG_LINES[3])
    code, out = run(capsys, "dev", "log", "--new")
    assert out == "no new log lines\n"
    code, _ = run(capsys, "dev", "log", "--new")
    assert fake_adb.commands("logcat")[-1][4:6] == ["-T", "12-03 10:00:03.300"]


def test_dev_log_without_new_does_not_move_the_cursor(fake_adb, fake_project, capsys):
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    fake_adb.reply("logcat", stdout="\n".join(LOG_LINES))
    run(capsys, "dev", "log")
    run(capsys, "dev", "log", "--new")
    assert fake_adb.commands("logcat")[-1][4:6] == ["-t", "500"]


def test_dev_log_rejects_an_invalid_regex(fake_adb, fake_project, capsys):
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    code, out = run(capsys, "dev", "log", "--grep", "(")
    assert code == 2
    assert out.startswith("error: --grep")


# ---- install / launch / stop / shell / shot ------------------------------------------------------

def test_dev_install_passes_the_apk_and_replace_flag(fake_adb, fake_project, capsys):
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    code, out = run(capsys, "dev", "install", "game.apk", "--replace")
    assert code == 0
    assert (["install", "-r", "game.apk"], "R58M12345A") in fake_adb.calls


def test_dev_launch_defaults_to_the_projects_android_application_identifier(fake_adb, fake_project, capsys):
    (fake_project.root / "ProjectSettings" / "ProjectSettings.asset").write_text(PROJECT_SETTINGS, encoding="utf-8")
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    code, out = run(capsys, "dev", "launch")
    assert (code, out) == (0, "launched com.example.some.game\n")
    shell = fake_adb.commands("shell")[0]
    assert shell[:4] == ["shell", "monkey", "-p", "com.example.some.game"]


def test_dev_launch_pkg_overrides_the_default(fake_adb, fake_project, capsys):
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    code, out = run(capsys, "dev", "launch", "--pkg", "com.other.app")
    assert out == "launched com.other.app\n"


def test_dev_launch_without_any_package_is_a_usage_error(fake_adb, fake_project, capsys):
    code, out = run(capsys, "dev", "launch")
    assert code == 2
    assert "--pkg" in out


def test_dev_launch_reports_an_app_that_is_not_installed(fake_adb, fake_project, capsys):
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    fake_adb.reply("shell", stdout="** No activities found to run, monkey aborted.\n")
    code, out = run(capsys, "dev", "launch", "--pkg", "com.other.app")
    assert code == 1
    assert "no launchable activity" in out


def test_dev_stop_force_stops_the_package(fake_adb, fake_project, capsys):
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    code, out = run(capsys, "dev", "stop", "--pkg", "com.other.app")
    assert (code, out) == (0, "stopped com.other.app\n")
    assert fake_adb.commands("shell")[0] == ["shell", "am", "force-stop", "com.other.app"]


def test_dev_shell_passes_a_quoted_command_through(fake_adb, fake_project, capsys):
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    fake_adb.reply("shell", stdout="package:com.a\npackage:com.b\n")
    code, out = run(capsys, "dev", "shell", "pm list packages -3")
    assert out == "package:com.a\npackage:com.b\n"
    assert fake_adb.commands("shell")[0] == ["shell", "pm", "list", "packages", "-3"]


PNG_SIGNATURE = bytes([0x89]) + b"PNG" + bytes([13, 10, 26, 10])


def png(width, height):
    header = struct.pack(">II", width, height) + b"\x08\x06\x00\x00\x00"
    ihdr = struct.pack(">I", 13) + b"IHDR" + header + struct.pack(">I", zlib.crc32(b"IHDR" + header))
    return PNG_SIGNATURE + ihdr


def adb_png_signature():
    return b"\x89PNG\r\n\x1a\n"


def test_dev_shot_saves_the_png_and_prints_path_size_and_bytes(fake_adb, fake_project, capsys):
    image = png(1080, 2400)
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    fake_adb.reply("exec-out", stdout=image)
    code, out = run(capsys, "dev", "shot")
    path, size, length = out.split()
    assert (code, size, int(length)) == (0, "1080x2400", len(image))
    assert path.endswith(".png")
    assert open(path, "rb").read() == image
    assert fake_adb.commands("exec-out")[0] == ["exec-out", "screencap", "-p"]


def test_dev_shot_refuses_output_that_is_not_a_png(fake_adb, fake_project, capsys):
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    fake_adb.reply("exec-out", stdout=b"garbage")
    code, out = run(capsys, "dev", "shot")
    assert code == 1


def test_dev_commands_with_several_devices_demand_a_serial(fake_adb, fake_project, capsys):
    fake_adb.reply("devices", stdout=TWO_DEVICES)
    code, out = run(capsys, "dev", "stop", "--pkg", "x")
    assert code == 2
    assert out.splitlines()[0] == "error: several devices connected; choose one with -d SERIAL"
    code, out = run(capsys, "-d", "emulator-5554", "dev", "stop", "--pkg", "x")
    assert code == 0
    assert (["shell", "am", "force-stop", "x"], "emulator-5554") in fake_adb.calls


# ---- agent-define ------------------------------------------------------------------------------

def test_agent_define_on_sends_code_that_only_adds_ucli_agent(fake_project, capsys):
    fake_project.bridge.respond("execute_code", {"result": "DEVELOPMENT_BUILD;FOO;UCLI_AGENT"})
    code, out = run(capsys, "dev", "agent-define", "on")
    sent = fake_project.bridge.requests_of("execute_code")[0]
    assert code == 0
    assert "BuildTargetGroup.Android" in sent["code"]
    assert 'symbols.Add("UCLI_AGENT")' in sent["code"]
    assert "RemoveAll" not in sent["code"]
    assert out.splitlines()[:2] == ["UCLI_AGENT on", "Android defines: DEVELOPMENT_BUILD;FOO;UCLI_AGENT"]
    assert len(out.splitlines()) == 3
    assert "release" in out.splitlines()[2] and "Development" in out.splitlines()[2]


def test_agent_define_off_sends_code_that_only_removes_ucli_agent(fake_project, capsys):
    fake_project.bridge.respond("execute_code", {"result": "DEVELOPMENT_BUILD;FOO"})
    code, out = run(capsys, "dev", "agent-define", "off")
    sent = fake_project.bridge.requests_of("execute_code")[0]["code"]
    assert 'RemoveAll(s => s == "UCLI_AGENT")' in sent
    assert ".Add(" not in sent
    assert out.splitlines()[-1] == "Android defines: DEVELOPMENT_BUILD;FOO"
    assert "release" not in out


def test_agent_define_code_never_names_any_other_define_and_skips_a_no_op_write():
    for enable in (True, False):
        code = agent_define_code(enable)
        assert "DEVELOPMENT_BUILD" not in code
        assert code.count("SetScriptingDefineSymbolsForGroup") == 1
        assert "if (changed)" in code


def test_agent_define_rejects_anything_but_on_or_off(fake_project, capsys):
    code, out = run(capsys, "dev", "agent-define", "maybe")
    assert code == 2


# ---- -d routing of agent commands --------------------------------------------------------------

@pytest.fixture
def device_agent(fake_project, state_home, monkeypatch, fake_adb):
    """A FakeAgent standing in for the device's agent behind the forward; the dev build announced its token
    in logcat (the project has no ProjectSettings, so no package id: logcat is the only source)."""
    with FakeAgent(state_dir=state_home / "unused", project_hash="x") as fake:
        monkeypatch.setattr(agent, "DEVICE_LOCAL_PORT", fake.port)
        fake_adb.reply("logcat", "-d", "-s", "Unity", stdout=token_log_line(fake.token))
        yield fake


def token_log_line(token, port=7777):
    return f"12-03 10:00:00.000  4242  4300 I Unity   : UCLI-AGENT token={token} port={port}\n"


def test_d_routes_an_agent_command_through_the_forward_to_the_device_agent(device_agent, fake_adb, capsys):
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    fake_adb.reply("forward", "--list", stdout="")
    device_agent.respond("ui", {"text": "#1 [b] Btn_Play", "count": 1})
    code, out = run(capsys, "-d", "ui")
    assert (code, out) == (0, "#1 [b] Btn_Play\n")
    assert (["forward", f"tcp:{device_agent.port}", "tcp:7777"], "R58M12345A") in fake_adb.calls


def test_d_with_a_serial_picks_that_device(device_agent, fake_adb, capsys):
    fake_adb.reply("devices", stdout=TWO_DEVICES)
    fake_adb.reply("forward", "--list", stdout="")
    device_agent.respond("ui", {"text": "x"})
    code, out = run(capsys, "-d", "emulator-5554", "ui")
    assert code == 0
    assert any(serial == "emulator-5554" for args, serial in fake_adb.calls if args[:1] == ["forward"] and "--list" not in args)


def test_ucli_target_device_env_routes_to_the_device_too(device_agent, fake_adb, capsys, monkeypatch):
    monkeypatch.setenv("UCLI_TARGET", "device")
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    device_agent.respond("ui", {"text": "x"})
    assert run(capsys, "ui")[0] == 0


def test_d_with_several_devices_and_no_serial_lists_them(device_agent, fake_adb, capsys):
    fake_adb.reply("devices", stdout=TWO_DEVICES)
    code, out = run(capsys, "-d", "ui")
    assert code == 2
    assert "several devices" in out
    assert "emulator-5554" in out


def test_d_without_an_agent_on_the_device_exits_3_with_the_build_hint(fake_project, fake_adb, monkeypatch, capsys):
    monkeypatch.setattr(agent, "DEVICE_LOCAL_PORT", 1)  # nothing listens: the forward leads nowhere
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    code, out = run(capsys, "-d", "ui")
    assert code == 3
    assert out.splitlines()[0] == "error: no ucli agent on device (build with UCLI_AGENT define)"


def test_d_with_no_device_connected_exits_3(fake_project, fake_adb, capsys):
    fake_adb.reply("devices", stdout=NO_DEVICE)
    code, out = run(capsys, "-d", "ui")
    assert code == 3
    assert out.startswith("error: no device connected")


def test_the_device_session_is_reused_within_one_process(device_agent, fake_adb, fake_project):
    from ucli.context import Context
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    ctx = Context(project_root=fake_project.root, target="device")
    first = agent.connect_agent(ctx)
    second = agent.connect_agent(ctx)
    assert first is second
    assert len(fake_adb.commands("devices")) == 1
    agent.close_all_sessions()


def test_dev_devices_looks_for_adb_in_the_current_projects_editor(fake_adb, fake_project, capsys):
    fake_adb.reply("devices", stdout=NO_DEVICE)
    run(capsys, "dev", "devices")
    assert adb._project_root_hint == fake_project.root


def test_run_builds_an_argument_list_with_the_serial_and_never_uses_a_shell(monkeypatch):
    seen = {}

    def fake_subprocess_run(command, **options):
        seen.update(command=command, options=options)
        return completed("ok")

    monkeypatch.setattr(adb, "find_adb", lambda root=None: "C:/sdk/adb.exe")
    monkeypatch.setattr(adb.subprocess, "run", fake_subprocess_run)
    REAL_RUN(["shell", "echo hi; rm x"], "R58M12345A", 5)
    assert seen["command"] == ["C:/sdk/adb.exe", "-s", "R58M12345A", "shell", "echo hi; rm x"]
    assert not seen["options"].get("shell")
    assert seen["options"]["timeout"] == 5


def test_run_turns_an_adb_timeout_into_exit_4(monkeypatch):
    def hang(command, **options):
        raise subprocess.TimeoutExpired(command, options["timeout"])

    monkeypatch.setattr(adb, "find_adb", lambda root=None: "adb")
    monkeypatch.setattr(adb.subprocess, "run", hang)
    with pytest.raises(UcliError) as raised:
        REAL_RUN(["logcat"], None, 1)
    assert raised.value.exit_code == 4


# ---- device agent token: run-as (internal files dir) -> the game's own logcat line ---------------

PACKAGE = "com.example.some.game"
RUN_AS_FILE = ["shell", "run-as", PACKAGE, "cat", "files/ucli-agent.json"]
LOGCAT = ["logcat", "-d", "-s", "Unity"]
LOGCAT_BRIEF = ["logcat", "-d", "-v", "brief", "-s", "Unity"]
PIDOF = ["shell", "pidof", PACKAGE]
TOKEN_A = "a" * 32
TOKEN_B = "b" * 32
TOKEN_C = "c" * 32


def agent_file(token):
    return json.dumps({"port": 7777, "pid": 1, "token": token})


def test_the_token_comes_from_the_apps_internal_files_dir_through_run_as_first(fake_adb):
    fake_adb.reply(*RUN_AS_FILE, stdout=agent_file(TOKEN_B))
    assert adb.fetch_agent_token("R58M12345A", PACKAGE) == TOKEN_B
    assert fake_adb.calls == [(RUN_AS_FILE, "R58M12345A")]


def test_the_shared_external_storage_is_never_read_for_the_token(fake_adb):
    fake_adb.reply(*RUN_AS_FILE, returncode=1, stderr="run-as: package not debuggable")
    fake_adb.reply(*PIDOF, stdout="4242\n")
    adb.fetch_agent_token("R58M12345A", PACKAGE)
    assert not any("/sdcard" in part or "Android/data" in part for args, _ in fake_adb.calls for part in args)


def brief_line(pid, token):
    return f"I/Unity   ({pid:5d}): UCLI-AGENT token={token} port=7777\n"


def test_the_logcat_fallback_takes_only_lines_from_the_games_pid(fake_adb):
    fake_adb.reply(*RUN_AS_FILE, returncode=1, stderr="run-as: package not debuggable")
    fake_adb.reply(*PIDOF, stdout="4242\n")
    fake_adb.reply(*LOGCAT_BRIEF, stdout=brief_line(4242, TOKEN_B) + brief_line(999, TOKEN_A) + "noise\n")
    assert adb.fetch_agent_token("R58M12345A", PACKAGE) == TOKEN_B


def test_a_spoofed_logcat_line_from_another_pid_is_ignored(fake_adb):
    fake_adb.reply(*RUN_AS_FILE, returncode=1)
    fake_adb.reply(*PIDOF, stdout="4242\n")
    fake_adb.reply(*LOGCAT_BRIEF, stdout=brief_line(4242, TOKEN_B) + brief_line(999, TOKEN_A))
    assert adb.fetch_agent_token("R58M12345A", PACKAGE) == TOKEN_B
    fake_adb.reply(*LOGCAT_BRIEF, stdout=brief_line(999, TOKEN_A))
    assert adb.fetch_agent_token("R58M12345A", PACKAGE) is None


def test_the_logcat_fallback_yields_nothing_when_the_games_pid_is_unknown(fake_adb):
    fake_adb.reply(*RUN_AS_FILE, returncode=1)
    fake_adb.reply(*PIDOF, returncode=1)
    fake_adb.reply(*LOGCAT_BRIEF, stdout=brief_line(999, TOKEN_A))
    assert adb.fetch_agent_token("R58M12345A", PACKAGE) is None


def test_a_file_without_a_well_formed_token_is_skipped(fake_adb):
    fake_adb.reply(*RUN_AS_FILE, stdout='{"port": 7777, "token": "x; rm -rf /"}')
    fake_adb.reply(*PIDOF, stdout="4242\n")
    fake_adb.reply(*LOGCAT_BRIEF, stdout=brief_line(4242, TOKEN_C))
    assert adb.fetch_agent_token("R58M12345A", PACKAGE) == TOKEN_C


def test_without_a_package_id_only_logcat_is_read(fake_adb):
    fake_adb.reply(*LOGCAT, stdout=token_log_line(TOKEN_C))
    assert adb.fetch_agent_token("R58M12345A", None) == TOKEN_C
    assert [args for args, _ in fake_adb.calls] == [LOGCAT]


def test_a_package_id_that_is_not_a_plain_java_name_never_reaches_the_shell(fake_adb):
    fake_adb.reply(*LOGCAT, stdout="")
    assert adb.fetch_agent_token("R58M12345A", "com.x;reboot") is None
    assert [args for args, _ in fake_adb.calls] == [LOGCAT]


def test_d_sends_the_token_read_from_the_device(device_agent, fake_adb, capsys):
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    device_agent.respond("here", {"here": "scene=A"})
    code, out = run(capsys, "-d", "here")
    assert (code, out) == (0, "scene=A\n")
    assert device_agent.envelopes[-1]["token"] == device_agent.token


def test_d_reads_the_package_id_from_the_projects_settings(device_agent, fake_adb, fake_project, capsys):
    (fake_project.root / "ProjectSettings" / "ProjectSettings.asset").write_text(PROJECT_SETTINGS, encoding="utf-8")
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    fake_adb.reply(*RUN_AS_FILE, stdout=agent_file(device_agent.token))
    device_agent.respond("here", {"here": "scene=A"})
    assert run(capsys, "-d", "here")[0] == 0
    assert (RUN_AS_FILE, "R58M12345A") in fake_adb.calls


def test_d_without_any_token_on_the_device_exits_3(device_agent, fake_adb, capsys):
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    fake_adb.reply(*LOGCAT, stdout="")
    device_agent.respond("here", {"here": "scene=A"})
    code, out = run(capsys, "-d", "here")
    assert code == 3
    assert out.splitlines()[0].startswith("error: no agent token")
    assert device_agent.requests_of("here") == []


def test_the_missing_token_error_says_where_the_token_is_and_how_to_read_it_by_hand(device_agent, fake_adb, capsys):
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    fake_adb.reply(*LOGCAT, stdout="")
    error = run(capsys, "-d", "here")[1]
    assert "run-as" in error and "Development Build" in error
    assert "ucli dev log --grep UCLI-AGENT" in error


def test_the_device_ping_probe_does_not_stay_connected_while_the_token_is_fetched(device_agent, fake_adb, fake_project):
    from ucli.context import Context
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    fake_adb.reply(*LOGCAT, stdout=token_log_line(device_agent.token))
    client = agent.connect_agent(Context(project_root=fake_project.root, target="device"))
    assert client._socket is None
    agent.close_all_sessions()


def test_the_device_token_is_fetched_once_per_process(device_agent, fake_adb, fake_project):
    from ucli.context import Context
    fake_adb.reply("devices", stdout=ONE_DEVICE)
    ctx = Context(project_root=fake_project.root, target="device")
    agent.connect_agent(ctx)
    agent.connect_agent(ctx)
    assert len(fake_adb.commands("logcat")) == 1
    agent.close_all_sessions()
