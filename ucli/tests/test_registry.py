"""The spec registry: one spec per (group, name), every group word backed by the module that registers it."""
import pytest

from ucli import cli, registry, runner
from ucli.context import Context
from ucli.groups import GROUP_MODULES, load_all
from ucli.registry import Spec


def test_registering_the_same_group_and_name_twice_is_refused(monkeypatch):
    monkeypatch.setattr(registry, "_specs", {})
    registry.register(Spec(group="dup", name="x", route="local"))
    with pytest.raises(ValueError, match="dup x"):
        registry.register(Spec(group="dup", name="x", route="local"))


def test_load_all_registers_exactly_the_words_in_group_modules():
    load_all()
    assert set(registry.groups()) == set(GROUP_MODULES)


@pytest.mark.parametrize("module_name", sorted(set(GROUP_MODULES.values())))
def test_each_group_module_registers_exactly_the_words_mapped_to_it(module_name, monkeypatch):
    import importlib
    monkeypatch.setattr(registry, "_specs", {})
    importlib.reload(importlib.import_module(f"ucli.groups.{module_name}"))
    expected = {word for word, module in GROUP_MODULES.items() if module == module_name}
    assert set(registry.groups()) == expected


def test_asset_refs_has_a_longer_default_timeout_than_the_global_one():
    load_all()
    assert registry.find("asset", "refs").default_timeout > Context().timeout


def test_spec_default_timeout_applies_unless_the_user_passed_timeout(monkeypatch):
    seen = []
    monkeypatch.setattr(runner, "execute", lambda ctx, spec, params: seen.append(ctx.timeout))
    spec = Spec(group="slowcmd", name=None, route="local", default_timeout=180.0)
    ctx, _ = cli.parse_globals([])
    cli.dispatch(ctx, spec, [])
    ctx, _ = cli.parse_globals(["--timeout", "5"])
    cli.dispatch(ctx, spec, [])
    assert seen == [180.0, 5.0]
