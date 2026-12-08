"""Slice 9: Editor-less and batch-mode commands (refs, loc, elog, editors, open, close, run, btest, bbuild, doctor).
No real Unity, adb or rg is ever started: `editors.run_unity` / `editors.start_detached` / `files.run_rg` are replaced
by recorders; the project lock is exercised with a real file handle held with sharing denied."""
import contextlib
import json
import os
import shutil
import subprocess
import sys
from pathlib import Path

import pytest

from tests.fakes import RESET, success
from ucli import adb, cli, editorlog, editors, files, i2, nunit, registry
from ucli.context import Context, UcliError

FIXTURES = Path(__file__).parent / "fixtures"
GUID = "0123456789abcdef0123456789abcdef"
OTHER_GUID = "fedcba9876543210fedcba9876543210"


def run(capsys, *argv):
    code = cli.main(list(argv))
    return code, capsys.readouterr().out


@contextlib.contextmanager
def hold_lock(path: Path):
    """Hold `path` the way Unity holds Temp/UnityLockfile: open with sharing denied."""
    if os.name != "nt":
        pytest.skip("exclusive file sharing is a Windows behaviour")
    import ctypes
    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel32.CreateFileW.restype = ctypes.c_void_p
    kernel32.CreateFileW.argtypes = [ctypes.c_wchar_p, ctypes.c_uint32, ctypes.c_uint32, ctypes.c_void_p,
                                     ctypes.c_uint32, ctypes.c_uint32, ctypes.c_void_p]
    kernel32.CloseHandle.argtypes = [ctypes.c_void_p]
    handle = kernel32.CreateFileW(str(path), 0xC0000000, 0, None, 4, 0x80, None)  # read+write, no sharing, open/create
    assert handle not in (None, ctypes.c_void_p(-1).value), ctypes.get_last_error()
    try:
        yield
    finally:
        kernel32.CloseHandle(handle)


@pytest.fixture
def project_root(fake_project):
    root = fake_project.root
    (root / "ProjectSettings" / "ProjectVersion.txt").write_text("m_EditorVersion: 2022.3.62f3\n", encoding="utf-8")
    return root


@pytest.fixture
def fake_editor(tmp_path, monkeypatch, project_root):
    """An installed Editor for the project's version, and recorders in place of every process start."""
    editor_dir = tmp_path / "Hub" / "2022.3.62f3" / "Editor"
    editor_dir.mkdir(parents=True)
    monkeypatch.setattr(editors, "installed_editors", lambda: {"2022.3.62f3": editor_dir})
    started = Recorder()
    monkeypatch.setattr(editors, "run_unity", started.run_unity)
    monkeypatch.setattr(editors, "start_detached", started.start_detached)
    return started


class Recorder:
    """Stands in for the two process starters. `on_run(command)` may write files like Unity would."""

    def __init__(self):
        self.runs: list[list[str]] = []
        self.detached: list[list[str]] = []
        self.exit_code = 0
        self.log_text = ""
        self.on_run = None

    def run_unity(self, command, timeout):
        self.runs.append(command)
        log = Path(command[command.index("-logFile") + 1])
        log.write_text(self.log_text, encoding="utf-8")
        if self.on_run:
            self.on_run(command)
        return self.exit_code

    def start_detached(self, command):
        self.detached.append(command)


# ---- refs --------------------------------------------------------------------------------------

@pytest.fixture
def assets(project_root):
    """A texture with a known guid, a prefab and a scene that reference it, and a prefab that does not."""
    folder = project_root / "Assets" / "Art"
    folder.mkdir(parents=True)
    (folder / "icon.png.meta").write_text(f"fileFormatVersion: 2\nguid: {GUID}\nTextureImporter:\n", encoding="utf-8")
    (folder / "icon.png").write_bytes(b"\x89PNG")
    (folder / "Hero.prefab").write_text(f"  m_Sprite: {{fileID: 21300000, guid: {GUID}, type: 3}}\n", encoding="utf-8")
    (folder / "Level.unity").write_text(f"  m_Sprite: {{fileID: 1, guid: {GUID}, type: 3}}\n", encoding="utf-8")
    (folder / "Other.prefab").write_text(f"  m_Sprite: {{fileID: 1, guid: {OTHER_GUID}, type: 3}}\n", encoding="utf-8")
    (folder / "notes.txt").write_text(f"guid: {GUID}\n", encoding="utf-8")  # not an asset type: never listed
    return folder


def test_find_guid_reads_the_guid_line_of_a_meta_file(assets):
    assert files.find_guid(assets / "icon.png.meta") == GUID


def test_find_guid_without_a_guid_is_an_error(tmp_path):
    meta = tmp_path / "x.meta"
    meta.write_text("fileFormatVersion: 2\n", encoding="utf-8")
    with pytest.raises(UcliError, match="no guid"):
        files.find_guid(meta)


