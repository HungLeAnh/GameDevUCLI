"""meta commands: aliases (`x`), `config init`, `help --markdown`, `install-skill`, and the shipped SKILL.md."""
import re
from pathlib import Path

from ucli import cli, projconfig, registry
from ucli.groups import GROUP_MODULES, load_all

ROOT = Path(__file__).resolve().parents[1]
SKILL_SOURCE = ROOT / "skill" / "SKILL.md"
SKILL_MAX_LINES = 60
EDITOR_STATE = {"unity": {"unity_version": "2022.3.62f3"}}


def run(capsys, *argv) -> tuple[int, str]:
    code = cli.main(list(argv))
    return code, capsys.readouterr().out


def write_config(root: Path, text: str) -> Path:
    path = root / ".ucli" / "config.toml"
    path.parent.mkdir(exist_ok=True)
    path.write_text(text, encoding="utf-8")
    return path


# ---- x: aliases ----------------------------------------------------------------------------------

def test_alias_runs_its_line_with_the_arguments_appended(fake_project, capsys):
    write_config(fake_project.root, '[aliases]\nstate = "call get_editor_state"\n')
    fake_project.bridge.respond("get_editor_state", EDITOR_STATE)
    code, _ = run(capsys, "x", "state", "verbose=1")
    assert code == 0
    assert fake_project.bridge.requests_of("get_editor_state") == [{"verbose": 1}]


def test_appended_arguments_are_not_split_again_on_spaces(fake_project, capsys):
    write_config(fake_project.root, '[aliases]\nstate = "call get_editor_state"\n')
    fake_project.bridge.respond("get_editor_state", EDITOR_STATE)
    run(capsys, "x", "state", "note=two words")
    assert fake_project.bridge.requests_of("get_editor_state") == [{"note": "two words"}]


def test_x_without_a_name_lists_the_aliases_with_their_lines(fake_project, capsys):
    write_config(fake_project.root, '[aliases]\nhome = "click Btn_Home"\nstate = "call get_editor_state"\n')
    code, out = run(capsys, "x")
    lines = out.splitlines()
    assert code == 0
    assert len(lines) == 2
    assert lines[0].split() == ["home", "click", "Btn_Home"]
    assert lines[1].split() == ["state", "call", "get_editor_state"]


def test_x_without_a_project_config_says_there_are_no_aliases(fake_project, capsys):
    code, out = run(capsys, "x")
    assert code == 0
    assert "no aliases" in out and "config init" in out


def test_unknown_alias_is_a_usage_error(fake_project, capsys):
    write_config(fake_project.root, '[aliases]\nstate = "call get_editor_state"\n')
    code, out = run(capsys, "x", "nope")
    assert code == 2
    assert out.startswith("error: unknown alias 'nope'")


def test_an_alias_may_not_run_x_itself(fake_project, capsys):
    write_config(fake_project.root, '[aliases]\nloop = "x loop"\n')
    code, out = run(capsys, "x", "loop")
    assert code == 2
    assert "cannot run x" in out


# ---- config init ---------------------------------------------------------------------------------

def test_config_init_writes_a_commented_example_that_loads_as_empty(fake_project, capsys):
    code, out = run(capsys, "config", "init")
    path = fake_project.root / ".ucli" / "config.toml"
    text = path.read_text(encoding="utf-8")
    assert code == 0 and str(path) in out
    assert "[here" in text and "[aliases]" in text
    assert all(not line.strip() or line.lstrip().startswith("#") for line in text.splitlines())
    assert projconfig.load(fake_project.root) == projconfig.ProjectConfig()


def test_config_init_never_overwrites_an_existing_file(fake_project, capsys):
    original = '[aliases]\nkeep = "status"\n'
    path = write_config(fake_project.root, original)
    code, out = run(capsys, "config", "init")
    assert code == 1
    assert "not overwritten" in out
    assert path.read_text(encoding="utf-8") == original


