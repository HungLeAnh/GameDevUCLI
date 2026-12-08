# ucli own-bridge results (final integration, 2026-12-08)

Project: atlantis (`D:/UnityProject/ai-source-client-2025`, Unity 2022.3.62f3, Built-in pipeline). DailyCooking
(Unity 6000.6) was skipped by the developer: suite (c) and every DailyCooking golden are not run.

The package was installed three ways: `file:` (+ `testables`) for the live suites and EditMode, `git+file:` at the
branch head (no `testables`) for the goldens whose output depends on the install, and the shipped `git` install after
every run.

## Test suites

| suite | MCP for Unity | result |
|---|---|---|
| pytest, non-live | n/a | 1623 pass / 59 skip / 0 fail (the skips are the live tests) |
| EditMode `Ucli.Tests.Editor` | installed | 1355 pass / 0 fail / 46 inconclusive (45 ProBuilder absent, 1 the open scene has a camera) |
| live (b): `tests/live` without `test_live_gen.py` | installed | 50 pass / 2 skip / 1 xpass |
| live (a): same | removed | 48 pass / 4 skip / 1 xpass / 0 fail |
| live (c): DailyCooking | removed | not run (DailyCooking skipped) |

- Skips: `UCLI_LIVE_SCRIPTS` and `UCLI_LIVE_MINIMISE` are opt-ins (both runs). In (a) the two tests that measure
  against MCP for Unity's own bridge skip because it is not installed.
- The xpass is the 30 ms round-trip median test (marked xfail because an unfocused Editor ticks its main loop about
  every 100 ms); it passed in both runs.
- The first (a) run failed those two MCP-only tests: they read MCP for Unity's port file, which outlives the package's
  removal, and connected to a closed port. They now check the project's manifest first.
- The `gen` live tests (`UCLI_LIVE_GEN=1`) make paid provider calls and were never run.

## Goldens (`tools/compare_goldens.py`, atlantis)

- Full sweep, MCP installed, `file:` install: 250/254 match. The four that did not:
  - `asset.delete`: a ghost GUID in MCP's own fixture setup. Matches when the setup runs through this checkout.
  - `pkg.list-packages`, `test.list`, `test.run`: caused by the `file:` install (`source` Local instead of Git; the
    `testables` entry adds the package's own tests, 1594 instead of 191). With the install switched to
    `git+file:///D:/Tools/GameDevUCLI?path=/ucli/unity#2697153` and no `testables`: 3/3 match.
- MCP removed, `file:` install, fixture setup through this checkout: status, scene, go, comp, asset, editor, exec,
  console (50 commands): 49/50 match. `editor.selection` did not: MCP's `prefab create` (a setup step) selects the new
  prefab asset and ours did not. Fixed (`prefab create` now selects it, without a `Select ...` undo group name, as
  MCP); after the fix, editor + prefab + go (28 commands, MCP installed, setup through this checkout): 28/28 match.
- `scene.active` / `scene.list`: the setup now marks the golden scene dirty, as the goldens record (2697153).

## Latency (`bench/compare.py`, 5 runs per scenario after one warm-up, read-only)

| scenario | MCP installed, median ms | MCP removed, median ms |
|---|---:|---:|
| status | 2 | 100 |
| console errors | 4 | 102 |
| scene tree depth 2 | 2 | 99 |
| go find by component | 2 | 100 |
| exec expression | 16 | 100 |
| bridge round trip (`status` request) | 2 | 100 |
| subprocess `ucli status` (interpreter start-up included) | 111 | 211 |

- The two columns do not compare the installs. The MCP-removed run was taken with the Editor in the background: an
  unfocused Editor ticks its main loop about every 100 ms and every main-thread request waits for the next tick (MCP
  for Unity's bridge too). The MCP-installed run had the Editor ticking freely.
- The `ui` scenario needs Play mode and was skipped in both runs.
- The earlier token-saving table (raw MCP JSON against ucli text) measured the MCP path, which no longer exists.
