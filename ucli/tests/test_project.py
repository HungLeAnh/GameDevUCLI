from ucli import project


def test_project_hash_matches_the_value_the_editor_side_computes():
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