def test_refs_lists_the_files_that_use_the_guid_with_the_python_scan(assets, capsys, monkeypatch):
    monkeypatch.setattr(files, "find_rg", lambda: None)
    code, out = run(capsys, "refs", "Assets/Art/icon.png")
    assert (code, out.splitlines()) == (0, ["Assets/Art/Hero.prefab", "Assets/Art/Level.unity"])


def test_refs_takes_a_bare_guid_and_a_glob_restriction(assets, capsys, monkeypatch):
    monkeypatch.setattr(files, "find_rg", lambda: None)
    code, out = run(capsys, "refs", GUID, "--in", "*.unity")
    assert (code, out.splitlines()) == (0, ["Assets/Art/Level.unity"])


def test_refs_with_no_users_says_so(assets, capsys, monkeypatch):
    monkeypatch.setattr(files, "find_rg", lambda: None)
    (assets / "icon.png.meta").write_text(f"guid: {'a' * 32}\n", encoding="utf-8")
    code, out = run(capsys, "refs", "Assets/Art/icon.png")
    assert (code, out.strip()) == (0, "no references")


def test_refs_on_an_asset_without_a_meta_file_is_an_error(assets, capsys):
    code, out = run(capsys, "refs", "Assets/Art/missing.png")
    assert code == 1 and out.startswith("error: no .meta file for 'Assets/Art/missing.png'")


def test_refs_works_with_the_editor_closed_and_needs_no_bridge(assets, capsys, monkeypatch, fake_project):
    monkeypatch.setattr(files, "find_rg", lambda: None)
    fake_project.bridge.close_editor()
    code, _ = run(capsys, "refs", "Assets/Art/icon.png")
    assert code == 0 and fake_project.bridge.connection_count == 0


@pytest.mark.skipif(shutil.which("rg") is None, reason="ripgrep is not installed")
def test_rg_and_the_python_scan_agree_on_a_real_tree(assets, project_root):
    roots = [project_root / "Assets"]
    assert files.rg_files(f"guid: {GUID}", files.REFERENCE_GLOBS, roots) == \
           files.py_scan(f"guid: {GUID}".encode(), files.REFERENCE_GLOBS, roots)


def completed(stdout=b"", returncode=0, stderr=b""):
    return subprocess.CompletedProcess([], returncode, stdout, stderr)


def test_rg_files_asks_for_a_fixed_string_list_and_normalises_windows_paths(tmp_path, monkeypatch):
    seen = []
    monkeypatch.setattr(files, "run_rg", lambda args: seen.append(args) or completed(b"D:\\g\\Assets\\b.prefab\nD:\\g\\Assets\\a.unity\n"))
    found = files.rg_files(f"guid: {GUID}", ["*.prefab", "*.unity"], [tmp_path])
    assert found == ["D:/g/Assets/a.unity", "D:/g/Assets/b.prefab"]
    args = seen[0]
    assert args[:2] == ["-l", "--fixed-strings"] and ["-g", "*.prefab", "-g", "*.unity"] == args[args.index("-g"):args.index("-g") + 4]
    assert args[args.index("-e") + 1] == f"guid: {GUID}" and args[-1] == str(tmp_path)


def test_rg_files_treats_exit_1_as_nothing_found_and_exit_2_without_output_as_failure(tmp_path, monkeypatch):
    monkeypatch.setattr(files, "run_rg", lambda args: completed(b"", 1))
    assert files.rg_files("x", ["*.asset"], [tmp_path]) == []
    monkeypatch.setattr(files, "run_rg", lambda args: completed(b"", 2, b"regex parse error\n"))
    with pytest.raises(UcliError, match="rg failed: regex parse error"):
        files.rg_files("x", ["*.asset"], [tmp_path])


def test_refs_uses_rg_when_it_is_installed(assets, capsys, monkeypatch, project_root):
    monkeypatch.setattr(files, "find_rg", lambda: "rg")
    hit = (project_root / "Assets" / "Art" / "Hero.prefab").as_posix()
    monkeypatch.setattr(files, "run_rg", lambda args: completed(hit.encode() + b"\n"))
    code, out = run(capsys, "refs", "Assets/Art/icon.png")
    assert (code, out.strip()) == (0, "Assets/Art/Hero.prefab")


def test_py_scan_finds_a_pattern_that_straddles_a_read_chunk_and_skips_hidden_folders(tmp_path, monkeypatch):
    monkeypatch.setattr(files, "SCAN_CHUNK_BYTES", 8)
    (tmp_path / "a.asset").write_bytes(b"xxxxxx" + b"guid: abc" + b"yy")
    (tmp_path / ".git").mkdir()
    (tmp_path / ".git" / "hidden.asset").write_bytes(b"guid: abc")
    (tmp_path / "Doc~").mkdir()
    (tmp_path / "Doc~" / "skipped.asset").write_bytes(b"guid: abc")
    assert files.py_scan(b"guid: abc", ["*.asset"], [tmp_path], head_bytes=1000) == [(tmp_path / "a.asset").as_posix()]


