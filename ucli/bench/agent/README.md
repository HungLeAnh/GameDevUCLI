# Agent benchmark: Unity MCP vs ucli

`../compare.py` times single commands. This benchmark measures something different: an agent doing a whole task. It runs the same model with the same prompt from the same project state, and only the Unity tool differs. The result is what an agent session really costs: tokens, turns and time, plus whether the task was done right.

## How a run works

1. The task's pristine fixture (`fixtures/Tn/__bench`) replaces `Assets/__bench` in the project, and the Editor refreshes.
2. `claude -p "<task>" --output-format json` runs headless in the project, with one arm's tools:

   | arm | Unity tool | skill installed for the run |
   |---|---|---|
   | `mcp` | MCP for Unity only (`mcp-unity.json`), ucli denied | none |
   | `ucli-pilot1` | ucli only, no MCP server | `skills/ucli-pilot1.md` (the skill of the first pilot) |
   | `ucli` | ucli only, no MCP server | `../../skill/SKILL.md` (the current one) |

   Every arm also gets `Read`, `Grep`, `Glob`, `Edit` and `Write`, plus read-only Bash (`grep`, `ls`, `cat`, `head`, `wc`).
3. An independent checker grades the project files and the test runner. It never trusts the agent's own summary.
4. Anything the agent changed outside `Assets/__bench` is restored. Files that were dirty before the run come back from backups in `~/.ucli/agent-bench/`.
5. A row goes to `results/<label>.jsonl`:
   - pass or fail, and the checker's detail;
   - turns, tokens (input, cache write, cache read, output), API-list cost, wall time;
   - from the session transcript: tool calls, Unity tool calls, the characters Unity tools returned, `ucli help` calls, permission denials.

## Tasks

| id | kind | what the checker requires |
|---|---|---|
| T1 | read | Find the 5 Buttons without an Image on the same object, out of 24. One of them is inactive, and one has its Image only on a child. The scene must be unchanged. |
| T2 | edit | Give all 13 `Enemy_*` objects, including inactive and nested ones, exactly one BoxCollider that is a trigger with size (1, 2, 1). `EnemySpawner`, `enemy_14_lowercase`, the `Ally_*` objects and `Enemy_08`'s SphereCollider must be unchanged. |
| T3 | code loop | Fix a script that doesn't compile so that 4/4 EditMode tests pass. The tests must not be edited. |
| T4 | remove (held out) | Remove the 6 AudioSources that have no clip, including inactive and nested ones. One object carries an empty source and a source with a clip. The 5 with clips stay, and nothing else changes. |
| T5 | create (held out) | Make the prefab `Coin`: CircleCollider2D (trigger, radius 0.5), Rigidbody2D (Kinematic), one child `Shadow` at (0, -0.5, 0) with only a Transform. No `Coin` may be left in an open scene. |

`make_scenes.cs` built the T1 and T2 scenes, by running `ucli exec --file make_scenes.cs`. `reference/` holds solutions that pass the checkers. They were used to validate the checkers before any agent ran.

## Running it

```
python bench.py run --project D:/UnityProject/dw-production-source --label <date>-<name> --reps 3 --arms mcp,ucli
python bench.py report --label <date>-<name>
```

Before you run it:
- The Editor must be open on the project, with no unsaved or extra scenes. The run refuses to start otherwise.
- The project needs both `com.gamedev.ucli` and `com.coplaydev.unity-mcp`.

While it runs:
- It swaps `~/.claude/skills/ucli/SKILL.md` for each ucli arm, and puts the original back at the end.
- One run takes about 1 minute.

## Results so far (DW, Opus 5.5, medians of 3)

Pilot 2 (`results/2026-12-11-pilot2.jsonl`, 27 runs, all three arms):

| task | arm | pass | tokens | cost $ | turns | time s |
|---|---|---|---|---|---|---|
| T1 read | mcp | 2/3 | 661k | 0.432 | 11 | 60 |
| | ucli-pilot1 | 2/2* | 797k | 0.490 | 16 | 112 |
| | ucli | 3/3 | 555k | 0.430 | 11 | 42 |
| T2 edit | mcp | 3/3 | 425k | 0.334 | 7 | 56 |
| | ucli-pilot1 | 3/3 | 463k | 0.353 | 13 | 45 |
| | ucli | 3/3 | 638k | 0.347 | 12 | 37 |
| T3 code | mcp | 3/3 | 603k | 0.338 | 14 | 52 |
| | ucli-pilot1 | 3/3 | 402k | 0.256 | 12 | 35 |
| | ucli | 3/3 | 456k | 0.266 | 12 | 34 |

\* A third run stopped on an API safety error before doing anything, so it is left out.

- The one failed `mcp` run never called MCP. The agent grepped the scene YAML and counted an inactive button that has an Image.
- Summed over the three tasks, the current `ucli` arm comes out:
  - against `mcp`: 6% cheaper, 2% fewer tokens, 32% less wall time;
  - against `ucli-pilot1`: 5% cheaper.
- T3 (compile and test) is the clear win for ucli, at about 21% cheaper. T1 and T2 are within noise on cost.
- T2 costs ucli extra turns because multi-line C# takes two calls: Write a `.cs` file, then `exec --file`. MCP's `execute_code` takes the code in one call. A heredoc doesn't help, because Claude Code refuses a `{` next to a quote in Bash.

Pilot 3 (`results/2026-12-11-pilot3.jsonl`, 30 runs, `mcp` vs `ucli`). The skill now has `go match` and `comp ensure`. T4 and T5 are held out: the skill has no recipe for them.

| task | mcp cost / tokens / time | ucli cost / tokens / time |
|---|---|---|
| T1 read | $0.400 / 545k / 65 s | $0.344 / 396k / 30 s |
| T2 edit | $0.343 / 365k / 53 s | $0.318 / 463k / 36 s |
| T3 code | $0.359 / 669k / 87 s | $0.265 / 400k / 85 s |
| T4 remove (held out) | $0.386 / 430k / 65 s | $0.374 / 526k / 46 s |
| T5 prefab (held out) | $0.284 / 357k / 40 s | $0.296 / 458k / 27 s |
| sum of medians | $1.773 / 2.37M / 310 s | $1.596 / 2.24M / 226 s |

- All 30 runs passed.
- Summed over the five tasks, ucli was 10% cheaper, used 5% fewer tokens and took 27% less time.
- ucli still uses more turns and more tokens on T2, T4 and T5, yet it is cheaper or about the same. Most of its extra tokens are cache reads, which cost much less than the cache writes MCP pays to load its tool schemas.
- T2 after the fixes (`results/2026-12-11-pilot3b-t2.jsonl`):
  - `comp ensure` now prints the values it read back, and the skill no longer recommends a `MSYS_NO_PATHCONV=1` prefix (permission rules refused those calls).
  - T2 did not get cheaper (median $0.329). The agent still writes C# to inspect the existing BoxCollider's values first, because `go match` lists component names but not their fields.

## Caveats

- These are 3 tasks, in one project, on one model. Read the numbers as a pilot.
- The current `SKILL.md` has recipes for this kind of work: inspect a scene, edit many objects, the compile-and-test loop. Add held-out tasks before you trust a win.
- Pilot 1 (`results/2026-12-11-pilot1.jsonl`) ran without the read-only Bash for any arm.
- Cost is the CLI's API-list estimate, not what a subscription is billed.
