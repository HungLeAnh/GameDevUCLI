import pytest


@pytest.fixture(autouse=True)
def status_dir(monkeypatch):
    """Live tests talk to the real Editor: undo the root conftest's isolated ~/.unity-mcp."""
    monkeypatch.delenv("UNITY_MCP_STATUS_DIR", raising=False)


@pytest.fixture(autouse=True)
def state_home(monkeypatch):
    """Live tests read the real agent port file: undo the root conftest's isolated ~/.ucli."""
    monkeypatch.delenv("UCLI_HOME", raising=False)