def test_py_scan_skips_hidden_folders_and_empty_files_in_a_whole_file_scan(tmp_path):
    (tmp_path / "a.asset").write_bytes(b"x guid: abc y")
    (tmp_path / "empty.asset").write_bytes(b"")
    (tmp_path / ".git").mkdir()
    (tmp_path / ".git" / "hidden.asset").write_bytes(b"guid: abc")
    assert files.py_scan(b"guid: abc", ["*.asset"], [tmp_path]) == [(tmp_path / "a.asset").as_posix()]


def test_py_scan_with_a_head_limit_ignores_matches_further_in(tmp_path):
    (tmp_path / "early.asset").write_bytes(b"mTerms:" + b" " * 100)
    (tmp_path / "late.asset").write_bytes(b" " * 100 + b"mTerms:")
    assert files.py_scan(b"mTerms:", ["*.asset"], [tmp_path], head_bytes=50) == [(tmp_path / "early.asset").as_posix()]


# ---- i2.decode_scalar --------------------------------------------------------------------------

def test_decode_scalar_plain_keeps_text_and_joins_continuation_lines_with_a_space():
    assert i2.decode_scalar(["Leveling up Ship will improve its fire power. Let's do it."]) == \
        "Leveling up Ship will improve its fire power. Let's do it."
    assert i2.decode_scalar(["Das Aufleveln des", "        Schiffes verbessert"]) == "Das Aufleveln des Schiffes verbessert"


def test_decode_scalar_an_empty_item_is_empty():
    assert i2.decode_scalar([""]) == ""


def test_decode_scalar_double_quoted_vietnamese_with_x_and_u_escapes_folded_over_two_lines():
    lines = ['"L\\xEAn c\\u1EA5p Chi\\u1EBFn h\\u1EA1m s\\u1EBD t\\u0103ng \\u0111\\u01B0\\u1EE3c',
             '        h\\u1ECFa l\\u1EF1c c\\u1EE7a n\\xF3 l\\xEAn. L\\xE0m th\\u1EED \\u0111i."']
    assert i2.decode_scalar(lines) == "Lên cấp Chiến hạm sẽ tăng được hỏa lực của nó lên. Làm thử đi."


def test_decode_scalar_double_quoted_korean():
    lines = ['"\\uC120\\uBC15\\uC758 \\uB808\\uBCA8\\uC744 \\uC62C\\uB9AC\\uBA74 \\uD654\\uB825\\uC774',
             '        \\uD5A5\\uC0C1\\uB429\\uB2C8\\uB2E4. \\uD55C \\uBC88 \\uD574\\uBCF4\\uC2DC\\uC8E0."']
    assert i2.decode_scalar(lines) == "선박의 레벨을 올리면 화력이 향상됩니다. 한 번 해보시죠."


def test_decode_scalar_double_quoted_simple_escapes_and_quotes():
    assert i2.decode_scalar(['"say \\"hi\\"\\nback\\\\slash\\ttab"']) == 'say "hi"\nback\\slash\ttab'


def test_decode_scalar_an_escaped_line_break_joins_without_a_space():
    assert i2.decode_scalar(['"abc\\', '   def"']) == "abcdef"


def test_decode_scalar_single_quoted_unescapes_doubled_quotes_and_a_blank_line_is_a_newline():
    assert i2.decode_scalar(["'it''s here'"]) == "it's here"
    assert i2.decode_scalar(["'Kamu dapat buka 2 Kotak Drone dengan mencapai VIP {0}", "", "'"]) == \
        "Kamu dapat buka 2 Kotak Drone dengan mencapai VIP {0}\n"


def test_iter_terms_reads_every_language_of_a_real_source_in_mlanguages_order():
    terms = list(i2.iter_terms(FIXTURES / "i2_sample.asset"))
    assert [t.key for t in terms] == ["Tutorial/Story_MainMenu_02", "Tutorial/Tip16"]
    first = terms[0].langs
    assert list(first)[:3] == ["en-US", "vi", "ko"] and len(first) == 16
    assert first["en-US"] == "Leveling up Ship will improve its fire power. Let's do it."
    assert first["vi"] == "Lên cấp Chiến hạm sẽ tăng được hỏa lực của nó lên. Làm thử đi."
    assert first["ko"] == "선박의 레벨을 올리면 화력이 향상됩니다. 한 번 해보시죠."
    assert first["th"].startswith("การเพิ่มเลเวล")


