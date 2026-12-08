# Plan: ucli's own Editor bridge (no dependency on com.coplaydev.unity-mcp)

Spec: `docs/specs/ucli-own-bridge-spec.md` (reviewed 2026-12-04). Context file: `.claude/bee-context.local.md`.
HEAD stamp: `f382ee89dd532de2c164fd8e62cb200b50075f23` (repo `D:\Tools\GameDevUCLI`, package root `ucli/`).
Process tier: full. Risk: MODERATE; HIGH on the security surface (slices 1, 2, 4 and 9 are floored).

**Status: approved by the developer 2026-12-04 (handlers written fresh in C#; param keys kept; `--json` matches MCP
field for field). Execution starts with Slice 1 only; the developer reviews before Slice 2.**

## Global header

### Where the work happens
| What | Where | Committed? |
|---|---|---|
| All code, tests and docs | `D:\Tools\GameDevUCLI\ucli\` on a new branch `feat/own-bridge` cut from `Dev` | yes: one commit per slice, conventional prefix (`feat(bridge): …`). Never push without the developer's OK |
| Live checks, Unity 2022.3, Built-in pipeline | `D:\UnityProject\ai-source-client-2025` | **no**. Point `com.gamedev.ucli` at `file:D:/Tools/GameDevUCLI/ucli/unity` for the run, restore the git URL afterwards |
| Live checks, Unity 6000.6, URP | `D:\UnityProject\DailyCooking\DailyCooking` | **no**, same temporary `file:` rule; optional packages (ProBuilder, VFX Graph, Cinemachine) added temporarily for goldens/live runs and removed afterwards |

### Scope in numbers
346 ucli commands go over the bridge today, through 39 MCP tools. Per group: vfx 62, gfx 39, pb 35, anim 28,
gen 20, phys 20, cam 18, prof 13, uitk 13, asset 12, pkg 11, prefab 10, editor 9, build 8, tex 8, mat 7, go 6,
scene 6, script 5, shader 4, comp 3, reflect 3, menu 2, so 2, console 1 (+4 handler specs), test 1, plus `status`,
`exec`, `refresh`, `batch`, `call`, the reflect ops (`get`/`set`/`invoke`/`dump`/`find`), `here`, `missing`, `close`.

### Decisions this plan fixes
1. **Every handler is written fresh. No MCP code is copied** (no copy-paste, no line-by-line translation). The
   behaviour reference for each command is, in this order: (a) its golden (captured stdout, see Slice 1 pre-step),
   (b) the ucli spec (args, param keys, help) and the formatter that renders it, (c) the JSON fixtures in
   `tests/fixtures/`, (d) MCP for Unity's source @30d2207509 **read only to learn what a command does** (which
   Unity API, which side effects, which errors). Builders write their own code against Unity's API. The reply's
   JSON *shape* (key names, nesting, types) is an interface ucli and its users depend on and must match MCP's exactly
   (decision 2); it is taken from the JSON goldens, not from MCP's code.
2. **Definition of done for every command** (applies to slices 3–9):
   - it reads exactly the param keys its ucli spec sends (manifest test, see decision 16);
   - its default stdout, rendered by ucli's existing formatter, equals its golden byte for byte where a golden exists;
   - a mutating command has an EditMode test asserting the Unity-side effect (object created, field set, asset moved…);
   - a missing required param or a target that does not exist gives a tool error that names it;
   - **its `--json` output matches MCP's field for field** (developer decision, 2026-12-04): same keys at every
     level, same value types, same values, same list order — compared against the JSON golden by
     `tests/live/json_compare.py`. Only values listed as volatile in `tests/live/goldens/volatile.toml` are exempt
     from the value check (key and type still checked): instance IDs, GUIDs of assets the command just created,
     timestamps, durations, absolute temp paths, job ids. Each volatile entry names the command and the JSON path
     (`go.create: data.instanceID`), so nothing is exempted by accident.
   A command whose output has no golden (listed under `[skipped]` in `commands.toml`) gets its JSON shape from MCP's
   source (decision 1 (d)), written down as a fixture in `tests/fixtures/shapes/<group>.<command>.json` and asserted
   by the command's EditMode test.
3. **Wire names (the developer's redesign).** The request `type` is the ucli command itself: `<group>.<spec name>`
   (`scene.tree`, `gfx.bake-start`, `comp.set`), or `<group>` for a one-word command (`exec`, `status`, `get`). The
   `action` field is no longer sent. Reserved prefixes: `bridge.*` (`bridge.batch`, `bridge.manifest`), `job.*`.
   Python derives a spec's wire type from `(group, name)`; specs stop carrying `tool` / `action`.
   **Param keys keep today's spelling** (each `Arg.key`, e.g. `searchMethod`; `search_method` for physics), as the
   developer chose.
4. **Envelope and replies.** Frames: 8-byte big-endian length + UTF-8 JSON (`framing.py` unchanged). Greeting
   `WELCOME UCLI-BRIDGE 1`. Request `{"type", "params", "token", "timeout_ms"}`. Reply = the agent's reply shape
   (`AgentRequest`): `{"status":"success","result":{"success","message","data"}}`, tool failure
   `result.success:false` + `error`, protocol error `{"status":"error","error"}`.
5. **Pending jobs.** A long-running handler answers `result.pending = {"job_id", "poll": "<type>", "interval_s"}`;
   the client polls `poll` with `{"job_id"}` until `pending` is absent. Replaces MCP's `_mcp_status` /
   `_mcp_poll_interval` markers.
6. **Batch.** `bridge.batch` with `{"commands":[{"type","params"}], "stop_on_error": bool}` returns
   `data.results = [{"ok": true, "result": {...}} | {"ok": false, "error": "..."}]`. `MaxCommandsPerBatch = 25`
   on both sides.
7. **Discovery file** `~/.ucli/bridge-<hash>.json` (hash = `AgentPortFile.ProjectHash`, folder moved by
   `UCLI_HOME`): `{"port","pid","token","reloading","unity_version","project_path","started_at"}`, written atomically
   (temp file + replace), deleted on Editor quit; a file whose pid is dead is ignored and removed by the client.
8. **Ports** 6500–6599 (clear of MCP's 64xx and the agent's 7777–7799). After a domain reload the bridge rebinds
   the port it had (SessionState), falling back to the range.
9. **Token** = `AgentToken.New()`, kept in `SessionState` (survives domain reloads, gone on Editor restart).
10. **Concurrency.** One thread per connection, at most 8 connections (a 9th gets `too many clients` and is
    closed). All requests run on the main thread through one FIFO queue.
11. **Main-thread dispatch.** Post through the `SynchronizationContext` captured at load, nudge with
    `EditorApplication.QueuePlayerLoopUpdate()` (so posted work runs while the Editor is unfocused), and drain the
    same queue from `EditorApplication.update` as a fallback.
12. **Request size cap** 16 MB (script bodies); replies up to framing's 64 MB.
13. **exec** compiles with `System.CodeDom.Compiler` (`CSharpCodeProvider`), referencing the loaded Editor
    assemblies; ucli never asks for Roslyn. ucli's own blocked-pattern list (file deletion, process start, registry,
    network sockets, `while(true)`/`for(;;)` without a break, `Environment.Exit`, `Application.Quit`,
    `EditorApplication.Exit`) is checked before compiling; `--unsafe` (`safety_checks:false`) skips it.
14. **Optional Unity packages** (ProBuilder, Cinemachine, URP/HDRP types) are reached by reflection through one
    helper, `OptionalPackage` (`Type Find(string fullName, string assembly)`, `bool IsInstalled(string packageId)`);
    VFX Graph code compiles under `versionDefines` `com.unity.visualeffectgraph` → `UNITY_VFX_GRAPH`. No optional
    package becomes a dependency.
15. **Package dependencies** (`unity/package.json`) gain only what the new code uses: `com.unity.test-framework`
    (TestRunnerApi) and the `com.unity.modules.*` it needs (physics, physics2d, animation, imageconversion,
    uielements, unitywebrequest, screencapture); Newtonsoft stays.
16. **Contract manifest from Slice 3 on.** Every table entry declares its param keys. `bridge.manifest` lists
    `[{type, params, pending}]`; `tests/fixtures/bridge_manifest.json` is committed; a C# test keeps it equal to the
    table and a pytest test checks every migrated spec's wire type and keys against it. Groups not yet migrated stay
    on an explicit "pending migration" list in that pytest, emptied by Slice 10.
17. **Asset-gen keys** are read from the places users already saved them for MCP (interop with stored data, not
    code reuse): Windows Credential Manager generic credential `MCPForUnity.AssetGen:<provider>`, macOS Keychain /
    Linux secret-tool service `MCPForUnity.AssetGen`, env `MCPFORUNITY_<PROVIDER>_API_KEY`; ucli also accepts
    `UCLI_<PROVIDER>_API_KEY`. ucli never writes keys anywhere.

### Architecture and dependency direction
- **Python:** `cli → registry → groups → runner → (bridge | agent | local) → peer → framing`. Groups never import
  `cli`; transports never import groups. New: `discovery.py` (discovery file + pid liveness); `runner.py` changes
  (pending, batch); `registry.Spec.wire_type`.
- **C#:** `Ucli.Runtime` (shared wire pieces: token, framed conversation, project hash) ← `Ucli.Editor` ←
  `Ucli.Tests.Editor`. Inside `Ucli.Editor`: `Bridge/` (transport, dispatch, table; no editing APIs) and
  `Bridge/Tools/<Area>/` (handlers; no sockets). Handlers never touch the transport; the transport reaches handlers
  only through `BridgeToolTable`.
- **Handler shape (every area):** a static `<Area>Tools.Register(BridgeToolTable table)` that registers one entry per
  wire type, and plain `<Area>Ops` classes holding the logic (`clean-code: SRP`, the project's existing Ops
  pattern), returning `UcliToolResult`. Shared helpers in `Bridge/Tools/Common/`: `TargetResolver` (GameObject by
  name / path / instance id, the `searchMethod` values `by_name|by_path|by_id|by_tag|by_layer|by_component`),
  `ParamReader` (typed reads of keys, vectors `[x,y,z]`, colors), `AssetPaths` (normalise `Assets/...`),
  `Paging` (`pageSize`/`cursor` → `{items, total, next_cursor}`), `OptionalPackage`.

### Lexicon (inherit; never invent synonyms)
bridge, agent, wire type, handler, tool table, Ops, tool result, discovery file (bridge) / port file (agent), token,
visitor, pending job, batch, manifest, golden, project hash, data path.

### Tier rationale and distribution
Security and concurrency (slices 1, 2, 4, 9) and the reflection-heavy areas (ProBuilder, render pipeline) get
`best`; the rest is ordinary Unity-API code with goldens to aim at. **6 best · 8 excellent · 0 fast** (14 build
slices: 1–7, 8a–8e, 9, 10). Floored (security): 1, 2, 4, 9.

---

## Slice 1 — Walking skeleton: `ucli status` through ucli's own bridge  ⛔ FLOOR: security (≥ excellent)

**ACs:** spec Slice 1 (12 ACs).

**Design intent.** Stand up the transport end to end for one wire type (`status`) with every security rule from the
first commit: loopback, token, bad-frame rejection, discovery file, Editor-only, per-user off switch.

**Pre-step (before any transport change): capture goldens on the current MCP path.**
- `tools/capture_goldens.py` + `tests/live/goldens/commands.toml`: for each of the 346 commands, the argv to run and
  a `setup` reference (none / temp scene / temp asset folder). Read actions run on the open scene and fixtures;
  mutating actions run inside a temp scene and `Assets/__ucli_golden/`, deleted afterwards.
- Run it in the consumer project (2022.3, Built-in) and in DailyCooking (6000.6, URP, with ProBuilder, VFX Graph and
  Cinemachine added temporarily). Every command is captured twice, default and `--json`:
  `tests/live/goldens/<project>/<group>/<command>.txt` and `.json`. Each command runs twice in a row; values that
  differ between the two runs are proposed for `volatile.toml` (the developer reviews that list in this slice).
- `tests/live/json_compare.py`: `compare(expected, actual, volatile_paths) -> list[str]` (one line per difference:
  path, expected, actual).
- Commands that cannot run in either project (no hardware, costs money, minutes-long builds) are listed under
  `[skipped]` in `commands.toml` with the reason; their done-criteria are the EditMode tests only.
- Commit the goldens in this slice.

**Structure.**
- C# `Ucli.Runtime/Agent/FramedConversation.cs` (new, internal), extracted from `AgentServer`:
  `FramedConversation(string greeting, int maxRequestBytes, Func<string, bool> tokenMatches,
  Func<string, JObject, int, string> dispatch, int unauthenticatedDeadlineMs)`;
  `void Run(NetworkStream stream, Func<bool> isStopped)`. Owns greeting, frame read/write, `ping`, visitor deadline
  and ping budget, JSON parse, token check. `AgentServer` keeps its accept loop and one-client rule and delegates to
  it (behaviour unchanged).
- C# `Ucli.Editor/Bridge/`:
  - `BridgeServer`: `int Start(int preferredPort, int firstPort, int lastPort, string token)`, `void Stop()`,
    `event Action<BridgeRequest> RequestReceived`; consts `Greeting = "WELCOME UCLI-BRIDGE 1"`, `MaxRequestBytes`,
    `MaxClients = 8`, `TokenRejected = "bad or missing bridge token"`, `TooManyClients = "too many clients"`.
  - `BridgeRequest`: `Type`, `Params`, `Complete(object data, string message)`, `Fail(string error, object data)`,
    `Pending(string jobId, string pollType, double intervalS)`, `Reply`.
  - `BridgeDiscoveryFile`: `static string PathFor(string dataPath)`, `void Write(BridgeDiscovery state)`,
    `void MarkReloading()`, `void Delete()`; atomic write.
  - `BridgeHost` (`[InitializeOnLoad]`): reads `BridgeSettings.IsEnabled`; token/port via `BridgeSessionState`;
    starts the server on a pool thread; queues requests; drains on the main thread (decision 11).
  - `BridgeSessionState` (plain seam): `string LoadOrCreateToken()`, `int? LastPort`, `void RememberPort(int)`.
  - `BridgeSettings`: `static bool IsEnabled` (EditorPrefs `Ucli.Bridge.Enabled`, default true) + a
    `[SettingsProvider]` "Preferences › ucli" toggle.
  - `BridgeToolTable`: `delegate UcliToolResult Handler(JObject parameters)`;
    `void Register(string wireType, Handler handler, params string[] paramKeys)`; `bool TryGet(string wireType, out
    BridgeToolEntry entry)`; `IEnumerable<BridgeToolEntry> Entries`.
  - `BridgeReplies`: `From(UcliToolResult)`, `Pending(...)`.
  - `Tools/Editor/StatusOps.cs` + registration of `status`: the data `ucli status` renders today (golden +
    `fixtures/editor_state.json`).
- Python:
  - `ucli/discovery.py`: `@dataclass BridgeDiscovery(port, pid, token, reloading, unity_version, project_path)`;
    `discovery_path(hash_) -> Path`; `read_discovery(hash_) -> BridgeDiscovery | None` (dead pid → delete, None);
    `pid_alive(pid) -> bool` (Windows: `OpenProcess` + `GetExitCodeProcess` via ctypes; POSIX: `os.kill(pid, 0)`).
  - `ucli/bridge.py`: `HANDSHAKE_PREFIX = "WELCOME UCLI-BRIDGE"`; `BridgeClient(port, timeout, token, recover)`
    sends `token` + `timeout_ms` like `AgentClient`; discovery via `discovery.read_discovery`.
  - `ucli/registry.py`: `Spec.wire_type`. `ucli/groups/core.py`: `status` uses it.

**Collaborators.** `BridgeHost` → `BridgeServer` → `FramedConversation` → `AgentToken`; `BridgeHost` →
`BridgeToolTable`. Python `runner.call_tool` → `bridge.connect_bridge` → `discovery`.

**Control flow.** Accept → over `MaxClients`? refuse + close → greet → per frame: `ping` (budgeted) | parse JSON
(stranger: close on failure) | token mismatch → `bad or missing bridge token` + close | no `type` → protocol error |
unknown type → `unknown tool <type>` | enqueue → wait `timeout_ms` → reply. Bridge off → no listener, no file.
Client: no discovery file → not running (exit 3) after the grace period; `reloading` → wait; dead pid → delete →
not running.

**Test strategy.**
- New C# `BridgeServerTests.cs` (modelled on `AgentServerTests.cs`; an `AgentWire`-style client for the bridge
  greeting): loopback-only bind, token accepted / rejected + closed, ping without token, ping budget, HTTP-looking
  frame closed, oversize length closed, 2 concurrent clients answered, 9th refused, unknown type.
- New C# `BridgeDiscoveryFileTests.cs`, `BridgeSessionStateTests.cs`, `BridgeSettingsTests.cs` (off → no listener).
- `AgentServerTests.cs` passes unchanged after the extraction.
- pytest: new `tests/test_discovery.py` (dead pid removed, `UCLI_HOME`, malformed file); update `test_bridge.py`,
  `fakes.py` (`FakeBridge` greets `WELCOME UCLI-BRIDGE 1`, checks the token, serves wire types), root `conftest.py`
  (isolate `UCLI_HOME`; drop `UNITY_MCP_STATUS_DIR`).
- Live `tests/live/test_live_bridge.py`: `status` equals its golden; LAN-address connect refused; wrong token
  refused. Editor-only: a C# test asserts `Ucli.Editor` `includePlatforms == ["Editor"]` and no `Bridge*` type in
  `Ucli.Runtime`.

**Standards.** `clean-code: SRP`, `clean-code: error handling` (strangers learn nothing),
`architecture-patterns: dependency direction`, `tdd-practices: high-risk depth`.

**Build-agent tier:** best.

**Quality checks.**
- Exactly one token check, in `FramedConversation`; constant-time via `AgentToken.Matches`; token never logged nor in
  any error text.
- Listener bound to `IPAddress.Loopback` only.
- `AgentServer` behaviour unchanged (its tests untouched and green).
- No `MCPForUnity` reference and no `~/.unity-mcp` read in new code.
- Python never calls `os.kill` on Windows.

---

## Slice 2 — Resilience: reloads, unfocused Editor, several clients  ⛔ FLOOR: security (≥ excellent)

**ACs:** spec Slice 2 (8 ACs).

**Design intent.** Survive a domain reload with the same port and token, keep answering while unfocused, never stall
or drop one client because of another.

**Structure.** `BridgeHost.OnBeforeAssemblyReload()` (mark reloading, stop listener, fail in-flight requests with
`the bridge is reloading`), restart after reload (same port and token, mark ready), `OnQuitting()` (stop, delete
file). `BridgeMainThread`: `Init()`, `Post(Action)`, `DrainFromUpdate()`. `BridgeServer`: per-connection exceptions
isolated; a handler exception becomes a tool error. Python `bridge.py`: "may have run" rule and reload recovery keyed
on the discovery file; `wait_until_ready` polls `reloading` + ping.

**Collaborators.** `BridgeHost` ↔ `AssemblyReloadEvents`, `EditorApplication.update/quitting`; `BridgeServer` →
`BridgeMainThread`.

**Control flow.** Reload: mark → stop → reload → rebind same port → ready. In-flight at reload → failed →
client "may have run" (exit 3), no resend. New request during reload → refused → client sees `reloading` → waits →
sends. Many clients → FIFO on the main thread, replies routed per request.

**Test strategy.** C# `BridgeServerTests.cs`: a throwing handler → tool error, next request served; two clients
interleaved both answered in order. pytest `test_bridge.py`: reload window waits then succeeds; cut after send →
exit 3, no resend. Live `test_live_bridge.py`: `status` loop across a forced recompile; 2 parallel `ucli status`
processes; same with Claude Code's MCP server connected; median of 20 in-process `status` round trips ≤ 30 ms; the
unfocused check is a documented manual step (minimise the Editor, 20 calls, < 1 s added).

**Standards.** `clean-code: error handling`; `tdd-practices: concurrent access + failure modes`.

**Build-agent tier:** best.

**Quality checks.**
- Same token and port before and after a domain reload; a new token after an Editor restart.
- No path re-sends a fully sent request.
- One handler failure never closes other connections; no busy-wait on the main thread.

---

## Slice 3 — ucli's own tools off MCP (reflect ops, console, missing, assets, prefab) + manifest

**ACs:** spec Slice 3 (8 ACs).

**Design intent.** Cut the asmdef reference to MCP, serve ucli's existing Ops through the tool table, and switch on
the contract manifest (decision 16).

**Structure.**
- Delete `unity/Editor/UcliMcpTools.cs` (incl. `UcliMcpRegistration`) and `UcliMcpToolsTests.cs`; drop
  `MCPForUnity.Editor` from `Ucli.Editor.asmdef` and `Ucli.Tests.Editor.asmdef`.
- `Bridge/Tools/Ucli/UcliOwnTools.Register(table)`: wire types for every command that used `ucli_*` tools (`get`,
  `set`, `invoke`, `dump`, `find`, `reflect.search|get-type|get-member`, `console*`, `missing`,
  `asset.refs|deps|components`, `prefab.overrides|apply|revert|hierarchy`, `here`) → the existing Ops action.
- `Bridge/BridgeManifest.cs` (`bridge.manifest`) + `tests/fixtures/bridge_manifest.json` +
  `tools/write_manifest.py`.
- Python: `reflect.py`, `reflect_ops.py`, `console.py`, `missing.py`, `asset.py` (ucli_assets specs), `prefab.py`
  (ucli_prefab specs), `play.py` (`here` Edit side) move to wire types; new `tests/test_wire_contract.py` (replaces
  `test_param_coverage.py` progressively; holds the "pending migration" list).

**Collaborators.** `UcliOwnTools` → existing Ops (unchanged) + `BridgeToolTable`; manifest ← table.

**Control flow.** Lookup → handler → Ops → `UcliToolResult` → `BridgeReplies.From`. Unknown → `unknown tool
<type>`.

**Test strategy.** Existing Ops tests keep covering logic (`UcliReflectToolTests`, `UcliConsoleToolTests`,
`UcliAssetsToolTests`, `UcliPrefabToolTests`, `UcliMissingToolTests`, `UcliDumpTests`). New C#
`BridgeToolTableTests.cs`, `BridgeManifestTests.cs`. pytest `test_wire_contract.py`, updated
`test_reflect_snip.py` / `test_groups_editor.py`. Live: goldens of these commands; package compiles in the consumer
project with `com.coplaydev.unity-mcp` removed.

**Standards.** `clean-code: DRY` (one reply adapter), `ai-ergonomics: single source of truth` (manifest).

**Build-agent tier:** excellent.

**Quality checks.**
- `grep -r MCPForUnity unity/` is empty.
- Manifest fixture equals the live table (C# test) and covers every migrated spec (pytest).

---

## Slice 4 — The dev loop: exec, refresh, tests  ⛔ FLOOR: security — input sanitization (≥ excellent)

**ACs:** spec Slice 4 (8 ACs).

**Design intent.** Write the three commands agents use every minute and introduce the pending-job protocol.

**Structure.**
- `Bridge/Tools/Exec/`: `ExecOps` (`UcliToolResult Run(string code, bool safetyChecks)`), `ExecCompiler`
  (CodeDom; wraps the snippet in a class with a `public static object Run()` and `using` lines for UnityEngine,
  UnityEditor, System, System.Linq, `Ucli`; references every loaded non-dynamic assembly with a location;
  compiled-assembly cache keyed by source), `ExecSafety` (`static string FindBlockedPattern(string code)`;
  decision 13 list). Wire type `exec`, keys `code`, `safety_checks`. Compile errors return the data shape of
  `fixtures/exec_compile_error.json`.
- `Bridge/Tools/Refresh/RefreshOps` (wire type `refresh`; keys as sent today): `AssetDatabase.Refresh`, optional
  script compilation request, waits for `EditorApplication.isCompiling` false via the pending protocol, reports
  compile errors from `CompilationPipeline.assemblyCompilationFinished` messages.
- `Bridge/Tools/Tests/`: `TestRunOps` on `TestRunnerApi` (`ICallbacks`), `TestJobStore` (SessionState + a marker
  file under `Library/ucli/` so a job survives a reload), wire types `test.run` (pending → `test.job`), `test.job`,
  `test.list`; result data shape of `fixtures/test_job_*.json` / `run_tests_started.json`.
- Python `runner._await_pending` reads `result.pending`; remove `_mcp_status`, `_mcp_poll_interval`;
  `exec_.py`, `execute.py`, `refresh.py`, `test.py` use wire types.

**Collaborators.** Ops → `BridgeReplies.Pending`; Python `test.py` → `runner._await_pending`.

**Control flow.** exec: blocked pattern (unless `safety_checks:false`) → error before compiling; compile errors →
tool error with the errors list; success → value. test.run → pending → poll `test.job` → summary; a reload mid-run →
store restores the job → final result.

**Test strategy.** New C# `ExecSafetyTests.cs` (one case per blocked pattern; allowed lookalikes such as a comment
or a string literal mentioning `File.Delete` decided explicitly: blocked, as the check is textual), `ExecOpsTests.cs`
(value returned, compile error shape, `safety_checks:false`), `TestJobStoreTests.cs` (job survives a simulated
reload through the store seam). pytest `test_runner.py` (pending poll until done; timeout → exit 4),
`test_cli_core.py` (exit 6 on compile errors, 5 on failed tests). Live: goldens for `exec`, `refresh --wait`,
`test list`; a `test run` of the package's own tests; a run spanning a reload.

**Standards.** `clean-code: SRP` (safety, compiler, ops split), `tdd-practices: security checks`.

**Build-agent tier:** best.

**Quality checks.**
- No `_mcp_` marker left.
- Every blocked pattern has a test; `--unsafe` is the only bypass.
- Exit codes 5 and 6 unchanged.

---

## Slice 5 — Scene and object editing

**ACs:** spec Slice 5 (7 ACs).

**Design intent.** Write the `editor`, `scene`, `go`, `comp`, `menu`, `tag`, `layer` and `close` commands and the
shared helpers every later slice uses.

**Structure.** `Bridge/Tools/Common/` (`TargetResolver`, `ParamReader`, `AssetPaths`, `Paging`, `OptionalPackage`).
Areas: `Editor/` (`EditorStateOps`, `EditorControlOps`: play/stop/pause/undo/redo/selection/tool/windows;
`MenuOps`: list via `TypeCache.GetMethodsWithAttribute<MenuItem>()`, run via `EditorApplication.ExecuteMenuItem`;
`TagLayerOps`: `InternalEditorUtility.tags/layers` + `TagManager` SerializedObject; `CloseOps`:
`EditorApplication.Exit(0)` on a delayed call after replying), `Scene/` (`SceneOps`: active, list, tree with
paging, load, save, create, build settings via `EditorBuildSettings`), `GameObjects/` (`GameObjectOps`: find, get,
components, create (primitive / empty / from prefab), modify (name, parent, transform, active, tag, layer),
delete, duplicate — all with `Undo` registration; `ComponentOps`: add, remove, set via `SerializedObject` /
reflection). Python groups move to wire types; multi-call handlers (scene tree depth, go find details) call wire
types.

**Collaborators.** Ops → `Common` helpers → Unity Editor API.

**Control flow.** Resolve target (not found → error naming it) → act with Undo → result in the shape the formatter
reads (fixtures `hierarchy_*.json`, `find_gameobjects.json`, `get_gameobject.json`, `tags.json`).

**Test strategy.** C# per area, using `SceneTestBase`: `SceneOpsTests`, `GameObjectOpsTests`, `ComponentOpsTests`,
`EditorControlOpsTests`, `TagLayerOpsTests`, `TargetResolverTests` (each `searchMethod`). Live goldens for every
command of these groups. pytest `test_groups_editor.py` wire types.

**Standards.** `clean-code: SRP`, `clean-code: DRY` (one `TargetResolver`), `tdd-practices: behaviour-based names`.

**Build-agent tier:** excellent.

**Quality checks.**
- Every mutating op is undoable (`Undo.*` used).
- Goldens for these groups match; manifest covers them.

---

## Slice 6 — Assets, scripts, prefab stage, batch and raw calls

**ACs:** spec Slice 6 (7 ACs).

**Design intent.** Write the asset, script and prefab-stage commands, `bridge.batch`, and `ucli call` on wire types.

**Structure.** `Assets/AssetOps` (search via `AssetDatabase.FindAssets`, info, create (folder, material, SO,
generic by type), modify (importer / serialized fields), move, duplicate, delete (`AssetDatabase.MoveAssetToTrash`,
matching today's behaviour per golden), folder, import), `Scripts/ScriptOps` (read, create, delete, sha (SHA-256 of
the file bytes, as the golden shows), validate (CodeDom syntax check through `ExecCompiler`)), `Prefabs/PrefabStageOps`
(create from scene object, open/close/save stage via `PrefabStageUtility`/`PrefabUtility`, stage info), `Bridge/
BatchTool` (decision 6). Python `asset.py`, `script.py`, `prefab.py`, `core.py` (`batch`, `call`),
`runner.call_batch` on the new batch shape.

**Collaborators.** `BatchTool` → `BridgeToolTable` (runs each entry's handler in order on the main thread).

**Control flow.** batch: over 25 → error before running anything; each command → ok/error; `stop_on_error` stops.

**Test strategy.** C# `AssetOpsTests` / `ScriptOpsTests` / `PrefabStageOpsTests` with `TempAssetTestBase`;
`BatchToolTests` (order, stop_on_error, cap). pytest `test_cli_core.py` (chunking, stop-on-error), a test that the
Python `MAX_COMMANDS_PER_BATCH` equals the manifest's advertised value. Live goldens on `Assets/__ucli_golden/`.

**Standards.** `clean-code: SRP` (batch knows the table, not the tools).

**Build-agent tier:** excellent.

**Quality checks.**
- Delete/move behave as their goldens (no new silent loss).
- Batch cap defined once per side, equal.

---

## Slice 7 — Content tools: materials, shaders, textures, ScriptableObjects, UI Toolkit, packages, builds

**ACs:** spec Slice 7 (2 ACs). Commands: mat 7, shader 4, tex 8, so 2, uitk 13, pkg 11, build 8.

**Design intent.** Write the seven content groups against Unity's APIs, aiming at their goldens.

**Structure.** `Content/MaterialOps`, `ShaderOps` (create/read/update/delete `.shader` text assets),
`TextureOps` (create, gradient/noise/pattern fills, sprite creation, import settings via `TextureImporter`),
`ScriptableObjectOps` (create by type name, modify via `SerializedObject`), `UiToolkitOps` (UXML/USS create/read/
update/delete, `UIDocument` attach/detach, `PanelSettings` create/update, visual tree dump), `PackageOps`
(`UnityEditor.PackageManager.Client` list/add/remove/search/embed/resolve, scoped registries via `manifest.json`),
`Build/BuildOps` (platform switch, scenes, profiles where available (`UNITY_6000_0_OR_NEWER`), settings,
`BuildPipeline.BuildPlayer` as a pending job `build.status`, cancel). One `Register` per area.

**Collaborators / control flow.** Ops → Unity APIs → result shapes per goldens. Package Manager requests are async →
pending protocol.

**Test strategy.** C# per area with `TempAssetTestBase` (material/shader/texture/SO/UXML created, modified, asserted
on disk/in memory). `pkg` add/remove tested against a tiny local `file:` package fixture. `build run` live run is
gated (`UCLI_LIVE_BUILD=1`). Live goldens for the rest.

**Standards.** `clean-code: SRP` per Ops; `tdd-practices: test behaviour` (assert the asset, not internals).

**Build-agent tier:** excellent.

**Quality checks.**
- Every command of these groups is in the manifest and has a golden or a listed skip reason.

---

## Slice 8 — Scene systems (split for size; spec Slice 8's 3 ACs apply to each part)

Common to 8a–8e: one `Register` per area; optional packages via `OptionalPackage` (`<group> needs <package>`, exit 1)
and pipeline gaps → `not supported on <pipeline>` (decision 14); live goldens from DailyCooking (URP, with the
temporary optional packages) and the consumer project (Built-in, where the "needs <package>" goldens come from).

### 8a — Animation and cameras (anim 28, cam 18)
**Structure.** `Animation/AnimatorOps` (play, crossfade, parameters, speed, enabled, info), `ClipOps` (create,
presets, curves via `AnimationUtility`, events, assign), `ControllerOps` (create, layers, parameters, states,
transitions, 1D/2D blend trees via `AnimatorController`). `Cameras/CameraOps` (create, list, screenshot / multiview
via `RenderTexture` readback, lens, priority, force/release override) + Cinemachine actions by reflection (brain,
body/aim/noise/blend, extensions; Cinemachine 2 and 3 type names both probed).
**Tests.** C# `AnimatorControllerOpsTests`, `ClipOpsTests`, `CameraOpsTests` (Built-in camera); Cinemachine by live
goldens only. **Tier:** excellent.
**Status (phase 2, 2026-12-08, combined 8a/8b/8d/8e pass):** integrated on `feat/own-bridge`; atlantis verified (manifest fixture 353 entries, pytest green, EditMode Ucli.Tests.Editor 1179 pass / 0 fail / 46 inconclusive, 28/28 anim + 5/5 cam goldens; 3 cam goldens recaptured through MCP with `properties`). DailyCooking (anim 18 + cam 2 goldens, Cinemachine 2/3 paths) pending: the developer skipped DailyCooking for now.

### 8b — Graphics and profiler (gfx 39, prof 13)
**Structure.** `Graphics/PipelineOps` (info, settings, quality), `VolumeOps` (URP/HDRP volumes, profiles, effects —
reflection on `UnityEngine.Rendering.Volume*`), `RendererFeatureOps` (URP renderer data list/add/remove/reorder/
toggle/configure via `ScriptableRendererData` reflection), `SkyboxOps` (`RenderSettings`), `BakeOps`
(`Lightmapping.BakeAsync` as a pending job, cancel, clear, probes), `StatsOps` (`UnityStats`, memory via
`Profiler`). `Profiler/ProfilerOps` (start/stop/status/areas, counters via `ProfilerRecorder`, frame timing,
memory snapshots via `Unity.Profiling.Memory` when available, frame debugger enable/disable/events via reflection).
**Tests.** C# `SkyboxOpsTests`, `PipelineOpsTests` (Built-in path), `ProfilerOpsTests`; URP paths by live goldens.
**Tier:** best (render-pipeline reflection).
**Status (phase 2, 2026-12-08, combined 8a/8b/8d/8e pass):** integrated on `feat/own-bridge`; atlantis verified (manifest fixture 353 entries, pytest green, EditMode Ucli.Tests.Editor 1179 pass / 0 fail / 46 inconclusive, 20/20 gfx + 11/11 prof goldens; volume/feature commands answer `not supported on Built-in`). DailyCooking (gfx 28 + prof 11 goldens, URP volume/feature paths) pending: the developer skipped DailyCooking for now.

### 8c — Physics (phys 20)
**Structure.** `Physics/PhysicsSettingsOps` (get/set settings, collision matrix), `RigidbodyOps`, `JointOps`,
`PhysicsMaterialOps` (3D and 2D), `QueryOps` (raycast, raycast-all, linecast, overlap, shapecast),
`SimulateOps` (`Physics.Simulate` step), `ValidateOps`. Note the wire key `search_method` for this group.
**Tests.** C# `PhysicsQueryOpsTests` (deterministic scene with colliders), `RigidbodyOpsTests`, `JointOpsTests`.
**Tier:** excellent.
**Status (phase 2, 2026-12-08):** integrated on `feat/own-bridge`; atlantis verified (manifest fixture 158 entries, pytest green, EditMode 954/954, 18/18 phys goldens). DailyCooking (10 phys goldens, Editor compile on 6000.6) pending: the developer skipped DailyCooking for now.

### 8d — VFX: particles, lines, trails, VFX Graph (vfx 62)
**Structure.** `Vfx/ParticleOps` (create, modules main/emission/shape/color/size/velocity/noise/renderer, bursts,
play/pause/stop/restart/clear, info), `LineOps` (create line/circle/arc/bezier, positions, width, color, material,
properties), `TrailOps`, `VfxGraphOps` under `#if UNITY_VFX_GRAPH` (assets, templates, play/stop/event, typed
property setters) with a `needs com.unity.visualeffectgraph` fallback when undefined.
**Tests.** C# `ParticleOpsTests`, `LineOpsTests`, `TrailOpsTests`; VFX Graph by live goldens (DailyCooking).
**Tier:** excellent.
**Status (phase 2, 2026-12-08, combined 8a/8b/8d/8e pass):** integrated on `feat/own-bridge`; atlantis verified (manifest fixture 353 entries, pytest green, EditMode Ucli.Tests.Editor 1179 pass / 0 fail / 46 inconclusive, 39/39 vfx goldens (particles, lines, trails); `vfx-*` answers `vfx needs com.unity.visualeffectgraph`). DailyCooking (3 VFX Graph goldens) pending: the developer skipped DailyCooking for now.

