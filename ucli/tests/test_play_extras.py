"""Slice 7: shot / rec / replay / snap / diff from the client side, against FakeAgent."""
import base64
import re
import tempfile
from pathlib import Path

import pytest

from tests.fakes import FakeAgent
from ucli import cli, snaps

HERE_LINE = "scene=MainMenu t=12.3s fps=60 ts=1 top=MainCanvas"
SCREEN = ('== PopupStarPass (order 30)\n'
          '#1 [b] Btn_Claim "CLAIM" (540,1600)\n'
          '#2 [b] Btn_Close (980,200) off\n'
          '#3 [t] "Season 1"')


def run(capsys, *argv):
    code = cli.main(list(argv))
    return code, capsys.readouterr().out


@pytest.fixture
def agent(fake_project, state_home):
    with FakeAgent(state_dir=state_home, project_hash=fake_project.hash) as fake:
        fake.respond("here", {"here": HERE_LINE})
        yield fake


@pytest.fixture
def temp_dir(tmp_path, monkeypatch):
    monkeypatch.setattr(tempfile, "tempdir", str(tmp_path / "tmp"))
    (tmp_path / "tmp").mkdir()
    return tmp_path / "tmp"


# ---- snaps.normalize -----------------------------------------------------------------------------

def test_normalize_strips_ids_and_coordinates():
    lines = snaps.normalize(SCREEN, exact=False)
    assert lines == ['== PopupStarPass (order 30)', '[b] Btn_Claim "CLAIM"', '[b] Btn_Close off', '[t] "Season 1"']


def test_normalize_exact_keeps_ids_and_coordinates():
    assert snaps.normalize(SCREEN, exact=True)[1] == '#1 [b] Btn_Claim "CLAIM" (540,1600)'


def test_normalize_keeps_coordinate_looking_text_inside_a_label():
    line = '#4 [t] "Score (1,2)"'
    assert snaps.normalize(line, exact=False) == ['[t] "Score (1,2)"']


def test_normalize_keeps_a_blocked_by_suffix_after_the_coordinates():
    line = '#5 [b] Btn_X "X" (10,20) blocked by Overlay'
    assert snaps.normalize(line, exact=False) == ['[b] Btn_X "X" blocked by Overlay']


def test_normalize_drops_the_here_header_comment():
    assert snaps.normalize(f"# {HERE_LINE}\n{SCREEN}", exact=False)[0] == "== PopupStarPass (order 30)"


def test_save_and_load_round_trip_per_project(state_home):
    snaps.save("abc12345", "before", "text")
    assert snaps.load("abc12345", "before") == "text"
    assert snaps.load("abc12345", "missing") is None
    assert snaps.load("other000", "before") is None


# ---- snap / diff ---------------------------------------------------------------------------------

def test_snap_stores_the_ui_text_and_here_line_under_the_default_name(agent, fake_project, capsys, state_home):
    agent.respond("ui", {"text": SCREEN, "count": 3})
    code, out = run(capsys, "snap")
    assert code == 0
    assert "last" in out
    stored = (state_home / "snaps" / fake_project.hash / "last.txt").read_text(encoding="utf-8")
    assert stored.startswith(f"# {HERE_LINE}\n")
    assert SCREEN in stored


def test_diff_prints_only_changed_lines_and_one_summary(agent, capsys):
    agent.respond("ui", {"text": SCREEN, "count": 3})
    run(capsys, "snap")
    changed = SCREEN.replace('"Season 1"', '"Season 2"') + '\n#9 [b] Btn_New "NEW" (1,2)'
    agent.respond("ui", {"text": changed, "count": 4})
    code, out = run(capsys, "diff")
    assert code == 0
    assert out.splitlines() == ["diff vs 'last': +2 -1", '- [t] "Season 1"', '+ [t] "Season 2"', '+ [b] Btn_New "NEW"']