def test_iter_terms_keeps_a_multi_line_single_quoted_translation_whose_closing_quote_is_at_column_zero():
    tip = list(i2.iter_terms(FIXTURES / "i2_sample.asset"))[1]
    assert tip.langs["id"] == "Kamu dapat buka 2 Kotak Drone secara bersamaan dengan mencapai VIP {0}\n"
    assert tip.langs["th"].startswith("คุณสามารถฟักไข่")  # the item after it is not swallowed


def test_iter_terms_of_a_source_with_an_empty_term_list_yields_nothing(tmp_path):
    asset = tmp_path / "I2Languages.asset"
    asset.write_text("  mSource:\n    mTerms: []\n    mLanguages: []\n", encoding="utf-8")
    assert list(i2.iter_terms(asset)) == []


# ---- loc ---------------------------------------------------------------------------------------

@pytest.fixture
def i2_project(project_root, monkeypatch):
    monkeypatch.setattr(files, "find_rg", lambda: None)
    folder = project_root / "Assets" / "Loc"
    folder.mkdir(parents=True)
    shutil.copy(FIXTURES / "i2_sample.asset", folder / "I2Languages.asset")
    (project_root / "Assets" / "Other.asset").write_text("m_Name: Other\n", encoding="utf-8")
    return project_root


def test_loc_prints_key_lang_text_lines_for_an_exact_key(i2_project, capsys):
    code, out = run(capsys, "loc", "Tutorial/Story_MainMenu_02")
    assert (code, out.strip()) == (0, "Tutorial/Story_MainMenu_02 | en-US: Leveling up Ship will improve its fire power. Let's do it.")


def test_loc_lang_picks_languages_in_the_order_given(i2_project, capsys):
    code, out = run(capsys, "loc", "Tutorial/Story_MainMenu_02", "--lang", "ko,vi")
    assert code == 0
    assert [line.split(": ")[0] for line in out.splitlines()] == ["Tutorial/Story_MainMenu_02 | ko", "Tutorial/Story_MainMenu_02 | vi"]


def test_loc_regex_over_keys_and_lang_all(i2_project, capsys):
    code, out = run(capsys, "loc", "/Tip\\d+$/", "--lang", "all")
    assert code == 0 and len(out.splitlines()) == 16 and out.startswith("Tutorial/Tip16 | en-US: ")


def test_loc_search_matches_translations_not_keys_and_escapes_newlines_to_stay_on_one_line(i2_project, capsys):
    code, out = run(capsys, "loc", "--search", "kotak drone", "--lang", "id")
    assert code == 0
    assert out.strip() == "Tutorial/Tip16 | id: Kamu dapat buka 2 Kotak Drone secara bersamaan dengan mencapai VIP {0}\\n"


def test_loc_unknown_key_exits_1(i2_project, capsys):
    code, out = run(capsys, "loc", "No/Such_Key")
    assert (code, out.strip()) == (1, "no matching terms")


def test_loc_without_query_or_search_is_a_usage_error(i2_project, capsys):
    code, out = run(capsys, "loc")
    assert code == 2 and "give a term key" in out


def test_loc_in_a_project_without_i2_reports_it_with_exit_1(project_root, capsys, monkeypatch):
    monkeypatch.setattr(files, "find_rg", lambda: None)
    (project_root / "Assets" / "Plain.asset").write_text("m_Name: Plain\n", encoding="utf-8")
    code, out = run(capsys, "loc", "Any/Key")
    assert (code, out.strip()) == (1, "error: no I2 localization source found")


# ---- editor log --------------------------------------------------------------------------------

@pytest.fixture
def log_file(tmp_path, monkeypatch):
    path = tmp_path / "Unity" / "Editor" / "Editor.log"
    path.parent.mkdir(parents=True)
    monkeypatch.setenv("LOCALAPPDATA", str(tmp_path))
    return path


def write_lines(path, *lines, mode="a"):
    with open(path, mode, encoding="utf-8", newline="\n") as handle:
        handle.write("".join(line + "\n" for line in lines))


def test_default_log_path_is_under_local_app_data(log_file):
    assert editorlog.default_log_path() == log_file


def test_read_tail_returns_the_last_complete_lines(log_file):
    write_lines(log_file, *[f"line {n}" for n in range(1, 11)], mode="w")
    assert editorlog.read_tail(log_file, 3) == ["line 8", "line 9", "line 10"]
    assert editorlog.read_tail(log_file, 99)[0] == "line 1"


def test_read_tail_of_a_missing_file_is_empty(tmp_path):
    assert editorlog.read_tail(tmp_path / "nope.log", 5) == []