### 8e — ProBuilder (pb 35)
**Structure.** `ProBuilder/ProBuilderOps` entirely by reflection on `UnityEngine.ProBuilder` and
`UnityEditor.ProBuilder` (shapes, poly shape, extrude/bevel/bridge/subdivide/merge/weld/split, face ops, pivot,
UVs, materials, mesh info/validate/repair, convert to ProBuilder). One reflection gateway class
`ProBuilderApi` (resolves and caches the types and methods once; every op goes through it).
**Tests.** C# `ProBuilderApiTests` (not installed → `pb needs com.unity.probuilder`); behaviour by live goldens in
DailyCooking with ProBuilder temporarily installed.
**Tier:** best (large reflection surface).
**Status (phase 2, 2026-12-08, combined 8a/8b/8d/8e pass):** integrated on `feat/own-bridge`; atlantis verified (manifest fixture 353 entries, pytest green, EditMode Ucli.Tests.Editor 1179 pass / 0 fail / 46 inconclusive, no pb goldens in atlantis; every pb command answers `pb needs com.unity.probuilder`, 44 ProBuilder-only EditMode tests inconclusive (package absent)). DailyCooking (3 pb goldens, every ProBuilder-present path) pending: the developer skipped DailyCooking for now.

**Quality checks (8a–8e).**
- `unity/package.json` lists none of ProBuilder, Cinemachine, VFX Graph, URP, HDRP.
- The package compiles in a project with none of them; every guarded group answers "needs <package>" there.
- Every command is in the manifest and has a golden or a listed skip reason.