def test_diff_ignores_id_and_position_changes_unless_exact(agent, capsys):
    agent.respond("ui", {"text": SCREEN, "count": 3})
    run(capsys, "snap", "mine")
    moved = SCREEN.replace("#1 ", "#7 ").replace("(540,1600)", "(500,1500)")
    agent.respond("ui", {"text": moved, "count": 3})
    assert run(capsys, "diff", "mine")[1] == "no changes vs 'mine'\n"
    code, out = run(capsys, "diff", "mine", "--exact")
    assert out.splitlines()[0] == "diff vs 'mine': +1 -1"


def test_diff_without_a_snap_says_how_to_make_one(agent, capsys):
    agent.respond("ui", {"text": SCREEN, "count": 3})
    code, out = run(capsys, "diff", "nope")
    assert code == 1
    assert out.startswith("error: no snap 'nope'")
    assert "ucli snap nope" in out


def test_snap_refuses_a_name_that_is_a_path(agent, capsys):
    agent.respond("ui", {"text": SCREEN, "count": 3})
    code, out = run(capsys, "snap", "../evil")
    assert code == 2
    assert "snap name" in out


# ---- shot ----------------------------------------------------------------------------------------

def test_shot_writes_the_decoded_jpg_and_prints_path_size_and_bytes(agent, temp_dir, capsys):
    payload = b"\xff\xd8\xff-fake-jpeg-\xff\xd9"
    agent.respond("shot", {"base64": base64.b64encode(payload).decode(), "width": 540, "height": 960,
                           "bytes": len(payload)})
    code, out = run(capsys, "shot")
    assert code == 0
    match = re.fullmatch(r"(?P<path>.+\.jpg) 540x960 (?P<bytes>\d+)\n", out)
    assert match, out
    path = Path(match["path"])
    assert path.parent == temp_dir / "ucli" / "shots"
    assert re.fullmatch(r"\d{8}-\d{6}(-\d+)?\.jpg", path.name)
    assert path.read_bytes() == payload
    assert int(match["bytes"]) == len(payload)


def test_shot_sends_its_options_to_the_agent(agent, temp_dir, capsys):
    agent.respond("shot", {"base64": base64.b64encode(b"x").decode(), "width": 1, "height": 1, "bytes": 1})
    run(capsys, "shot", "--max-w", "300", "--q", "50", "--under", "/Canvas/Shop")
    assert agent.requests_of("shot") == [{"max_w": 300, "quality": 50, "under": "/Canvas/Shop"}]


def test_shot_json_has_the_path_and_no_image_data(agent, temp_dir, capsys):
    agent.respond("shot", {"base64": base64.b64encode(b"x").decode(), "width": 8, "height": 4, "bytes": 1})
    code, out = run(capsys, "--json", "shot")
    assert '"base64"' not in out
    assert '"path"' in out


def test_shot_reports_a_paused_game_as_a_failure(agent, temp_dir, capsys):
    agent.respond_failure("shot", "game paused: Editor unfocused and Run In Background off")
    code, out = run(capsys, "shot")
    assert code == 1
    assert "game paused" in out


def test_two_shots_in_the_same_second_do_not_overwrite_each_other(agent, temp_dir, capsys, monkeypatch):
    from ucli import shots
    monkeypatch.setattr(shots, "shot_timestamp", lambda: "20260101-120000")
    agent.respond("shot", {"base64": base64.b64encode(b"x").decode(), "width": 1, "height": 1, "bytes": 1})
    first = run(capsys, "shot")[1].rsplit(" ", 2)[0]
    second = run(capsys, "shot")[1].rsplit(" ", 2)[0]
    assert first != second
    assert Path(first).exists() and Path(second).exists()


# ---- rec -----------------------------------------------------------------------------------------

def test_rec_start_then_stop_prints_the_recorded_script(agent, capsys):
    agent.respond("rec_start", None, message="recording")
    agent.respond("rec_stop", {"script": 'click "CLAIM"\nwait-ui "NEXT"\nclick "NEXT"\n', "lines": 3})
    assert run(capsys, "rec", "start") == (0, "recording\n")
    code, out = run(capsys, "rec", "stop")
    assert code == 0
    assert out == 'click "CLAIM"\nwait-ui "NEXT"\nclick "NEXT"\n'