def test_read_new_first_call_sets_the_cursor_and_later_calls_return_only_what_was_added(log_file, state_home):
    write_lines(log_file, "old 1", "old 2", mode="w")
    assert editorlog.read_new(log_file, "c", first_read_lines=1) == ["old 2"]
    assert editorlog.read_new(log_file, "c") == []
    write_lines(log_file, "new 1", "new 2")
    assert editorlog.read_new(log_file, "c") == ["new 1", "new 2"]
    assert editorlog.read_new(log_file, "c") == []


def test_read_new_resets_the_cursor_when_the_file_shrinks(log_file, state_home):
    write_lines(log_file, "a long first session line", "another long line", mode="w")
    editorlog.read_new(log_file, "c")
    write_lines(log_file, "fresh", mode="w")  # Unity started again: the log was replaced by a shorter one
    assert editorlog.read_new(log_file, "c") == ["fresh"]
    write_lines(log_file, "after")
    assert editorlog.read_new(log_file, "c") == ["after"]


def test_read_from_leaves_a_half_written_line_for_the_next_call(log_file):
    log_file.write_bytes(b"done\npart")
    lines, offset = editorlog.read_from(log_file, 0)
    assert (lines, offset) == (["done"], 5)
    log_file.write_bytes(b"done\npartial now whole\n")
    assert editorlog.read_from(log_file, offset)[0] == ["partial now whole"]


def test_filter_errors_keeps_matches_plus_one_following_line():
    lines = ["ok", "Assets/A.cs(3,5): error CS0117: 'X' lacks Y", "  at A.cs:3", "fine", "NullReferenceException: boom",
             "Failed to load", "tail", "quiet", "Error loading it"]
    assert editorlog.filter_errors(lines) == [
        "Assets/A.cs(3,5): error CS0117: 'X' lacks Y", "  at A.cs:3", "NullReferenceException: boom",
        "Failed to load", "tail", "Error loading it"]


def test_elog_errors_prints_error_lines_from_the_tail(log_file, capsys, project_root):
    write_lines(log_file, "starting", "A.cs(1,1): error CS1002: ; expected", "next", "done", mode="w")
    code, out = run(capsys, "elog", "--errors", "--lines", "50")
    assert (code, out.splitlines()) == (0, ["A.cs(1,1): error CS1002: ; expected", "next"])


def test_elog_new_twice_second_call_shows_only_the_added_lines(log_file, state_home, capsys, project_root):
    write_lines(log_file, "one", "two", mode="w")
    assert run(capsys, "elog", "--new", "--lines", "1") == (0, "two\n")
    write_lines(log_file, "three")
    assert run(capsys, "elog", "--new") == (0, "three\n")
    assert run(capsys, "elog", "--new") == (0, "no matching lines\n")


def test_elog_without_a_log_file_is_an_error(log_file, capsys, project_root):
    code, out = run(capsys, "elog")
    assert code == 1 and out.startswith("error: no Editor log at")


def test_elog_follow_prints_new_lines_until_the_timeout(log_file, capsys, project_root, monkeypatch):
    import ucli.groups.offline as offline
    monkeypatch.setattr(offline, "FOLLOW_POLL_SECONDS", 0.02)
    write_lines(log_file, "before", mode="w")
    import threading
    threading.Timer(0.1, write_lines, (log_file, "while following")).start()
    code, out = run(capsys, "elog", "--follow", "--timeout", "0.5")
    assert (code, out.splitlines()) == (0, ["before", "while following"])


# ---- nunit -------------------------------------------------------------------------------------

def test_nunit_summarize_counts_test_cases_and_lists_failures():
    data = nunit.summarize(FIXTURES / "nunit_results.xml", label="EditMode")
    assert data["result"]["summary"] == {"passed": 2, "failed": 1, "skipped": 1, "durationSeconds": 0.512}
    assert data["result"]["results"] == [{"fullName": "Sample.MathTests.Subtracts", "state": "failed",
                                          "message": "Expected: 1\n  But was:  2"}]


def test_nunit_summarize_renders_through_the_shared_test_summary_formatter():
    from ucli import formatters
    text = formatters.test_summary(nunit.summarize(FIXTURES / "nunit_results.xml", label="EditMode"), Context())
    assert text.splitlines() == ["EditMode: 2 pass / 1 fail / 1 skip (0.5s)", "FAIL Sample.MathTests.Subtracts: Expected: 1"]


def test_nunit_summarize_of_a_broken_file_is_an_error(tmp_path):
    broken = tmp_path / "r.xml"
    broken.write_text("<test-run", encoding="utf-8")
    with pytest.raises(UcliError, match="cannot read test results"):
        nunit.summarize(broken)


# ---- project lock ------------------------------------------------------------------------------

def test_is_project_locked_is_false_without_a_lockfile_and_with_an_unheld_one(project_root):
    assert editors.is_project_locked(project_root) is False
    (project_root / "Temp").mkdir()
    (project_root / "Temp" / "UnityLockfile").write_bytes(b"")
    assert editors.is_project_locked(project_root) is False


