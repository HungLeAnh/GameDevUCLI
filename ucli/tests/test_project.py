import json

from ucli import project


def test_project_hash_matches_the_value_mcp_for_unity_uses():
    assert project.project_hash("D:/Projects/Example/Assets") == "ab72bf1e"


def test_data_path_uses_forward_slashes_and_assets_suffix(tmp_path):
    root = tmp_path.resolve()
    path = project.data_path(root)
    assert "\\" not in path
    assert path.endswith("/Assets")
    assert path == root.as_posix() + "/Assets"


def test_find_project_root_walks_up_from_a_nested_folder(tmp_path):
    (tmp_path / "Assets" / "A" / "B").mkdir(parents=True)
    (tmp_path / "ProjectSettings").mkdir()
    assert project.find_project_root(tmp_path / "Assets" / "A" / "B") == tmp_path


def test_find_project_root_returns_none_outside_a_project(tmp_path):
    (tmp_path / "just" / "folders").mkdir(parents=True)
    assert project.find_project_root(tmp_path / "just" / "folders") is None


def test_find_project_root_requires_both_assets_and_project_settings(tmp_path):
    (tmp_path / "Assets").mkdir()
    assert project.find_project_root(tmp_path) is None


def write_status(status_dir, hash_, text, encoding="utf-8"):
    (status_dir / f"unity-mcp-status-{hash_}.json").write_bytes(text.encode(encoding) if isinstance(text, str) else text)


def test_read_status_parses_the_real_file_shape(status_dir):
    write_status(status_dir, "abcd1234", json.dumps({
        "unity_port": 6403, "reloading": False, "reason": "ready", "unity_version": "2022.3.62f3",
        "last_heartbeat": "2026-12-02T09:27:48.9398796Z", "project_name": "x"}))
    status = project.read_status("abcd1234")
    assert status == project.BridgeStatus(port=6403, reloading=False, reason="ready",
                                          unity_version="2022.3.62f3", heartbeat="2026-12-02T09:27:48.9398796Z")


def test_read_status_tolerates_bom_and_trailing_nul_padding(status_dir):
    body = json.dumps({"unity_port": 6401, "reloading": True, "reason": "reloading"})
    write_status(status_dir, "abcd1234", b"\xef\xbb\xbf" + body.encode() + b"\x00" * 64)
    status = project.read_status("abcd1234")
    assert status.port == 6401 and status.reloading is True


def test_read_status_treats_an_all_nul_file_as_missing(status_dir):
    write_status(status_dir, "abcd1234", b"\x00" * 128)
    assert project.read_status("abcd1234") is None


def test_read_status_treats_invalid_json_as_missing(status_dir):
    write_status(status_dir, "abcd1234", "{not json")
    assert project.read_status("abcd1234") is None


def test_read_status_returns_none_when_file_is_absent(status_dir):
    assert project.read_status("00000000") is None


def test_read_status_rejects_a_file_without_a_port(status_dir):
    write_status(status_dir, "abcd1234", json.dumps({"reloading": False}))
    assert project.read_status("abcd1234") is None


def test_read_port_file_is_the_fallback_source_of_the_port(status_dir):
    (status_dir / "unity-mcp-port-abcd1234.json").write_text(json.dumps({"unity_port": 6405}), encoding="utf-8")
    assert project.read_port_file("abcd1234") == 6405


def test_read_port_file_returns_none_on_garbage(status_dir):
    (status_dir / "unity-mcp-port-abcd1234.json").write_bytes(b"\x00\x00")
    assert project.read_port_file("abcd1234") is None