def test_rec_stop_with_no_taps_prints_a_comment_line(agent, capsys):
    agent.respond("rec_stop", {"script": "", "lines": 0})
    assert run(capsys, "rec", "stop") == (0, "# no taps recorded\n")


def test_rec_stop_writes_the_script_to_a_file(agent, tmp_path, capsys):
    agent.respond("rec_stop", {"script": 'click "A"\n', "lines": 1})
    target = tmp_path / "flow.ucli"
    code, out = run(capsys, "rec", "stop", "-o", str(target))
    assert code == 0
    assert target.read_text(encoding="utf-8") == 'click "A"\n'
    assert out == f"saved 1 lines to {target}\n"


def test_rec_start_failure_is_reported(agent, capsys):
    agent.respond_failure("rec_start", "rec is unsupported: this build does not use the legacy Input class")
    code, out = run(capsys, "rec", "start")
    assert code == 1
    assert "unsupported" in out


# ---- replay --------------------------------------------------------------------------------------

def write_script(tmp_path, text):
    path = tmp_path / "flow.ucli"
    path.write_text(text, encoding="utf-8")
    return path


def test_replay_runs_each_line_and_prints_ok_with_the_first_output_line(agent, tmp_path, capsys):
    agent.respond("click", {"here": "scene=Shop t=1s"})
    script = write_script(tmp_path, '# flow\n\nclick "CLAIM"\nhere\n')
    code, out = run(capsys, "replay", str(script))
    assert code == 0
    assert out.splitlines() == ["[1] ok scene=Shop t=1s", f"[2] ok {HERE_LINE}"]
    assert agent.requests_of("click")[0]["target"] == "CLAIM"


def test_replay_parses_every_line_before_running_anything(agent, tmp_path, capsys):
    script = write_script(tmp_path, 'click "A"\nnotacommand\n')
    code, out = run(capsys, "replay", str(script))
    assert code == 2
    assert out.startswith("error: line 2:")
    assert agent.requests == []


def test_replay_continues_after_a_failure_by_default(agent, tmp_path, capsys):
    agent.respond_failure("click", "no UI element matches 'A'")
    script = write_script(tmp_path, 'click "A"\nhere\n')
    code, out = run(capsys, "replay", str(script))
    assert code == 1
    assert out.splitlines() == ["[1] fail error: no UI element matches 'A'", f"[2] ok {HERE_LINE}"]


def test_replay_stop_on_error_skips_the_rest(agent, tmp_path, capsys):
    agent.respond_failure("click", "no UI element matches 'A'")
    script = write_script(tmp_path, 'click "A"\nhere\n')
    code, out = run(capsys, "replay", str(script), "--stop-on-error")
    assert code == 1
    assert out.splitlines() == ["[1] fail error: no UI element matches 'A'"]
    assert agent.requests_of("here") == []


def test_replay_refuses_a_nested_replay(agent, tmp_path, capsys):
    script = write_script(tmp_path, "replay other.ucli\n")
    code, out = run(capsys, "replay", str(script))
    assert code == 2
    assert "replay" in out


def test_replay_runs_in_process_without_spawning_a_subprocess(agent, tmp_path, capsys, monkeypatch):
    import subprocess

    def forbidden(*args, **kwargs):
        raise AssertionError("replay must not spawn processes")
    monkeypatch.setattr(subprocess, "Popen", forbidden)
    script = write_script(tmp_path, "here\n")
    assert run(capsys, "replay", str(script))[0] == 0


def test_replay_of_a_missing_file_is_a_usage_error(agent, tmp_path, capsys):
    code, out = run(capsys, "replay", str(tmp_path / "nope.ucli"))
    assert code == 2
    assert "cannot read" in out