def test_is_project_locked_is_true_while_a_handle_denies_sharing(project_root):
    lockfile = project_root / "Temp" / "UnityLockfile"
    lockfile.parent.mkdir()
    with hold_lock(lockfile):
        assert editors.is_project_locked(project_root) is True
    assert editors.is_project_locked(project_root) is False


# ---- editors / open ----------------------------------------------------------------------------

def test_editors_lists_installed_versions_and_marks_the_projects(fake_editor, tmp_path, monkeypatch, capsys):
    other = tmp_path / "Hub" / "6000.0.1f1" / "Editor"
    monkeypatch.setattr(editors, "installed_editors", lambda: {"2022.3.62f3": tmp_path / "Hub" / "2022.3.62f3" / "Editor", "6000.0.1f1": other})
    code, out = run(capsys, "editors")
    lines = out.splitlines()
    assert code == 0 and lines[0].startswith("* 2022.3.62f3 ") and lines[1].startswith("  6000.0.1f1 ")


def test_editors_reports_when_the_projects_version_is_not_installed(project_root, monkeypatch, capsys):
    monkeypatch.setattr(editors, "installed_editors", lambda: {})
    code, out = run(capsys, "editors")
    assert out.splitlines() == ["project needs 2022.3.62f3 (not installed)"]


def test_open_starts_the_projects_editor_detached_with_project_path(fake_editor, project_root, capsys):
    code, out = run(capsys, "open")
    assert code == 0
    exe = Path(fake_editor.detached[0][0])
    assert exe.name == "Unity.exe" and exe.parent.parent.name == "2022.3.62f3"
    assert fake_editor.detached[0][1:] == ["-projectPath", str(project_root)]


def test_open_refuses_when_an_editor_already_holds_the_project(fake_editor, project_root, capsys):
    lockfile = project_root / "Temp" / "UnityLockfile"
    lockfile.parent.mkdir()
    with hold_lock(lockfile):
        code, out = run(capsys, "open")
    assert code == 1 and "already open" in out and fake_editor.detached == []


def test_open_without_the_installed_editor_is_an_error(project_root, monkeypatch, capsys):
    monkeypatch.setattr(editors, "installed_editors", lambda: {})
    code, out = run(capsys, "open")
    assert code == 1 and out.startswith("error: Unity 2022.3.62f3 is not installed")


def forget_editor(fake_project):
    """No discovery file: no Editor is open for the project."""
    fake_project.bridge.quit()


# ---- close -------------------------------------------------------------------------------------

def test_close_asks_the_bridge_to_exit_and_waits_until_the_port_stops_answering(fake_project, capsys):
    bridge = fake_project.bridge

    def exit_editor(params):
        bridge.close_editor()  # the Editor goes away before it can answer
        return RESET
    bridge.respond_with("close", exit_editor)
    code, out = run(capsys, "close")
    assert (code, out.strip()) == (0, "editor closed")
    assert bridge.requests_of("close") == [{}]
    assert not bridge.requests_of("exec")


def test_close_reports_a_timeout_when_the_editor_keeps_answering(fake_project, capsys, monkeypatch):
    import ucli.groups.offline as offline
    monkeypatch.setattr(offline, "CLOSE_POLL_SECONDS", 0.01)
    fake_project.bridge.respond("close", None)
    code, out = run(capsys, "close", "--timeout", "0.2")
    assert code == 4 and "still answering" in out


def test_close_without_an_editor_is_exit_3(fake_project, capsys):
    forget_editor(fake_project)
    code, out = run(capsys, "close")
    assert code == 3 and out.startswith("error: Unity Editor not running")


def test_close_surfaces_a_tool_refusal(fake_project, capsys):
    fake_project.bridge.respond_failure("close", "Blocked pattern detected")
    code, out = run(capsys, "close")
    assert code == 1 and "refused to exit" in out


# ---- run / btest / bbuild ----------------------------------------------------------------------

def test_run_builds_the_batch_mode_command_and_prints_the_exit_code_with_error_lines(fake_editor, project_root, capsys):
    fake_editor.log_text = "starting\nAssets/A.cs(2,1): error CS0103: nope\nstack\nquiet\n"
    fake_editor.exit_code = 1
    code, out = run(capsys, "run", "--", "-executeMethod", "Tools.Do")
    command = fake_editor.runs[0]
    assert command[1:5] == ["-batchmode", "-nographics", "-quit", "-projectPath"] and command[5] == str(project_root)
    assert command[6] == "-logFile" and command[8:] == ["-executeMethod", "Tools.Do"]
    assert code == 6  # compile errors in the log
    assert out.splitlines() == ["unity: exit 1", "Assets/A.cs(2,1): error CS0103: nope", "stack"]