def test_config_init_outside_a_project_exits_3(tmp_path, status_dir, monkeypatch, capsys):
    monkeypatch.chdir(tmp_path)
    monkeypatch.delenv("UCLI_PROJECT", raising=False)
    code, out = run(capsys, "config", "init")
    assert code == 3
    assert out.startswith("error: not inside a Unity project")


# ---- help --markdown -----------------------------------------------------------------------------

def test_help_markdown_has_a_section_for_every_group_word(capsys):
    code, out = run(capsys, "help", "--markdown")
    assert code == 0
    for word in GROUP_MODULES:
        assert f"## `{word}`" in out, word


def test_help_markdown_lists_every_action_with_its_arguments(capsys):
    _, out = run(capsys, "help", "--markdown")
    load_all()
    for group in GROUP_MODULES:
        for spec in registry.specs_of(group):
            assert registry.usage_line(spec) in out, registry.usage_line(spec)


# ---- install-skill -------------------------------------------------------------------------------

def test_install_skill_copies_the_skill_into_the_home_claude_folder(temp_home, tmp_path, monkeypatch, capsys):
    monkeypatch.chdir(tmp_path)
    code, out = run(capsys, "install-skill")
    target = temp_home / ".claude" / "skills" / "ucli" / "SKILL.md"
    assert code == 0
    assert target.read_bytes() == SKILL_SOURCE.read_bytes()
    assert str(target) in out


def test_install_skill_replaces_an_older_copy(temp_home, tmp_path, monkeypatch, capsys):
    monkeypatch.chdir(tmp_path)
    target = temp_home / ".claude" / "skills" / "ucli" / "SKILL.md"
    target.parent.mkdir(parents=True)
    target.write_text("old", encoding="utf-8")
    run(capsys, "install-skill")
    assert target.read_bytes() == SKILL_SOURCE.read_bytes()


def test_install_skill_to_project_writes_under_the_project_claude_folder(fake_project, temp_home, capsys):
    code, _ = run(capsys, "install-skill", "--to-project")
    target = fake_project.root / ".claude" / "skills" / "ucli" / "SKILL.md"
    assert code == 0
    assert target.read_bytes() == SKILL_SOURCE.read_bytes()
    assert not (temp_home / ".claude").exists()


def test_install_skill_to_project_outside_a_project_exits_3(tmp_path, status_dir, temp_home, monkeypatch, capsys):
    monkeypatch.chdir(tmp_path)
    monkeypatch.delenv("UCLI_PROJECT", raising=False)
    code, out = run(capsys, "install-skill", "--to-project")
    assert code == 3
    assert out.startswith("error: not inside a Unity project")


# ---- SKILL.md ------------------------------------------------------------------------------------

def test_skill_is_short_and_has_the_ucli_frontmatter():
    lines = SKILL_SOURCE.read_text(encoding="utf-8").splitlines()
    assert len(lines) <= SKILL_MAX_LINES
    assert lines[0] == "---"
    assert "name: ucli" in lines[1:6]
    assert any(line.startswith("description:") for line in lines[1:6])


def test_every_group_word_the_skill_mentions_exists_in_the_registry():
    load_all()
    known = set(registry.groups())
    text = SKILL_SOURCE.read_text(encoding="utf-8")
    mentioned = set(re.findall(r"`ucli ([a-z][a-z0-9-]*)", text))
    for line in text.splitlines():
        if line.startswith("- `"):
            mentioned.update(re.findall(r"`([a-z][a-z0-9-]*)`", line.split(":", 1)[0]))
    assert mentioned - known == set()


def test_skill_names_every_group_word_once():
    text = SKILL_SOURCE.read_text(encoding="utf-8")
    family_heads = [line.split(":", 1)[0] for line in text.splitlines() if line.startswith("- `")]
    covered = [word for head in family_heads for word in re.findall(r"`([a-z][a-z0-9-]*)`", head)]
    assert sorted(set(GROUP_MODULES) - set(covered)) == []
    assert len(covered) == len(set(covered)), "a group word sits on two family lines"
