# Spec: ucli's own Editor bridge (no dependency on com.coplaydev.unity-mcp)

> **Status: confirmed and reviewed by the developer (2026-12-04).** To revise, comment with `@bee <note>` and rerun
> `/bee:spec-writer`.

## Overview

ucli's Editor commands go through MCP for Unity's bridge today. That couples ucli to an unpinned third-party package
whose action names can change upstream, and to a bridge that drops the older client when a new one connects (one
mix with Claude Code's MCP server stalled for 301 s). This work gives `com.gamedev.ucli` its own Editor bridge and
its own implementation of every tool ucli calls, so a project can remove `com.coplaydev.unity-mcp` entirely and
keep every ucli command working. Nothing gets slower, and the security is at least what the in-game agent already has.

## Decisions (confirmed)

1. **Approach: own bridge, everything reimplemented.** ucli ships its own Editor bridge and its own handlers for
   every tool it calls today (~35 tools), long-tail groups included (`anim`, `cam`, `gfx`, `pb`, `phys`, `pkg`,
   `build`, `prof`, `vfx`, `mat`, `shader`, `tex`, `so`, `uitk`). Handlers may be written fresh or ported from MCP
   for Unity's MIT code with its copyright notice kept. That is a build choice.
2. **No dual transport.** ucli never talks to MCP for Unity's bridge again. It does not read `~/.unity-mcp/`.
   Having MCP for Unity installed or not changes nothing for ucli.
3. **Wire protocol: same framing, redesigned commands.** Frames stay 8-byte big-endian length + UTF-8 JSON (the
   framing `PeerClient` already speaks). The greeting becomes `WELCOME UCLI-BRIDGE 1`. Tool and parameter names are
   redesigned around ucli's own commands (for example `scene.tree` rather than `manage_scene` + `get_hierarchy`).
   The Python groups and their tests change to match. What the user sees on stdout does not change.
4. **Security: token + loopback.** The bridge listens on 127.0.0.1 only. Each Editor session gets a random 128-bit
   token, kept across domain reloads and replaced on the next Editor start. Every request except a literal `ping`
   must carry it. Several clients may be connected at once.
5. **On by default.** Installing the package starts the bridge. Each user can turn it off with a per-user Editor
   setting (EditorPrefs).
6. **Discovery: `~/.ucli/bridge-<hash>.json`**, next to the agent's file, holding port, Editor pid, token and the
   `reloading` flag. `UCLI_HOME` moves it, like the agent file. Same project hash as today. A file whose pid is no
   longer alive is ignored and cleaned up. Chosen over `<project>/Library/ucli/` because the token stays in the
   user's home folder (not in a project that may sit on a shared or synced drive) and one folder lists every open
   Editor.
7. **exec safety.** `exec` keeps a blocked-pattern check (file deletion, process start, endless loops, …), skipped
   only with `--unsafe`, as today.
8. **Unity versions.** Unity 2022 through 6.x. The package compiles and its EditMode tests pass on 2022.3 (Atlantis,
   DragonWings) and on 6.x (DailyCooking, 6000.6).

9. **`gen` is rewritten too** (Slice 9). MCP for Unity implements image, audio and 3D-model generation by calling
   external services (fal and others) with the user's API keys; ucli takes over those integrations and the key
   handling.

## Slice 1: Walking skeleton: `ucli status` through ucli's own bridge

- [x] With MCP for Unity removed from the project and the Editor open, `ucli status` prints the ready line (`ready <version> port=N play=… compiling=…`)
  - (2026-12-08, final integration): atlantis with `com.coplaydev.unity-mcp` removed printed `ready 2022.3.62f3 port=6500 play=no compiling=no`; status/scene/go/asset goldens matched there.
- [x] With the Editor closed, `ucli status` exits with the "Unity Editor not running" error (exit 3) within the existing not-running grace period
- [x] While the Editor runs, `~/.ucli/bridge-<hash>.json` exists and holds the bridge's port, the Editor's pid and the session token
- [ ] The discovery file is removed when the Editor quits
  - Unticked (2026-12-08, final integration): not exercised live (the atlantis Editor may not be closed by agents); covered by EditMode only.
- [x] A discovery file left behind by a crashed Editor (pid not alive) is ignored and removed; `ucli status` then reports "not running"
- [x] `--port N` still overrides discovery
- [x] The bridge accepts connections only on the loopback interface (a connect to the machine's LAN address is refused)
- [x] A request with a missing or wrong token gets a "bad or missing bridge token" error, its connection is closed and nothing runs
- [x] A literal `ping` without a token answers `pong` and nothing more
- [x] A connection that sends something other than a valid frame (for example an HTTP request, or a length over the frame-size cap) is closed without running anything
- [x] The bridge code is in Editor-only assemblies: a player build, Development or not, contains no bridge code
- [x] With the per-user "bridge off" setting, no port is opened, no discovery file is written, and `ucli status` reports the bridge as disabled

## Slice 2: Resilience: reloads, unfocused Editor, several clients

- [x] A command sent during a script-compile domain reload waits for the reload and then succeeds, without the caller retrying
- [x] The discovery file reports `reloading` for the whole reload window, and the port and token stay valid afterwards
- [x] Commands are answered while the Editor window is unfocused or minimized, with no added latency of more than 1 s
- [x] Two ucli processes calling the bridge at the same time both get their replies (neither connection is dropped)
- [x] ucli commands do not stall while another program (for example Claude Code's MCP server on MCP for Unity's bridge) is connected to the same Editor
- [x] A request cut off after it was fully sent is reported as "may have run" (exit 3), not re-sent, as today
- [x] A tool that throws returns a tool error with the exception message, and the bridge keeps serving
- [ ] Round trip for `ucli status` (bridge time, excluding Python start-up) is no worse than today: median at most 30 ms over 20 calls
  - Unticked (2026-12-08, final integration): the 20-call test passed in live (a) and (b) and the bench measured 2 ms with the Editor ticking freely, but an unfocused Editor answers in ~100 ms (MCP for Unity too; the test is marked xfail for it): left for the developer.

## Slice 3: ucli's own tools off MCP (reflect ops, console, missing, assets, prefab)

- [x] `Ucli.Editor` compiles in a project without `com.coplaydev.unity-mcp`
- [x] No ucli assembly references any `MCPForUnity` assembly
- [x] `get`, `set`, `invoke`, `dump` and `find` work in Edit mode over ucli's bridge
- [x] `ucli reflect search|get-type|get-member` works
- [x] `console`, `console errors|log|all|clear` and `console --new` print the same output as today
- [x] `missing`, `asset refs|deps|components` and `prefab overrides|apply|revert|hierarchy` print the same output as today
- [x] `here` in Edit mode works
- [x] An unknown tool name gets an `unknown tool <name>` error that lists no internals

## Slice 4: The dev loop: exec, refresh, tests

- [x] `ucli exec "<expr>"` prints the returned value
- [x] `ucli exec` with a C# compile error prints the compiler errors and exits with the same code as today
- [x] `ucli exec` refuses blocked patterns unless `--unsafe` is given
- [x] `ucli refresh --wait` prints `compiled ok` after a clean compile
- [x] `ucli refresh --wait` prints the compile errors and exits 6 when compilation fails
- [x] `ucli test run --mode EditMode` starts a job and prints the same summary as today; `ucli test list` and `ucli test job <id>` work
- [x] `ucli test run` exits 5 when any test fails
- [x] A test run that spans a domain reload still reports its final result

## Slice 5: Scene and object editing

- [x] `editor state|play|stop|pause|undo|redo|selection|tool|windows` work
- [x] `scene active|list|tree|load|save|create|build` work
- [x] `go find|get|components|create|modify|delete|duplicate` work
- [x] `comp add|remove|set` work
- [x] `go`/`comp` on a target that does not exist give a "not found" error naming the target
- [x] `menu list|run`, `tag list|add|remove` and `layer list|add|remove` work
- [x] `ucli close` quits the Editor and waits for it to exit

## Slice 6: Assets, scripts, prefab stage, batch and raw calls

- [x] `asset search|info|create|modify|move|duplicate|delete|folder|import` work
- [x] `script read|create|delete|sha|validate` work
- [x] `prefab create|open|close|save|stage|info` work
- [x] `ucli batch` sends consecutive bridge lines in one round trip and reports each line's result
- [x] `ucli batch --stop-on-error` stops at the first failing line
- [x] Deleting or moving an asset behaves as today (no silent loss beyond today's behaviour)
- [x] `ucli call <tool> key=value …` reaches any tool of ucli's bridge by its new name

## Slice 7: Content tools: materials, shaders, textures, ScriptableObjects, UI Toolkit, packages, builds

- [ ] Every action of `mat`, `shader`, `tex`, `so`, `uitk`, `pkg` and `build` listed by `ucli help <group>` today works and prints the same output as today
  - Unticked (2026-12-08, final integration): every atlantis golden of these groups matches (pkg.list-packages with a `git+file:` install), but the DailyCooking goldens (URP materials etc.) are not run and render-ui / mutating pkg commands are verified by EditMode seams only.
- [ ] `build run` and `build batch` report progress and the final summary as today; `build cancel` stops a running build
  - Unticked (2026-12-08, final integration): `build run` / `build batch` verified by EditMode seams only (no player build run live); a single running build cannot be cancelled (AC wording to confirm).

## Slice 8: Scene systems: animation, cameras, graphics, physics, VFX, ProBuilder, profiler

- [ ] Every action of `anim`, `cam`, `gfx`, `phys`, `vfx`, `pb` and `prof` listed by `ucli help <group>` today works and prints the same output as today
  - 8c `phys`: 18/18 atlantis goldens match on the own bridge (2026-12-08); `set-settings` / `set-collision-matrix` (no golden: they rewrite DynamicsManager.asset) by EditMode only; the 10 DailyCooking goldens not run yet (developer skipped DailyCooking). Unticked until 8a/8b/8d/8e and DailyCooking are verified.
  - 8a/8b/8d/8e (2026-12-08, atlantis only): 103/103 atlantis goldens match on the own bridge (anim 28, cam 5, gfx 20, prof 11, vfx 39; pb has none in atlantis). The cam `set-priority` / `set-lens` / `create-camera` goldens were recaptured through MCP with the settings inside `properties` (MCP reads them only there, so the old goldens recorded nothing applied). Unticked: the DailyCooking goldens (anim 18, cam 2, gfx 28, prof 11, vfx 3, pb 3 - URP, Cinemachine 3, VFX Graph, ProBuilder paths) are not run (developer skipped DailyCooking); those paths are covered by EditMode seams only.
- [ ] A group whose Unity package is not installed in the project (for example ProBuilder for `pb`, Cinemachine for the camera-rig actions of `cam`, VFX Graph for `vfx-*` actions) fails with `<group> needs <package>` (exit 1), and the rest of ucli still compiles and works
  - 8c `phys`: needs no optional package; the package (with phys) compiles on 2022.3, 6000.0 and 6000.6 offline and in the atlantis Editor. DailyCooking Editor compile not yet run.
  - 8a/8b/8d/8e (2026-12-08): atlantis has none of ProBuilder / Cinemachine / VFX Graph / URP; the package compiles there and every other group's goldens still match. Live: every `pb` command -> `pb needs com.unity.probuilder`, `vfx vfx-*` -> `vfx needs com.unity.visualeffectgraph` (exit 1). Unticked: the Cinemachine actions of `cam` answer MCP's text (`Action 'ensure_brain' requires the Cinemachine package (com.unity.cinemachine). ...`, exit 1), which the atlantis `cam.get-brain-status` golden holds, not `cam needs com.unity.cinemachine` - the AC wording and the golden disagree (decision pending); the with-package side (DailyCooking) is not run.
  - Note (2026-12-08, for the developer to confirm; no tick): `cam` keeps MCP's exact Cinemachine-missing text (`Action 'x' requires the Cinemachine package (com.unity.cinemachine). ...`) because of the binding decision "`--json` matches MCP field for field"; the AC wording above (`<group> needs <package>`) is to be confirmed or reworded accordingly.
- [ ] Actions that depend on the render pipeline (`gfx` volume and renderer-feature actions) report `not supported on <pipeline>` instead of throwing when the project's pipeline lacks them
  - 8c `phys`: not pipeline-dependent.
  - 8b `gfx` (2026-12-08): on Built-in (atlantis) all 8 volume and 6 renderer-feature commands answer `gfx <command>: not supported on Built-in (volumes need URP or HDRP | renderer features need URP)` (exit 1), live and in EditMode. Unticked: the URP side and HDRP's missing renderer features are verified by EditMode seams only (no URP run: DailyCooking skipped; no HDRP project).

## Slice 9: `gen`: image, audio and 3D-model generation

- [ ] Every action of `gen` listed by `ucli help gen` today works and prints the same output as today
  - Unticked (2026-12-08, final integration): the non-paid `gen` goldens match, but no paid provider call was ever made (`UCLI_LIVE_GEN` never set); generation paths are covered by EditMode with fake providers only.
- [ ] Provider API keys are read from the same per-user place as today and never written into the project, the discovery file or command output
  - Unticked (2026-12-08, final integration): `UCLI_*` / `MCPFORUNITY_*` env and the OS store are read (KeyStoreTests, EditMode); MCP's encrypted key file is deliberately not read (developer decision), so "same place as today" holds only in part - developer to confirm the wording. No live key was used.

## Slice 10: Cut-over: doctor, help, docs, contract tests

- [x] `ucli doctor` reports the ucli bridge (status, ping, token file) as its Editor check and no longer checks for MCP for Unity
  - (2026-12-08, final integration): live on atlantis: `bridge-enabled`, `discovery`, `pid`, `status`, `ping`, `token` all ok; no MCP check.
- [x] `ucli help` and `ucli help --markdown` reflect the redesigned tools; the README command reference is regenerated
  - (2026-12-08, final integration): the README block equals the current `ucli help --markdown` output.
- [x] The contract test fixtures (tools, actions, params) come from ucli's own bridge, not from MCP for Unity's source; `tools/extract_actions.py` is removed or repointed
  - (2026-12-08, final integration): `tests/fixtures/bridge_manifest.json` (374 entries) is written by `tools/write_manifest.py` from the live bridge; `extract_actions.py` and the MCP fixtures are gone.
- [x] The README describes the bridge's security model (loopback, token, discovery file, Editor-only, per-user off switch)
- [x] The README install steps no longer mention MCP for Unity
- [ ] With `com.coplaydev.unity-mcp` removed from the consumer project: pytest, the live suite (`UCLI_LIVE=1`) and the package's EditMode tests all pass, on Unity 2022.3 and on 6.x
  - Unticked (2026-12-08, final integration): 2022.3 (atlantis, MCP removed): pytest green, live 48 pass / 4 skip / 1 xpass / 0 fail, goldens subset matched; the full EditMode suite ran with MCP installed only (1355 / 0 fail / 46 inconclusive). 6.x (DailyCooking, suite (c)) not run: developer skipped DailyCooking.
  - (2026-12-08, after review fixes, 990bbe0): EditMode again with MCP installed only: Ucli.Tests.Editor 1507 pass / 0 fail / 100 inconclusive (all package-absent Assumes: ProBuilder 45, Cinemachine 16, URP 27, VFX Graph 12). The MCP-removed live run and 6.x are still not run.
- [x] With `com.coplaydev.unity-mcp` still installed alongside, every ucli command works the same and neither bridge disturbs the other
  - (2026-12-08, final integration): live (b) 50 pass / 2 skip (opt-ins) / 1 xpass, incl. a client held on MCP's bridge; goldens 250/254 with the 4 explained (asset.delete: MCP-setup ghost GUID; pkg.list-packages/test.list/test.run: `file:` install, 3/3 with `git+file:`); MCP's port answered throughout.
  - (2026-12-08, after review fixes, 990bbe0): live (b) 50 pass / 2 skip (opt-ins) / 1 xpass; atlantis goldens 254/254 (asset.delete with our checkout building its setup; pkg.list-packages/test.list/test.run on the `git+file:` install); `ucli doctor` all ok; MCP's port 6400 answered before and after.

## Out of Scope

- Making ucli's bridge an MCP server (JSON-RPC/stdio for Claude Code). It serves ucli's own protocol only.
- Removing MCP for Unity from the consumer projects. This work makes the removal possible; doing it is a separate decision.
- Access from other machines, TLS or multi-user authentication. Loopback plus token only.
- Shortening Python start-up (~140 ms of each call). The latency target is the bridge round trip only.
- Changes to the in-game agent (UcliAgent) protocol or security.
- New commands or new actions. Every group keeps the commands it has today.

## Technical Context

- Patterns to follow: UcliAgent's server (`unity/Runtime/Agent/AgentServer.cs`, `AgentToken.cs`, `AgentPortFile.cs`: loopback listener, per-launch token, port file under `~/.ucli/`, `UCLI_HOME`); Python `peer.PeerClient` (framing, greeting check, `sent`/`reused` retry rule) and `bridge.BridgeClient`; the Ops/plain-result split already used by `UcliReflectToolOps`, `UcliConsoleOps`, etc. (`UcliToolResult`). Logic that needs tests goes into plain C# classes exercised by `Ucli.Tests.Editor`.
- Optional Unity packages (ProBuilder, Cinemachine, VFX Graph, URP/HDRP) must not become hard dependencies of `com.gamedev.ucli`: their handlers compile only when the package is present (asmdef `versionDefines` / `defineConstraints`).
- Key code that changes: `ucli/bridge.py` (greeting `WELCOME UNITY-MCP 1 FRAMING=1`), `ucli/project.py` (`~/.unity-mcp` status/port files, `reloading` flag), `ucli/route.py`, every `ucli/groups/*.py` that sends bridge tool names, `ucli/groups/doctor.py` (`mcp_package_check`), `unity/Editor/UcliMcpTools.cs` (the only MCP-aware C# file), `unity/Editor/Ucli.Editor.asmdef` (references `MCPForUnity.Editor`), `tests/fixtures/tool_actions.json` + `tools/extract_actions.py`.
- MCP for Unity is MIT-licensed. Ported code keeps its copyright notice.
- Risk level: MODERATE overall. **HIGH on the security surface**: a localhost listener that can run arbitrary C#, set values, delete assets and start builds. Slice 1 carries the security ACs, and later slices must not add a path around the token check.

[x] Reviewed