def test_run_exit_0_when_unity_exits_0(fake_editor, project_root, capsys):
    code, out = run(capsys, "run", "--", "-quit")
    assert (code, out.strip()) == (0, "unity: exit 0")


def test_run_without_arguments_is_a_usage_error(fake_editor, project_root, capsys):
    code, out = run(capsys, "run")
    assert code == 2 and "ucli run -- <unity arguments>" in out and fake_editor.runs == []


def test_run_removes_its_temp_log(fake_editor, project_root, capsys):
    run(capsys, "run", "--", "-quit")
    log = Path(fake_editor.runs[0][fake_editor.runs[0].index("-logFile") + 1])
    assert not log.parent.exists()


@pytest.mark.parametrize("argv", [("run", "--", "-quit"), ("btest",), ("bbuild", "--method", "Build.Run")])
def test_batch_commands_refuse_to_start_while_the_editor_holds_the_project(fake_editor, project_root, capsys, argv):
    lockfile = project_root / "Temp" / "UnityLockfile"
    lockfile.parent.mkdir()
    with hold_lock(lockfile):
        code, out = run(capsys, *argv)
    assert code == 1 and "open in an Editor" in out and "bridge commands" in out
    assert fake_editor.runs == []


def write_results(command):
    shutil.copy(FIXTURES / "nunit_results.xml", command[command.index("-testResults") + 1])


def test_btest_runs_tests_without_quit_and_prints_the_shared_summary_with_exit_5(fake_editor, project_root, capsys):
    fake_editor.on_run = write_results
    code, out = run(capsys, "btest", "--mode", "PlayMode", "--filter", "A,B")
    command = fake_editor.runs[0]
    assert "-quit" not in command
    assert command[command.index("-runTests") + 1:command.index("-runTests") + 3] == ["-testPlatform", "PlayMode"]
    assert command[command.index("-testFilter") + 1] == "A;B"
    assert code == 5
    assert out.splitlines() == ["PlayMode: 2 pass / 1 fail / 1 skip (0.5s)", "FAIL Sample.MathTests.Subtracts: Expected: 1"]


def test_btest_exits_0_when_nothing_failed(fake_editor, project_root, capsys):
    def passing(command):
        xml = (FIXTURES / "nunit_results.xml").read_text(encoding="utf-8")
        xml = xml.replace('result="Failed"', 'result="Passed"')
        Path(command[command.index("-testResults") + 1]).write_text(xml, encoding="utf-8")
    fake_editor.on_run = passing
    code, out = run(capsys, "btest")
    assert (code, out.strip()) == (0, "EditMode: 3 pass / 0 fail / 1 skip (0.5s)")


def test_btest_without_results_reports_the_log_errors(fake_editor, project_root, capsys):
    fake_editor.exit_code = 1
    fake_editor.log_text = "A.cs(1,1): error CS1002: ; expected\nnext\n"
    code, out = run(capsys, "btest")
    assert code == 6
    assert out.splitlines() == ["error: unity exit 1 and no test results were written",
                                "A.cs(1,1): error CS1002: ; expected", "next"]


def test_bbuild_runs_execute_method_and_prints_the_build_summary(fake_editor, project_root, capsys):
    fake_editor.log_text = ("Building...\nBuild completed with a result of 'Succeeded' in 42 seconds (42000 ms)\n"
                            "Total size 120 MB\nnoise\n")
    code, out = run(capsys, "bbuild", "--method", "Tools.Build.Android", "--", "-buildTarget", "Android")
    command = fake_editor.runs[0]
    assert command[command.index("-executeMethod") + 1:] == ["Tools.Build.Android", "-buildTarget", "Android"]
    assert (code, out.splitlines()) == (0, ["build Tools.Build.Android: exit 0",
                                            "Build completed with a result of 'Succeeded' in 42 seconds (42000 ms)",
                                            "Total size 120 MB"])


def test_bbuild_needs_a_class_and_method(fake_editor, project_root, capsys):
    code, out = run(capsys, "bbuild", "--method", "Build")
    assert code == 2 and "Class.Method" in out


def test_passthrough_takes_everything_after_the_bare_double_dash_verbatim():
    spec, rest = registry.resolve(["run", "--", "-quit", "-logFile", "x.log"])
    assert registry.parse_params(spec, rest) == {"passthrough": ["-quit", "-logFile", "x.log"]}


# ---- doctor ------------------------------------------------------------------------------------

@pytest.fixture
def doctor_world(project_root, monkeypatch, tmp_path):
    monkeypatch.setattr(editors, "installed_editors", lambda: {"2022.3.62f3": tmp_path / "E"})
    monkeypatch.setattr(files, "find_rg", lambda: None)
    monkeypatch.setattr(adb, "find_adb", lambda root=None: Path("C:/sdk/adb.exe"))
    monkeypatch.setattr(adb, "devices", lambda: [adb.Device("R58M1", "device", "model:SM")])
    (project_root / "Packages").mkdir()
    return project_root