---

## Slice 9 — `gen`: image, audio and 3D-model generation  ⛔ FLOOR: security — secrets (≥ excellent)

**ACs:** spec Slice 9 (2 ACs). Commands: gen 20 (providers, image, audio, model, import, statuses, cancels,
remove-background, import-file, import-search/preview).

**Design intent.** Talk to the generation services with ucli's own HTTP code, reading keys from where the user
already stored them, and never leaking a key.

**Research step (first task of the slice, on this slice's tier; not resolved at planning time).** For each provider
ucli exposes (fal, meshy, tripo, sketchfab, openrouter, plus the local image path), fetch the provider's official
HTTP API docs and record in `docs/plans/ucli-gen-providers.md`: auth header, submit endpoint, status endpoint,
result/download URL, rate limits, error shapes. MCP's source may be read to learn which endpoints it calls; no code
is copied. The developer reviews that note before provider code is written.

**Structure.** `AssetGen/GenJobStore` (pending jobs `gen.status`, cancel), `IHttpTransport` + `UnityWebRequestTransport`
(main-thread, async via the pending protocol), one adapter per provider (`FalProvider`, `MeshyProvider`,
`TripoProvider`, `SketchfabProvider`, `OpenRouterProvider`, `LocalImageProvider`), `ModelImporter` (download → place
under `Assets/` → import), `KeyStore` (decision 17: `WindowsCredentialKeys` via `CredReadW` P/Invoke,
`MacKeychainKeys` via `/usr/bin/security find-generic-password`, `LinuxSecretKeys` via `secret-tool lookup`,
`EnvKeys`), `SecretScrubber` (`static string Scrub(string text, IEnumerable<string> secrets)`; every error leaving
the bridge goes through it).

**Collaborators.** Providers → `IHttpTransport` + `KeyStore`; ops → `GenJobStore` → `BridgeReplies.Pending`.

**Control flow.** No key → `gen <provider> needs an API key (set UCLI_<PROVIDER>_API_KEY or …)` without echoing
anything; submit → pending → poll → download → import; any HTTP error → scrubbed message.

**Test strategy.** C# with a `FakeHttpTransport`: one happy path per provider (submit → poll → import),
provider error text containing the key comes back scrubbed, missing key message, env override order
(`UCLI_*` before `MCPFORUNITY_*` before OS store). `KeyStoreTests` with the OS stores behind an interface. Live:
`gen image-providers` golden; one real generation gated by `UCLI_LIVE_GEN=1` (costs money).

**Standards.** `clean-code: error handling`; `tdd-practices: security checks` (secret never in output).

**Build-agent tier:** best.

**Quality checks.**
- No key in the project, the discovery file, logs, or any reply.
- Keys are only read, never written.

**Status (final integration, 2026-12-08):** integrated on `feat/own-bridge`; atlantis verified with no paid call (non-paid `gen` goldens match, EditMode with fake providers and KeyStoreTests green, `UCLI_LIVE_GEN` never set). Both spec ACs unticked: no live generation run; MCP's encrypted key file is deliberately not read (developer to confirm the AC wording).

---

## Slice 10 — Cut-over: doctor, help, docs, contract tests

**ACs:** spec Slice 10 (7 ACs).

**Design intent.** Remove every trace of the MCP path and prove the whole package on 2022.3 and 6.x, with MCP
removed and with MCP present.

**Structure.** Delete `tools/extract_actions.py`, `fixtures/tool_actions.json`, `fixtures/tool_params.json`,
`tests/test_param_coverage.py` (its job is done by `test_wire_contract.py`, whose "pending migration" list is now
empty). `project.py`: remove `status_dir`, `read_status`, `read_port_file`, `UNITY_MCP_STATUS_DIR`. `doctor.py`:
drop `mcp_package_check`; add bridge checks (discovery file, pid alive, ping, token accepted, bridge enabled).
Regenerate `ucli help --markdown` into the README. README: install without MCP; "Editor bridge" section (loopback,
token, discovery file, Editor-only, per-user off switch, ports 6500–6599). `skill/SKILL.md`: drop MCP wording.
`bench/compare.py`: latency + goldens only.

**Test strategy.** Full pytest; full EditMode suite; full live suite with goldens: (a) consumer project with
`com.coplaydev.unity-mcp` removed, (b) same with it installed and Claude Code's MCP server connected,
(c) DailyCooking (6000.6) with MCP removed. Results recorded in `bench/RESULTS.md`.

**Standards.** `clean-code: YAGNI` (no compatibility shim), `ai-ergonomics: single source of truth`.

**Build-agent tier:** excellent.

**Quality checks.**
- `grep -ri "unity-mcp\|MCPForUnity\|_mcp_\|UNITY-MCP"` over `ucli/ unity/ tests/ skill/ README.md` finds only the
  decision-17 key names and the goldens' recorded commands.
- No file under `unity/` contains code copied from MCP for Unity (reviewer spot-checks the largest areas against
  @30d2207509).
- pytest, EditMode and live suites green on 2022.3 and 6000.6, including every JSON golden through
  `json_compare.py`, with no volatile entry added after the developer reviewed the list in Slice 1.

**Status (final integration, 2026-12-08):** integrated on `feat/own-bridge`; atlantis (2022.3) verified with MCP installed (live (b) 50/2 skip/1 xpass, goldens 250/254, the 4 explained; EditMode 1355 / 0 fail / 46 inconclusive) and with MCP removed (live (a) 48 / 4 skip / 1 xpass / 0 fail, goldens subset matched after the `prefab create` selection fix). Results in `bench/RESULTS.md`. 5 of 7 ACs ticked; open: suite (c) on 6000.6 (DailyCooking skipped by the developer) and the full EditMode run with MCP removed.

---

## End-of-spec review

| Agent | Why | Tier |
|---|---|---|
| `reviewer` | always: spec coverage, ship recommendation, plus a security pass over the floors (token path, loopback, frame limits, exec blocked patterns, key handling) | best |
| `review-coupling` | mandatory (floored slices): Editor → Runtime direction; transport vs. handlers | excellent |
| `review-code-quality` | ~350 fresh handlers: SRP, duplication across areas, shared helpers actually used | excellent |
| `review-tests` | security test depth on 1, 2, 4, 9; every mutating command has an effect test; goldens wired | excellent |

Floors enforced unconditionally on slices 1, 2, 4, 9 at ≥ excellent (all four planned at best).

## Escalation Log

(empty — `/bee:plan-implementer` appends one-way tier bumps here with reasons)
