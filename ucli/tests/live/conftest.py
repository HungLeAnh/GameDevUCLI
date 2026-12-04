import pytest


@pytest.fixture(autouse=True)
def state_home(monkeypatch):
    """Live tests read the real discovery and agent port files: undo the root conftest's isolated ~/.ucli."""
    monkeypatch.delenv("UCLI_HOME", raising=False)
