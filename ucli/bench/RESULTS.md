# ucli benchmark results

Run: `python bench/compare.py --markdown`, started from a Unity 2022.3 project with the Editor open
and not in Play mode. One run, read-only, scenarios run one after another (never in parallel).

Method:
- **raw chars**: the `result` objects the bridge (or agent) returns for the same question, serialised as JSON. Where an
  MCP client needs several calls (tree depth 2, find by component), the replies of all of them are summed.
- **ucli chars**: stdout of `ucli` with its default output (no `--json`, no `--max-chars`).
- **ms**: wall time of each side, in-process, after one untimed warm-up per side. Both sides pay the same
  bridge connection. Interpreter start-up is not in the table; a subprocess `ucli status` took 210 ms wall.
- Scenario 6 (`ui` in Play mode) was skipped: the Editor was not playing, and the run did not enter Play mode.

| scenario | raw chars | ucli chars | saved | raw ms | ucli ms | note |
|---|---:|---:|---:|---:|---:|---|
| status | 1540 | 49 | 97% | 98 | 99 | exit 0 |
| console errors | 6039 | 3683 | 39% | 100 | 99 | exit 0 |
| scene tree depth 2 | 8632 | 1003 | 88% | 594 | 202 | exit 0 |
| go find by component | 1506 | 153 | 90% | 297 | 198 | exit 0 |
| exec expression | 117 | 12 | 90% | 100 | 100 | exit 0 |
| ui in Play mode | - | - | - | - | - | skipped: Editor not in Play mode |
| **totals (5)** | **17834** | **4900** | **73%** | **1189** | **698** | |

Notes:
- The ms columns are close to 100 ms for the single-call scenarios on both sides. That floor is the bridge round trip
  and the connection, not ucli's own work. Multi-call scenarios (tree, find) are where ucli's batching shows.
- `console errors` saves the least because ucli prints the deduplicated `E|W message ×count file:line` form, and the
  bridge's JSON for the same entries is already compact; the saving comes from dropping the stack and duplicate entries.
- A first run used `Camera` for the component search. The open scene has no Camera, so ucli printed `no matches` and the
  row measured an empty result. The scenario was changed to `Canvas` (present in the open scene) and the benchmark rerun
  once; only the rerun is recorded here.
- The first run also showed `exec` costing about 13.7 s on the raw side from a one-time compile, which the ucli side then
  reused. Each side now gets one untimed warm-up per scenario, which removed that asymmetry.