def bridge_lines(out):
    return [line for line in out.splitlines() if line.split(":")[0].split(" ", 1)[1] in BRIDGE_CHECKS]


BRIDGE_CHECKS = ("bridge-enabled", "discovery", "pid", "status", "ping", "token")


def test_doctor_prints_one_line_per_check(doctor_world, capsys, fake_project):
    fake_project.bridge.respond("status", {})
    code, out = run(capsys, "doctor")
    lines = out.splitlines()
    names = [line.split(":")[0].split(" ", 1)[1] for line in lines]
    assert names == ["project", "hash", "editor", "bridge-enabled", "discovery", "pid", "status", "ping", "token",
                     "agent", "adb", "devices", "rg"]
    assert lines[2] == "ok editor: project 2022.3.62f3 installed"
    assert lines[3] == "ok bridge-enabled: on"
    assert lines[4].startswith("ok discovery: ") and lines[4].endswith(f"bridge-{fake_project.hash}.json")
    assert lines[5] == f"ok pid: {os.getpid()} alive"
    assert lines[7] == "ok ping: answers"
    assert lines[8] == "ok token: accepted"
    assert lines[11] == "ok devices: R58M1 device model:SM"
    assert lines[12].startswith("warn rg: not found")
    assert code == 0


def test_doctor_checks_no_package_manifest(doctor_world, capsys, fake_project):
    code, out = run(capsys, "doctor")
    assert "-package" not in out


def test_doctor_fails_when_the_bridge_rejects_the_token_in_the_discovery_file(doctor_world, capsys, fake_project):
    fake_project.bridge.token = "not-the-token-the-bridge-expects"
    fake_project.bridge.write_discovery()
    fake_project.bridge.token = "the-bridge-expects-this-one"
    code, out = run(capsys, "doctor")
    assert code == 1 and "FAIL token: the bridge rejected the token in the discovery file" in out
    assert "ok ping: answers" in out


def test_doctor_reports_a_bridge_the_user_turned_off(doctor_world, capsys, fake_project):
    fake_project.bridge.disable()
    code, out = run(capsys, "doctor")
    assert code == 0
    assert f"warn bridge-enabled: off for this user (Editor pid {os.getpid()})" in out
    assert "Preferences > ucli > Editor bridge" in out
    assert "discovery:" not in out and "token:" not in out


def test_doctor_reports_a_discovery_file_left_by_a_dead_editor(doctor_world, capsys, fake_project):
    fake_project.bridge.crash()
    code, out = run(capsys, "doctor")
    assert code == 0
    assert "warn pid: Editor pid" in out and "is gone (stale discovery file removed)" in out
    assert "ping:" not in out and "token:" not in out


def test_doctor_does_not_ping_a_bridge_that_is_reloading(doctor_world, capsys, fake_project):
    fake_project.bridge.begin_reload()
    code, out = run(capsys, "doctor")
    assert code == 0
    assert "status: port=" in out and "reloading" in out
    assert "warn ping: not checked while the Editor reloads" in out
    assert "warn token: not checked while the Editor reloads" in out


def test_doctor_a_bridge_that_does_not_answer_is_a_warning_and_the_token_is_not_tried(doctor_world, capsys, fake_project):
    fake_project.bridge.close_editor()
    code, out = run(capsys, "doctor")
    assert code == 0
    assert f"warn ping: port {fake_project.bridge.port} does not answer" in out
    assert "warn token: not checked (no ping)" in out


def test_doctor_without_an_editor_warns_instead_of_failing(doctor_world, capsys, fake_project):
    forget_editor(fake_project)
    code, out = run(capsys, "doctor")
    assert code == 0 and "warn bridge: no discovery file" in out
    assert bridge_lines(out) == []


def test_doctor_a_check_that_raises_becomes_a_fail_line_and_the_rest_still_print(doctor_world, capsys, monkeypatch):
    monkeypatch.setattr(adb, "devices", lambda: (_ for _ in ()).throw(RuntimeError("adb exploded")))
    code, out = run(capsys, "doctor")
    assert code == 1 and "FAIL devices: RuntimeError: adb exploded" in out and "warn rg:" in out


def test_py_scan_accepts_globs_that_are_not_plain_extensions(tmp_path):
    (tmp_path / "I2Languages.asset").write_bytes(b"mTerms:")
    (tmp_path / "Other.asset").write_bytes(b"mTerms:")
    assert files.py_scan(b"mTerms:", ["I2*.asset"], [tmp_path]) == [(tmp_path / "I2Languages.asset").as_posix()]
