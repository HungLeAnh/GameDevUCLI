"""tests/live/editor_hygiene.py: the cleanup a live run does, checked with a fake ucli and a temp project."""
import json

from tests.live import editor_hygiene as hygiene


class FakeUcli:
    def __init__(self, playing=False):
        self.playing = playing
        self.calls = []

    def run(self, argv, timeout=None):
        self.calls.append(argv)
        if argv[-1] == "status":
            return 0, json.dumps({"data": {"editor": {"play_mode": {"is_playing": self.playing}}}})
        return 0, ""


def test_play_mode_is_stopped_when_the_editor_is_in_it():
    ucli = FakeUcli(playing=True)
    assert hygiene.stop_play_mode(ucli) is True
    assert ["editor", "stop"] in ucli.calls


def test_nothing_is_stopped_when_the_editor_is_not_playing():
    ucli = FakeUcli(playing=False)
    assert hygiene.stop_play_mode(ucli) is False
    assert ["editor", "stop"] not in ucli.calls


def test_an_unreadable_status_stops_nothing():
    class Broken(FakeUcli):
        def run(self, argv, timeout=None):
            return 3, "Unity Editor not running"
    assert hygiene.stop_play_mode(Broken()) is False


def test_a_ui_toolkit_folder_the_run_created_is_deleted_through_the_editor(tmp_path):
    (tmp_path / "Assets" / "UI Toolkit").mkdir(parents=True)
    ucli = FakeUcli()
    assert hygiene.remove_ui_toolkit_if_new(ucli, tmp_path, existed_before=False) is True
    assert ucli.calls == [["asset", "delete", "Assets/UI Toolkit"]]


def test_a_ui_toolkit_folder_that_was_there_before_the_run_is_kept(tmp_path):
    (tmp_path / "Assets" / "UI Toolkit").mkdir(parents=True)
    ucli = FakeUcli()
    assert hygiene.remove_ui_toolkit_if_new(ucli, tmp_path, existed_before=True) is False
    assert ucli.calls == []


def test_no_delete_is_sent_when_the_run_left_no_folder(tmp_path):
    (tmp_path / "Assets").mkdir()
    ucli = FakeUcli()
    assert hygiene.remove_ui_toolkit_if_new(ucli, tmp_path, existed_before=False) is False
    assert ucli.calls == []


def test_the_scene_cleanup_checks_every_open_scene_before_it_opens_a_new_one():
    code = hygiene.new_untitled_scene_code()
    assert code.index("isDirty") < code.index("NewScene(")
    assert "return 0" in code and code.endswith("return 1;")
    assert f'StartsWith("{hygiene.LIVE_SCRATCH}")' in code


def test_the_scene_cleanup_deletes_its_scratch_asset_only_after_the_guard():
    code = hygiene.new_untitled_scene_code(delete="Assets/__ucli_live")
    assert code.index("return 0") < code.index("NewScene(") < code.index('DeleteAsset("Assets/__ucli_live")')
    assert "DeleteAsset" not in hygiene.new_untitled_scene_code()


def test_the_live_scene_tests_use_the_guarded_cleanup():
    from pathlib import Path
    live = Path(__file__).parent / "live"
    for name in ("test_live_scene_edit.py", "test_live_assets.py"):
        assert "new_untitled_scene_code" in (live / name).read_text(encoding="utf-8")
        assert "NewScene(" not in (live / name).read_text(encoding="utf-8")
