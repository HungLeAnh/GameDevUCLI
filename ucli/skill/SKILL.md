---
name: ucli
description: Drive the Unity Editor, the running game and project files from the shell with the ucli CLI. Use it for Editor edits, Play-mode UI and game state, Android device runs, and asset lookups, where its compact text output saves tokens.
---

# ucli

Token-lean CLI for a Unity project. One fact per line by default; `--json` returns raw data.

The commands below need no `ucli help`; for other groups run `ucli help <group>` first. Skip `ucli status` and `scene list` checks: a command fails with a clear error when the Editor isn't ready.

## Common commands

- Objects by name pattern in any scene, inactive included: `ucli go match "Btn_*" --scene <path> --inactive [--has Button] [--missing Image]`. A scene that isn't open is loaded for the call and closed again. Output: `/path [Comps] active|inactive`.
- One component on many objects in one call: `ucli comp ensure BoxCollider --scene <path> --match "Enemy_*" --inactive --set isTrigger=true --set "size=[1,2,1]" --save`. It adds the component where missing, sets it where present, and prints each object with the values read back, so no separate check is needed.
- Whole hierarchy with components: `ucli scene load <path> --additive true`, then `ucli scene tree --root <rootName> --depth 9`.
- Single object: `ucli go find <exact name> --inactive`; `ucli comp add|set <Root/Child> <Type> --by by_path --set field=value`. Many lines: `ucli batch --file <file>`.
- Code loop: edit the file, `ucli refresh --wait` (prints compile errors), then `ucli test run --mode EditMode --assembly <asm>`.
- C#: `ucli exec "<expr>"` for one line. Otherwise Write ONE `.cs` file that does everything (load, change, save, verify, close) and returns a short report, then `ucli exec --file <file>`.
- From Claude Code: one `ucli` command per Bash call; no `cd`, chaining or heredocs (permission rules refuse them, and any `{` next to a quote).

## Groups (one line per family)

- `status` `call` `batch` `help`: Editor state, a raw bridge call by wire type, many lines in one run, help
- `editor` `refresh` `menu` `build` `pkg`: play and stop, asset refresh, menu items, builds, packages
- `scene` `go` `comp` `prefab` `tag` `layer`: scenes, GameObjects, components, prefabs, tags and layers
- `asset` `script` `so` `mat` `shader` `tex` `refs` `missing` `loc`: assets, scripts, ScriptableObjects, materials, shaders, textures, references, localization
- `get` `set` `dump` `find` `invoke` `reflect`: UcliPath reflection on live objects; `reflect` searches types
- `exec` `snip`: C# run in the Editor; saved snippets
- `console` `elog`: console entries; Editor.log tail and errors
- `test` `btest` `run` `bbuild` `open` `close` `editors`: tests, batch-mode Unity, builds, Editor lifecycle
- `ui` `click` `wait-ui` `here` `shot` `rec` `replay` `snap` `diff`: the running game through the agent (UI, taps, screenshots, recordings)
- `anim` `cam` `gfx` `phys` `vfx` `uitk` `pb` `prof` `gen`: animation, cameras, render pipeline, physics, VFX, UI Toolkit, ProBuilder, profiler, generated assets
- `dev` `doctor`: Android device through adb; environment checks
- `x` `config` `install-skill`: project aliases, the project config file, this skill

## Routing

- Edit mode: commands go to ucli's own Editor bridge (loopback, per-session token, found through `~/.ucli/bridge-<hash>.json`). `ucli status` shows the mode; `ucli doctor` checks the bridge.
- Play mode: `get`, `set`, `dump`, `find`, `here`, `ui` and `click` go to the in-game agent while it answers.
- `-d [serial]`: the same agent-side commands go to an Android dev build through `adb forward`. Bridge commands ignore `-d`.
- The agent needs its per-launch token. ucli reads it by itself: from the Editor port file, or on a device with `run-as <package> cat files/ucli-agent.json` (the app's private internal storage), then from the game's own `UCLI-AGENT` logcat line.
  - `error: bad or missing agent token`: the token file is stale. Restart Play mode or the app.
  - `error: no agent token on the device`: the dev build is not running, it is not a Development Build (`run-as` needs one), or it never logged `UCLI-AGENT`. `ucli dev log --grep UCLI-AGENT` shows the line.
- Only Development builds run the agent. A release build that would include it fails on purpose, both from the `UCLI_AGENT` define and from the compiled `Ucli.Runtime` assembly.
- Offline commands (`refs`, `loc`, `elog`, `editors`, `doctor`) need no Editor. `open`, `run`, `btest` and `bbuild` start or batch Unity.

## Habits

- Read the screen with `ucli ui` and act on `#id`s with `click` or `wait-ui`; they beat a `shot`.
- Use `get`, `dump` and `find` before `exec`. They do not compile. `exec` runs C# with the `U.*` helpers.
- `console --new` returns only entries added since the previous `--new` read.
- `ucli here` is the one-line game state; `ucli x <alias>` runs a project shortcut from `.ucli/config.toml`.

## Caveats

- The Editor runs bridge calls one at a time on its main thread; parallel calls only queue, so run them in order.
- `error: ... turned off`: the user switched the bridge off in Preferences > ucli. A stuck test job after a killed run: `ucli test clear`.
- Git Bash rewrites arguments that start with `/` into Windows paths: write `Root/Child`, not `/Root/Child`. Don't prefix `MSYS_NO_PATHCONV=1` (permission rules then refuse the call).
- With Run In Background off, the game pauses when the Editor loses focus, so Play-mode calls time out.
