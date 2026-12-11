---
name: ucli
description: Drive the Unity Editor, the running game and project files from the shell with the ucli CLI. Use it for Editor edits, Play-mode UI and game state, Android device runs, and asset lookups, where its compact text output saves tokens.
---

# ucli

Token-lean CLI for a Unity project. One fact per line by default; `--json` returns raw data.

The commands under **Common commands** below need no `ucli help` call. For any other group, run `ucli help <group>` first. `ucli help` lists every group and `ucli help --markdown` is the full reference.

## Common commands

- Look at a scene without opening it for the user: `ucli scene load <path> --additive true`. Nothing is closed or saved. `ucli scene list` shows what is loaded.
- Every object of a hierarchy, inactive ones included: `ucli scene tree --root <rootName> --depth 9`. One line per object: `name [Comp1,Comp2] (inactive)`. Read the components here instead of writing C#.
- Find objects: `ucli go find <exact name> --inactive`, or `--by component|tag|path`. The name must match exactly.
- Add or change a component: `ucli comp add <path> <Type> --by by_path --set field=value --set "vec=[1,2,1]"`. Use `comp set` when it is already there. A path is `Root/Child/Name` with no leading `/`.
- Many edits: write one ucli line per edit (without the `ucli` word) to a text file, then `ucli batch --file <file>`. It is one round trip.
- Save a scene that is not the active one: `ucli exec "UnityEditor.SceneManagement.EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetSceneByPath(\"<path>\"))"`. `ucli scene save` saves the active scene only.
- Code loop: edit the `.cs` file, then `ucli refresh --wait`, which prints compile errors. Then run `ucli test run --mode EditMode --assembly <asm>`, which prints `P pass / F fail` and the failures.
- Console: `ucli console errors --new`.
- C#: a one-line expression is `ucli exec "<expr>"`. For several lines, write a `.cs` file with the Write tool, then run `ucli exec --file <file>`.

## Calling ucli from Claude Code

- Put one `ucli` command in each Bash call. Don't chain it with `cd`, `python`, `grep` or `mkdir`, and don't use heredocs. Permission rules often refuse compound commands, and they refuse any `{` that sits next to a quote, which C# is full of.
- ucli finds the project from the working directory, so no `cd` is needed when the session runs in the project.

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
- `dev`: Android device through adb
- `doctor`: environment checks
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

- Several bridge calls: `ucli batch` reads lines from stdin or a file; consecutive bridge lines share one round trip.
- Read the screen with `ucli ui` and act on `#id`s with `click` or `wait-ui`; they beat a `shot`.
- Use `get`, `dump` and `find` before `exec`. They do not compile. `exec` runs C# with the `U.*` helpers.
- `console --new` returns only entries added since the previous `--new` read.
- `ucli here` is the one-line game state; `ucli x <alias>` runs a project shortcut from `.ucli/config.toml`.

## Caveats

- The Editor runs bridge calls one at a time on its main thread; parallel calls only queue, so run them in order.
- `error: ... turned off`: the user switched the bridge off in Preferences > ucli. A stuck test job after a killed run: `ucli test clear`.
- Git Bash rewrites `/` arguments into Windows paths; prefix the call with `MSYS_NO_PATHCONV=1`.
- With Run In Background off, the game pauses when the Editor loses focus, so Play-mode calls time out.
- While `ucli status` shows `compiling=yes`, wait with `ucli refresh --wait` before editing.
