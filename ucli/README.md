# ucli

Token-lean CLI for three targets: the Unity Editor (through ucli's own Editor bridge, shipped in the
`com.gamedev.ucli` package), the running game (through the in-game `UcliAgent`, in Editor Play mode or on an Android
dev build), and project files (no Editor needed). It needs no other Unity package: no MCP server, no extra
dependency in the project.
Output is one fact per line; `--json` returns the raw data.

## Install

Needs Python 3.11 or newer (the project config reads TOML with `tomllib`).

```
git clone git@github.com:HungLeAnh/GameDevUCLI.git
cd GameDevUCLI/ucli
pip install -e .           # the `ucli` command
pip install -e ".[dev]"    # plus pytest, for the test suite
```

`pip` puts `ucli.exe` in the Scripts folder of the Python that ran it. Find that folder with
`python -c "import sysconfig; print(sysconfig.get_path('scripts'))"` and add it to your user `PATH`. Without the PATH
change, `python -m ucli.cli <command>` works from any folder.

Install the skill for Claude Code (`skill/SKILL.md`): `ucli install-skill` writes `~/.claude/skills/ucli/SKILL.md`;
`ucli install-skill --to-project` writes into the current project's `.claude/` folder instead. The install copies the
file from this checkout, so keep the checkout in place (or reinstall after moving it).

## Use it in a Unity project

The project root is the folder that holds `Assets/` and `ProjectSettings/`. ucli finds it from the current folder, or
from `--project PATH` / the `UCLI_PROJECT` environment variable.

Add the package to the project's `Packages/manifest.json`. That one line is enough; the project needs no C# of its own.

```json
"dependencies": {
    "com.gamedev.ucli": "git@github.com:HungLeAnh/GameDevUCLI.git?path=/ucli/unity#Dev"
}
```

To work on the package itself, point at your local checkout instead (Unity compiles your edits after
`ucli refresh --wait`). `testables` is optional; it lets Unity's Test Runner run the package's EditMode tests
(`ucli test run --mode EditMode --group Ucli`).

```json
"dependencies": {
    "com.gamedev.ucli": "file:<checkout>/ucli/unity"
},
"testables": [
    "com.gamedev.ucli"
]
```

Open the project in the Editor and run `ucli doctor`: it checks the project, the Editor version and the bridge. The
package works on Unity 2022.3 and on 6000.x. Optional Unity packages (ProBuilder, Cinemachine, VFX Graph, URP/HDRP) are
used when the project has them; the groups that need one say `<group> needs <package>` when it is missing.

## Quick start

Run ucli from the project folder (or anywhere below it) while the Editor is open. `ucli help` lists the groups,
`ucli help <group>` shows a group's commands, and every command takes `--json` for the raw data.

**Check the connection**

```
ucli status                 # ready 2022.3.62f3 port=6500 play=no compiling=no
ucli doctor                 # project, Editor version, bridge: enabled, discovery, pid, ping, token
```

**Look around the scene**

```
ucli scene active           # the active scene
ucli scene tree --depth 2   # indented hierarchy: name [Comp1,Comp2] (inactive)
ucli go find Player         # /path [comps] active|inactive, one line per match
ucli go find Rigidbody --by by_component
ucli go components 12345    # a GameObject's components and fields (instance id from `go find --json`)
```

**Edit** (each edit is one Undo step)

```
ucli go create Enemy --primitive Cube --position [0,1,0]
ucli go modify Enemy --name Boss --active false
ucli comp add Boss Rigidbody --set mass=5
ucli comp set Boss Rigidbody --set useGravity=false
ucli prefab create Boss Assets/Prefabs/Boss.prefab
ucli scene save
ucli editor undo
```

**Code, compile, console, tests**

```
ucli refresh --wait         # import changes and wait for the compile; prints compile errors (exit 6)
ucli console --new          # errors and warnings added since the last --new
ucli exec "return Application.unityVersion;"     # run C# in the Editor, print the returned value
ucli test run --mode EditMode --filter MyTests   # exit 5 when a test fails
```

**Assets**

```
ucli asset search Boss --type Prefab
ucli asset refs Assets/Prefabs/Boss.prefab       # assets that reference it
ucli missing                # missing scripts and null references: /path Comp.field
```

**The running game** (Play mode in the Editor; add `-d [serial]` for an Android dev build)

```
ucli editor play
ucli here                   # one line: scene, time, fps, timeScale, top canvases
ucli ui                     # visible UI, topmost first: #id [b]utton/[t]ext name "label" (x,y)
ucli click "#7"             # tap a UI element by its #id (or "label", name, /path), then print `here`
ucli get S:ScoreManager.score
ucli editor stop
```

**Many commands in one round trip**

```
ucli batch <<'EOF'
go create A --primitive Sphere
go create B --primitive Cube --parent A
scene save
EOF
```

Exit codes: 0 ok, 1 the command failed, 2 bad usage, 3 the Editor is unreachable or a request may already have run
(ucli never sends it twice), 4 timeout, 5 tests failed, 6 compile errors. In Git Bash, prefix calls that pass
`/paths` with `MSYS_NO_PATHCONV=1`.

## Editor bridge

Edit-mode commands travel over a bridge that the package starts inside the Editor. The rules it keeps:

- **Loopback only.** It listens on `127.0.0.1`, on the first free port in 6500-6599 (after a domain reload it takes
  the port it had). At most 8 clients at once; requests larger than 16 MB are refused.
- **Token.** Every request must carry a random per-session token (128 bits), compared in constant time. It lives in
  the Editor's `SessionState`: a domain reload keeps it, an Editor restart makes a new one. Only a literal `ping`
  is answered without it.
- **Discovery file.** `~/.ucli/bridge-<project hash>.json` holds `{port, pid, token, reloading, unity_version,
  project_path, started_at}`. It is written atomically, deleted when the Editor quits, and a file whose Editor pid is
  dead is ignored and removed by the client. On macOS / Linux the Editor makes `~/.ucli` 0700 and the file 0600
  before the token goes in (the agent's port file too), and ucli warns if it finds the file readable by others. `UCLI_HOME` moves the `~/.ucli` folder. Whoever can read your home folder
  can read the token: it protects against other programs on the machine that cannot, and against web pages.
- **Editor only.** The bridge code is in Editor assemblies: a player build, Development or not, contains none of it.
  It does not start in Asset Import worker processes. (The in-game agent, below, is a separate thing.)
- **Per-user off switch.** Unity > Preferences > ucli > Editor bridge (EditorPrefs `Ucli.Bridge.Enabled`, per user,
  default on). Turning it off stops the listener and removes the discovery file at once; the Editor then writes
  `bridge-<hash>.disabled`, and ucli says the bridge is turned off instead of "Editor not running".
- **Code execution.** `ucli exec` compiles C# in the Editor. It refuses a list of dangerous patterns (file deletion,
  process start or kill, registry, sockets, endless loops, quitting the Editor) unless you pass `--unsafe`. That check
  is textual: a seatbelt against accidents, not a security boundary (reflection or an alias still reaches any API).
  The token is the boundary: treat it like a password to your Editor.

`ucli doctor` reports each part: `bridge-enabled`, `discovery`, `pid`, `status`, `ping` and `token`. A request the bridge
may already have run is never sent twice: if the connection drops after the request was sent, or the request times out
after its handler started on the Editor's main thread, ucli exits 3 and says so.

## Device builds: the `UCLI_AGENT` define

The in-game agent compiles into the Editor and into any player that defines `UCLI_AGENT` (the runtime asmdef has
`defineConstraints: UNITY_EDITOR || UCLI_AGENT`). Builds without the define contain no agent.

```
ucli dev agent-define on     # adds UCLI_AGENT to the Android scripting define list (needs the Editor open)
ucli dev agent-define off    # removes it again
```

Build and install the dev build with `ucli dev install <apk>` and `ucli dev launch`. Then `ucli -d [serial] <command>`
sends the agent commands (`here`, `ui`, `click`, `get`, ...) to the device through `adb forward`.

Only Development builds may carry the agent:

- A player that is not a Development build refuses to start it (one warning in the log).
- While `UCLI_AGENT` is defined, a build without **Development Build** ticked fails in a pre-build check
  (`UcliReleaseBuildGuard`). `agent-define on` reminds you of this.
- The same guard checks again once the player scripts are compiled. A non-Development build whose compiled
  assemblies include `Ucli.Runtime` fails, wherever `UCLI_AGENT` came from: the PlayerSettings list,
  `BuildPlayerOptions.extraScriptingDefines` or a `csc.rsp` file.

### Agent security: the per-launch token

The agent listens on `127.0.0.1` only. On Android, loopback is shared by every installed app, and the agent can
`set` and `invoke` anything in the game. So every launch creates a random 128-bit token, and every JSON request must
carry it. A request without it gets `bad or missing agent token` and its connection is closed. A literal `ping` needs
no token: it tells no more than the connection greeting.

Where the client finds the token:

- **Editor:** the port file `~/.ucli/agent-<project hash>.json` (`{port, pid, token}`).
- **Device:** `ucli-agent.json` in the app's internal files dir (`Context.getFilesDir()`, `/data/user/0/<package>/files`).
  Only the app itself, and `run-as` on a debuggable build, can read it. The agent never writes to shared storage
  (`Android/data`): apps holding a storage permission can read that on Android 10 and older. ucli tries these in
  order, once per ucli process:
  1. `adb shell run-as <package> cat files/ucli-agent.json`. Development Builds are debuggable, so `run-as` works.
  2. the last `UCLI-AGENT token=… port=…` line in `adb logcat -d -v brief -s Unity` that comes from the game's own pid
     (`adb shell pidof <package>`)

  The package id is the Android `applicationIdentifier` in `ProjectSettings/ProjectSettings.asset`. Without it, ucli
  reads only the last `UCLI-AGENT` line of `adb logcat -d -s Unity`. If both fail, `ucli dev log --grep UCLI-AGENT`
  shows the token line.

Install agent builds only on test devices, and never ship one.

## `gen` API keys

`gen` talks to the providers from the Editor, so the Editor reads the keys, never ucli: a key never crosses the
bridge. For provider `<p>` (fal, openrouter, tripo, meshy, sketchfab) it looks, in order, at:

- the environment variable `UCLI_<P>_API_KEY` or `MCPFORUNITY_<P>_API_KEY` **of the Unity Editor process**. Setting it
  in the shell that runs ucli does nothing; set it where the Editor (or Unity Hub) is started, then restart the Editor;
- the OS credential store, entry `MCPForUnity.AssetGen:<p>`: Windows Credential Manager, macOS Keychain, or the Linux
  secret service (`secret-tool`).

A key is only ever sent over https to its provider's own host, never along a redirect, and is blanked out of every
reply and error.

## Project config (optional)

`ucli config init` writes a commented example to `<project root>/.ucli/config.toml`. It never overwrites an existing
file. Without the file ucli works with its defaults. The file holds two tables:

```toml
[here.fields]                       # UcliPath expressions that `here` and `click` print with the game state
score = "S:ScoreManager.score"

[aliases]                           # short names for ucli lines; `ucli x menu extra-args` appends the args
menu = "click Button_Menu"
```

`ucli x` lists the aliases. An alias runs in-process and may not call `x`.

## Tests and benchmark

- `python -m pytest` runs the unit suite (no Editor needed).
- `UCLI_LIVE=1 python -m pytest tests/live` runs read-only checks against the Editor of the project you are in.
- `python bench/compare.py --markdown` times a set of commands and the bridge round trip against the Editor of the
  project you are in; `python bench/compare.py --goldens atlantis --setup-ucli-path <checkout>/ucli` compares every
  command's text and `--json` output with the committed goldens (`tests/live/goldens`). Results of the last run are in
  `bench/RESULTS.md`.
- After a killed `ucli test run`, `ucli test clear` ends the job the Editor still thinks is running.

## Command reference

The block below is the output of `ucli help --markdown`, generated from the command registry. After a change to the
commands, regenerate it with `python -m ucli.cli help --markdown` and replace the text between the markers.

<!-- ucli-help:start -->
# ucli command reference

Generated by `ucli help --markdown` from the command registry.

## `anim`

- `anim animator-crossfade <target> [--by X] <state> [--duration X] [--layer X]` - crossfade to a state
  - `target`: GameObject with an Animator
  - `by`: by_name|by_path|by_id|by_tag
  - `layer`: Animator layer index
- `anim animator-get-info <target> [--by X]` - Animator state and parameters
  - `target`: GameObject with an Animator
  - `by`: by_name|by_path|by_id|by_tag
- `anim animator-get-parameter <target> [--by X] <parameter>` - one Animator parameter
  - `target`: GameObject with an Animator
  - `by`: by_name|by_path|by_id|by_tag
- `anim animator-play <target> [--by X] <state> [--layer X]` - play a state
  - `target`: GameObject with an Animator
  - `by`: by_name|by_path|by_id|by_tag
  - `layer`: Animator layer index
- `anim animator-set-enabled <target> [--by X] <enabled>` - enable or disable the Animator
  - `target`: GameObject with an Animator
  - `by`: by_name|by_path|by_id|by_tag
- `anim animator-set-parameter <target> [--by X] <parameter> [--type X]` - set a parameter; value=... via key=value
  - `target`: GameObject with an Animator
  - `by`: by_name|by_path|by_id|by_tag
- `anim animator-set-speed <target> [--by X] <speed>` - animator speed
  - `target`: GameObject with an Animator
  - `by`: by_name|by_path|by_id|by_tag
- `anim clip-add-curve <path> <property> [--type X] [--relative-path X]` - add or replace a float curve; keys=[...] via key=value
  - `path`: Assets/... .anim
- `anim clip-add-event <path> [--time X] [--function X]` - add an animation event
  - `path`: Assets/... .anim
- `anim clip-assign <target> [--by X] <path>` - assign a clip to a GameObject
  - `target`: GameObject with an Animator
  - `by`: by_name|by_path|by_id|by_tag
  - `path`: Assets/... .anim
- `anim clip-create <path> [--name X] [--length X] [--frame-rate X] [--loop X]` - create a clip
  - `path`: Assets/... .anim
- `anim clip-create-preset <path> <preset> [--duration X] [--amplitude X] [--loop X] <target> [--by X]` - generate a clip from a preset
  - `path`: Assets/... .anim
  - `preset`: bounce|rotate|pulse|fade|...
  - `target`: GameObject with an Animator
  - `by`: by_name|by_path|by_id|by_tag
- `anim clip-get-info <path>` - clip length, curves and events
  - `path`: Assets/... .anim
- `anim clip-remove-event <path> [--index X] [--function X] [--time X]` - remove an animation event
  - `path`: Assets/... .anim
- `anim clip-set-curve <path> <property> [--type X] [--relative-path X]` - set a float curve; keys=[...] via key=value
  - `path`: Assets/... .anim
- `anim clip-set-vector-curve <path> <property> [--type X] [--relative-path X]` - set a vector curve; keys=[...] via key=value
  - `path`: Assets/... .anim
- `anim controller-add-blend-tree-child <path> <state> [--clip X] [--layer X] [--threshold X]` - add a child motion to a blend tree; position=[...] via key=value
  - `path`: Assets/... .controller
- `anim controller-add-layer <path> <name> [--weight X] [--blending-mode X]` - add a layer
  - `path`: Assets/... .controller
- `anim controller-add-parameter <path> <name> [--type X] [--default X]` - add a parameter
  - `path`: Assets/... .controller
- `anim controller-add-state <path> <state> [--layer X] [--clip X]` - add a state
  - `path`: Assets/... .controller
- `anim controller-add-transition <path> <from> <to> [--layer X]` - add a transition; conditions=[...] via key=value
  - `path`: Assets/... .controller
- `anim controller-assign <path> <target> [--by X]` - assign a controller to a GameObject
  - `path`: Assets/... .controller
  - `target`: GameObject with an Animator
  - `by`: by_name|by_path|by_id|by_tag
- `anim controller-create <path>` - create an AnimatorController
  - `path`: Assets/... .controller
- `anim controller-create-blend-tree-1d <path> <state> [--parameter X] [--layer X]` - 1D blend tree state
  - `path`: Assets/... .controller
- `anim controller-create-blend-tree-2d <path> <state> [--parameter-x X] [--parameter-y X] [--layer X] [--blend-type X]` - 2D blend tree state
  - `path`: Assets/... .controller
- `anim controller-get-info <path>` - layers, states and parameters
  - `path`: Assets/... .controller
- `anim controller-remove-layer <path> [--index X] [--name X]` - remove a layer
  - `path`: Assets/... .controller
- `anim controller-set-layer-weight <path> <weight> [--index X] [--name X]` - layer weight
  - `path`: Assets/... .controller

## `asset`

- `asset components <path>` - components on a prefab asset
  - `path`: Assets/...
- `asset create <path> <type> [--set X]` - create an asset
  - `path`: Assets/...
  - `type`: Material|Folder|PhysicsMaterial|<ScriptableObject class>
  - `set`: property=value; repeatable
- `asset delete <path>` - delete an asset (to the OS trash)
  - `path`: Assets/...
- `asset deps <path> [--recursive]` - assets this asset depends on
  - `path`: Assets/...
  - `recursive`: include indirect dependencies
- `asset duplicate <path> <destination>` - duplicate an asset
  - `path`: Assets/...
- `asset folder <path>` - create a folder
  - `path`: Assets/...
- `asset import <path>` - reimport an asset
  - `path`: Assets/...
- `asset info <path> [--preview]` - asset details
  - `path`: Assets/...
- `asset modify <path> [--set X]` - set asset properties
  - `path`: Assets/...
  - `set`: property=value; repeatable
- `asset move <path> <destination>` - move or rename an asset
  - `path`: Assets/...
- `asset refs <path> [--in X]` - assets whose serialized data references this asset (GUID search)
  - `path`: Assets/...
  - `in`: narrow the search, e.g. 't:Prefab|t:Scene' (default: every text asset)
- `asset search [pattern] [--type X] [--path X] [--page X] [--page-size X]` - find assets
  - `pattern`: name filter or Unity search string
  - `type`: Prefab|Scene|Material|Texture|...
  - `path`: folder scope

## `batch`

- `batch [--file X] [--stop-on-error]` - Run ucli lines from stdin or a file; consecutive bridge lines go in one bridge.batch
  - `file`: script file (default: stdin)

## `bbuild`

- `bbuild --method X` - batch-mode -executeMethod with the build summary; extra Unity args after --
  - `method`: Namespace.Class.Method of a static build method

## `btest`

- `btest [--mode X] [--filter X]` - run tests in batch mode (Editor closed); same summary as `test run`, exit 5 on failures
  - `mode`: EditMode|PlayMode (default EditMode)
  - `filter`: Unity -testFilter names

## `build`

- `build batch [--targets X] [--profiles X] [--output-dir X] [--development] [--options X]` - build several targets or profiles
  - `development`: development build
- `build cancel <job>` - cancel a build job (a batch, or a build not started yet)
- `build platform [--target X] [--subtarget X]` - active build platform
- `build profiles [--profile X] [--activate]` - build profiles
- `build run [--target X] [--subtarget X] [--output-path X] [--scenes X] [--development] [--scripting-backend X] [--profile X] [--options X]` - start a build and follow the job
  - `target`: windows64|android|ios|webgl|...
  - `development`: development build
  - `options`: build options, e.g. clean_build,auto_run
- `build scenes [--scenes X]` - scenes in the build settings
- `build settings <property> [--target X] [--value X]` - read or set a build setting
  - `property`: product_name|company_name|version|bundle_id|...
- `build status <job>` - build job state

## `call`

- `call <tool>` - Call any bridge wire type: call <type> key=value ... (e.g. scene.active; JSON values, dotted keys nest)
  - `tool`: wire type, e.g. scene.active (see `call bridge.manifest`)

## `cam`

- `cam add-extension <camera> [--by X] <extension>` - add a CinemachineExtension
  - `camera`: camera GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `cam create-camera <name> [--preset X] [--priority X]` - create a camera
  - `preset`: follow|look_at|top_down|...
- `cam ensure-brain` - add a CinemachineBrain to the main camera
- `cam force-camera <camera> [--by X]` - force a camera live
  - `camera`: camera GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `cam get-brain-status` - brain state and active camera
- `cam list-cameras` - cameras in the scene
- `cam release-override` - release a forced camera
- `cam remove-extension <camera> [--by X] <extension>` - remove a CinemachineExtension
  - `camera`: camera GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `cam screenshot [--file-name X] [--super-size X] [--include-image]` - capture the Game view
  - `file-name`: screenshot file name
  - `super-size`: resolution multiplier
  - `include-image`: return the image data
- `cam screenshot-multiview [--file-name X] [--super-size X] [--include-image]` - capture a surround set of views
  - `file-name`: screenshot file name
  - `super-size`: resolution multiplier
  - `include-image`: return the image data
- `cam set-aim <camera> [--by X] [--aim-type X]` - Cinemachine aim
  - `camera`: camera GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `cam set-blend [--duration X] [--style X]` - default blend between cameras
- `cam set-body <camera> [--by X] [--body-type X]` - Cinemachine body
  - `camera`: camera GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `cam set-lens <camera> [--by X] [--fov X] [--near X] [--far X] [--ortho-size X]` - lens settings
  - `camera`: camera GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `cam set-noise <camera> [--by X]` - Cinemachine noise; properties={...} via key=value
  - `camera`: camera GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `cam set-priority <camera> [--by X] <priority>` - camera priority
  - `camera`: camera GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `cam set-target <camera> [--by X] [--follow X] [--look-at X]` - set Follow and LookAt targets
  - `camera`: camera GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `follow`: follow target name
  - `look-at`: look-at target name
- `cam shot [--file-name X] [--super-size X] [--include-image]` - alias of screenshot
  - `file-name`: screenshot file name
  - `super-size`: resolution multiplier
  - `include-image`: return the image data

## `click`

- `click <target> [--force] [--settle X]` - pointer down/up/click on a UI element, wait, then print the `here` line
  - `target`: #id from `ui`, "label", name, or /path suffix
  - `force`: click even when not interactable or blocked
  - `settle`: ms to wait after the click (default 300)

## `close`

- `close` - exit the Editor via the bridge (unsaved changes are lost); waits for it to go

## `comp`

- `comp add <target> <type> [--by X] [--set X]` - add a component, optionally setting fields
  - `target`: name, path or instance id
  - `type`: component type name
  - `by`: by_name|by_path|by_id|by_tag
  - `set`: field=value; repeatable
- `comp remove <target> <type> [--by X] [--index X]` - remove a component
  - `target`: name, path or instance id
  - `type`: component type name
  - `by`: by_name|by_path|by_id|by_tag
  - `index`: which one when several
- `comp set <target> <type> [--by X] [--index X] [--set X]` - set component fields
  - `target`: name, path or instance id
  - `type`: component type name
  - `by`: by_name|by_path|by_id|by_tag
  - `set`: field=value; repeatable

## `config`

- `config init` - write a commented example <root>/.ucli/config.toml (never overwrites)

## `console`

- `console [--grep X] [--count X] [--type X] [--new]` - errors and warnings, deduplicated: E|W message ×count file:line
  - `grep`: case-insensitive substring (a regex with --new)
  - `count`: stop after N matching entries (oldest first)
  - `type`: error,warning,log (replaces the default types)
  - `new`: only entries added since the previous --new call
- `console all [--grep X] [--count X] [--type X] [--new]` - everything, deduplicated
  - `grep`: case-insensitive substring (a regex with --new)
  - `count`: stop after N matching entries (oldest first)
  - `type`: error,warning,log (replaces the default types)
  - `new`: only entries added since the previous --new call
- `console clear` - clear the console
- `console errors [--grep X] [--count X] [--type X] [--new]` - errors and warnings, deduplicated
  - `grep`: case-insensitive substring (a regex with --new)
  - `count`: stop after N matching entries (oldest first)
  - `type`: error,warning,log (replaces the default types)
  - `new`: only entries added since the previous --new call
- `console log [--grep X] [--count X] [--type X] [--new]` - plain log lines, deduplicated
  - `grep`: case-insensitive substring (a regex with --new)
  - `count`: stop after N matching entries (oldest first)
  - `type`: error,warning,log (replaces the default types)
  - `new`: only entries added since the previous --new call

## `dev`

- `dev agent-define <switch>` - add or remove UCLI_AGENT in the Android scripting defines (Editor); prints the list
  - `switch`: on | off
- `dev devices` - connected Android devices: serial, state, model
- `dev forward` - adb forward tcp:17777 tcp:7777 (idempotent)
- `dev install <apk> [--replace]` - install an APK on the device
  - `apk`: path to the APK
  - `replace`: reinstall, keeping app data (-r)
- `dev launch [--pkg X]` - start the app on the device
  - `pkg`: package id (default: the project's Android applicationIdentifier)
- `dev log [--new] [--crash] [--grep X] [--lines X]` - logcat of tags Unity, CRASH, AndroidRuntime, DEBUG, libc
  - `new`: only lines since the previous --new call (per device)
  - `crash`: crash tags only: CRASH, AndroidRuntime, DEBUG, libc
  - `grep`: regex a line must match
  - `lines`: keep the last N lines (default 100)
- `dev shell <command>` - adb shell passthrough
  - `command`: one quoted string, e.g. "pm list packages -3"
- `dev shot` - full-resolution PNG of the device screen via adb (works without the agent)
- `dev stop [--pkg X]` - force-stop the app
  - `pkg`: package id (default: the project's Android applicationIdentifier)

## `diff`

- `diff [name] [--exact]` - what changed on screen since `snap`: +/- lines only (ids and coordinates ignored)
  - `name`: default: last
  - `exact`: keep #ids and coordinates in the comparison

## `doctor`

- `doctor` - one line per check: project, Editor, bridge (switch, discovery file, pid, ping, token), agent, adb, rg

## `dump`

- `dump <expr> [--depth X]` - list members of an object (or the statics of T:Type), one per line
  - `expr`: UcliPath, e.g. G:/Canvas/Btn:Button.interactable or S:SomeType.field
  - `depth`: nesting levels (default 2)

## `editor`

- `editor pause` - toggle pause
- `editor play` - enter Play mode
- `editor redo` - Undo.PerformRedo
- `editor selection` - current selection
- `editor state` - ready/busy, play, compiling, active scene
- `editor stop` - leave Play mode
- `editor tool <name>` - set the active scene tool
  - `name`: View|Move|Rotate|Scale|Rect|Transform
- `editor undo` - Undo.PerformUndo
- `editor windows` - open editor windows

## `editors`

- `editors` - installed Unity Editors; * marks the project's version

## `elog`

- `elog [--errors] [--new] [--lines X] [--follow]` - Unity Editor.log: tail, --errors, --new, --follow
  - `errors`: only error CSxxxx / Exception / Error / Failed lines, plus the line after each
  - `new`: only lines added since the previous --new call (first call: the last --lines)
  - `lines`: how many lines to show (default 50)
  - `follow`: keep printing new lines until --timeout seconds pass

## `exec`

- `exec [code] [--file X] [--unsafe]` - run C# in the Editor; prints only the returned value
  - `code`: C# expression, or a method body (with `;` / `return`)
  - `file`: read the C# body from a file
  - `unsafe`: turn the bridge's blocked-pattern safety check off

## `find`

- `find <query>` - find live objects by type name, or GameObjects by name
  - `query`: type name (live objects) or GameObject name fragment

## `gen`

- `gen audio <prompt> [--provider X] [--model X] [--duration X] [--name X] [--output-folder X]` - generate; prints the result or a pending job id
  - `duration`: seconds
  - `output-folder`: folder under Assets/
- `gen audio-cancel <job>` - cancel a generation job
  - `job`: job id from a pending request
- `gen audio-providers` - available providers
- `gen audio-status <job>` - generation job state
  - `job`: job id from a pending request
- `gen image <prompt> [--provider X] [--model X] [--mode X] [--image-path X] [--image-url X] [--transparent] [--as-sprite] [--width X] [--height X] [--name X] [--output-folder X]` - generate; prints the result or a pending job id
  - `mode`: text|image
  - `output-folder`: folder under Assets/
- `gen image-cancel <job>` - cancel a generation job
  - `job`: job id from a pending request
- `gen image-providers` - available providers
- `gen image-remove-background <image>` - not implemented in this bridge version (tool answers with error)
- `gen image-status <job>` - generation job state
  - `job`: job id from a pending request
- `gen import <uid> [--target-size X] [--name X] [--output-folder X]` - import a library model (writes ATTRIBUTION.txt next to it); prints the result or a pending job id
  - `output-folder`: folder under Assets/
- `gen import-cancel <job>` - cancel an import job
  - `job`: job id from a pending request
- `gen import-file <source> [--name X] [--output-folder X] [--target-size X] [--animation-type X]` - import a local model file
  - `source`: .fbx|.obj|.glb|.gltf|.zip under Assets/ or an absolute path
  - `output-folder`: folder under Assets/
- `gen import-preview <uid>` - preview a library model
- `gen import-providers` - available providers
- `gen import-search <query> [--categories X] [--downloadable] [--count X] [--cursor X]` - search the model library
- `gen import-status <job>` - import job state
  - `job`: job id from a pending request
- `gen model <prompt> [--provider X] [--model X] [--mode X] [--image-path X] [--image-url X] [--format X] [--target-size X] [--texture X] [--tier X] [--name X] [--output-folder X]` - generate; prints the result or a pending job id
  - `mode`: text|image
  - `format`: glb|fbx|obj
  - `output-folder`: folder under Assets/
- `gen model-cancel <job>` - cancel a generation job
  - `job`: job id from a pending request
- `gen model-providers` - available providers
- `gen model-status <job>` - generation job state
  - `job`: job id from a pending request

## `get`

- `get <expr>` - read a value: ucli get S:Type.field
  - `expr`: UcliPath, e.g. G:/Canvas/Btn:Button.interactable or S:SomeType.field

## `gfx`

- `gfx bake-cancel` - cancel the running bake
- `gfx bake-clear` - clear baked lighting
- `gfx bake-create-light-probe-group [--name X] [--spacing X] [--grid-size X]` - create a light probe group
- `gfx bake-create-reflection-probe [--name X] [--resolution X] [--mode X]` - create a reflection probe
- `gfx bake-get-settings` - Lightmapping settings
- `gfx bake-reflection-probe <target>` - bake one reflection probe
- `gfx bake-set-probe-positions <target>` - set probe positions; positions=[...] via key=value
- `gfx bake-set-settings` - Lightmapping settings; settings={...} via key=value
- `gfx bake-start [--async]` - start a lightmap bake
- `gfx bake-status` - bake progress
- `gfx feature-add <type> [--name X] [--material X]` - add a renderer feature
- `gfx feature-configure [--index X] [--name X]` - configure a renderer feature
  - `index`: renderer feature index
  - `name`: renderer feature name
- `gfx feature-list` - renderer features
- `gfx feature-remove [--index X] [--name X]` - remove a renderer feature
  - `index`: renderer feature index
  - `name`: renderer feature name
- `gfx feature-reorder <order>` - reorder renderer features
  - `order`: comma-separated indices
- `gfx feature-toggle [--index X] [--name X] [--active]` - enable or disable a feature
  - `index`: renderer feature index
  - `name`: renderer feature name
- `gfx pipeline-get-info` - render pipeline asset
- `gfx pipeline-get-settings` - pipeline settings
- `gfx pipeline-set-quality <level>` - quality level
  - `level`: quality level index or name
- `gfx pipeline-set-settings` - pipeline settings; settings={...} via key=value
- `gfx skybox-get` - active skybox material and fog
- `gfx skybox-set-ambient [--mode X] [--intensity X]` - ambient lighting; colors via key=value
- `gfx skybox-set-fog [--enabled X] [--mode X] [--density X] [--start X] [--end X]` - fog settings
- `gfx skybox-set-material <material>` - skybox material
- `gfx skybox-set-properties` - skybox material properties; properties={...}
- `gfx skybox-set-reflection [--intensity X] [--bounces X] [--mode X] [--resolution X] [--cubemap-path X]` - reflection source
- `gfx skybox-set-sun [--target X] [--name X]` - directional light used as sun
- `gfx stats-get` - rendering statistics
- `gfx stats-get-memory` - rendering memory
- `gfx stats-list-counters [--category X]` - profiler counters in a category
- `gfx stats-set-scene-debug <mode>` - scene view debug mode
- `gfx volume-add-effect <target> <effect>` - add an override effect
  - `target`: volume GameObject name, path or instance id
  - `effect`: volume effect type name, e.g. Bloom
- `gfx volume-create [--name X] [--global] [--weight X] [--priority X] [--profile-path X]` - create a volume
- `gfx volume-create-profile <path>` - create a volume profile asset
  - `path`: Assets/... .asset
- `gfx volume-get-info <target>` - volume settings and effects
  - `target`: volume GameObject name, path or instance id
- `gfx volume-list-effects <target>` - effects on a volume
  - `target`: volume GameObject name, path or instance id
- `gfx volume-remove-effect <target> <effect>` - remove an override effect
  - `target`: volume GameObject name, path or instance id
  - `effect`: volume effect type name, e.g. Bloom
- `gfx volume-set-effect <target> <effect>` - set an effect; parameters={...} via key=value
  - `target`: volume GameObject name, path or instance id
  - `effect`: volume effect type name, e.g. Bloom
- `gfx volume-set-properties <target> [--weight X] [--priority X]` - volume properties
  - `target`: volume GameObject name, path or instance id

## `go`

- `go components <id>` - a GameObject's components with their properties
  - `id`: instance id
- `go create <name> [--parent X] [--primitive X] [--tag X] [--layer X] [--position X] [--rotation X] [--scale X] [--set X]` - create a GameObject
  - `primitive`: Cube|Sphere|...
  - `position`: [x,y,z]
  - `set`: Comp.field=value; repeatable
- `go delete <target> [--by X]` - delete a GameObject
  - `target`: name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag|by_component
- `go duplicate <target> [--by X] [--new-name X] [--parent X]` - duplicate a GameObject
  - `target`: name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag|by_component
- `go find <term> [--by X] [--inactive]` - /path [comps] active|inactive, one per match
  - `term`: name, tag, layer, component type, path or instance id
  - `by`: name|tag|layer|component|path|id (default name)
  - `inactive`: include inactive objects
- `go get <id>` - one GameObject's details
  - `id`: instance id
- `go modify <target> [--by X] [--name X] [--parent X] [--active X] [--tag X] [--layer X] [--position X] [--rotation X] [--scale X] [--set X]` - rename, reparent, toggle active, move, set component fields
  - `target`: name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag|by_component
  - `position`: [x,y,z]
  - `set`: Comp.field=value; repeatable

## `help`

- `help [group] [--markdown]` - List groups, or the actions of one group (--markdown: the full reference)
  - `markdown`: the full command reference as markdown

## `here`

- `here` - one line: scene, t, fps, timeScale, top canvases, plus the project's [here] fields; Edit mode: via the bridge

## `install-skill`

- `install-skill [--to-project]` - copy the ucli skill (SKILL.md) for Claude Code
  - `to-project`: into <root>/.claude instead of ~/.claude

## `invoke`

- `invoke <expr>` - call a method; arguments are JSON literals
  - `expr`: a call: G:/Foo:Bar.Method(1,"x")

## `layer`

- `layer add <name>` - add a layer
- `layer list` - project layers as index: name
- `layer remove <name>` - remove a layer

## `loc`

- `loc [query] [--lang X] [--search X]` - I2 localization terms, no Editor needed: `key | lang: text` lines
  - `query`: exact term key, or /regex/ over keys
  - `lang`: language codes, or `all` (default: the source's first language)
  - `search`: match translations (case-insensitive) instead of keys

## `mat`

- `mat assign-material-to-renderer <target> <path> [--by X] [--slot X]` - assign a material to a renderer slot
  - `target`: GameObject name, path or instance id
  - `path`: Assets/... .mat
  - `by`: by_name|by_path|by_id|by_tag
  - `slot`: renderer material slot
- `mat color <path> [--property X]` - alias of set-material-color
  - `path`: Assets/... .mat
- `mat create <path> [--shader X]` - create a material; color=[r,g,b,a] via key=value
  - `path`: Assets/... .mat
  - `shader`: shader name, default Standard
- `mat get-material-info <path>` - shader and property values of a material
  - `path`: Assets/... .mat
- `mat set-material-color <path> [--property X]` - set a material color; color=[r,g,b,a] via key=value
  - `path`: Assets/... .mat
  - `property`: shader color property
- `mat set-material-shader-property <path> <property>` - set one shader property; value=... via key=value
  - `path`: Assets/... .mat
- `mat set-renderer-color <target> [--by X] [--slot X] [--mode X]` - set a renderer color; color=[r,g,b,a] via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `slot`: renderer material slot
  - `mode`: property_block|material

## `menu`

- `menu list [--search X] [--refresh]` - menu item paths
  - `search`: substring filter
  - `refresh`: rebuild the menu cache
- `menu run <path>` - execute a menu item
  - `path`: e.g. "Assets/Refresh"

## `missing`

- `missing [--scene] [--prefabs X]` - missing scripts and null references: /path Comp.field
  - `scene`: the loaded scene(s) (default)
  - `prefabs`: scan the prefab assets under this folder instead, e.g. Assets/Prefabs

## `open`

- `open` - start the project's Editor detached

## `pb`

- `pb append-vertices-to-edge [--target X] [--by X]` - vertex indices via key=value
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb auto-smooth [--target X] [--by X]` - automatic smoothing; angle via key=value
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb bevel-edges [--target X] [--by X]` - indices via key=value, e.g. faceIndices=[0,1]
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb bridge-edges [--target X] [--by X]` - indices via key=value, e.g. faceIndices=[0,1]
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb center-pivot [--target X] [--by X]` - center the pivot on the mesh
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb combine-meshes [--targets X]` - combine ProBuilder meshes
  - `targets`: comma-separated GameObject names
- `pb connect-elements [--target X] [--by X]` - indices via key=value, e.g. faceIndices=[0,1]
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb convert-to-probuilder [--target X] [--by X]` - convert a mesh to ProBuilder
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb create-poly-shape` - create from points; properties.points=[...] via key=value
- `pb create-polygon` - create a polygon; points=[...] via key=value
- `pb create-shape <shape>` - create a ProBuilder shape; dimensions via key=value
  - `shape`: Cube|Sphere|Cylinder|...
- `pb delete-faces [--target X] [--by X]` - indices via key=value, e.g. faceIndices=[0,1]
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb detach-faces [--target X] [--by X]` - indices via key=value, e.g. faceIndices=[0,1]
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb duplicate-and-flip [--target X] [--by X]` - duplicate a mesh and flip the copy
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb extrude-edges [--target X] [--by X]` - indices via key=value, e.g. faceIndices=[0,1]
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb extrude-faces [--target X] [--by X]` - indices via key=value, e.g. faceIndices=[0,1]
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb flip-normals [--target X] [--by X]` - indices via key=value, e.g. faceIndices=[0,1]
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb freeze-transform [--target X] [--by X]` - bake the transform into the mesh
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb get-mesh-info [--target X] [--by X]` - vertex, face and edge counts
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb insert-vertex [--target X] [--by X]` - vertex indices via key=value
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb merge-faces [--target X] [--by X]` - indices via key=value, e.g. faceIndices=[0,1]
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb merge-objects [--targets X]` - merge ProBuilder objects
  - `targets`: comma-separated GameObject names
- `pb merge-vertices [--target X] [--by X]` - vertex indices via key=value
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb move-vertices [--target X] [--by X]` - vertex indices via key=value
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb repair-mesh [--target X] [--by X]` - repair degenerate geometry
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb select-faces [--target X] [--by X]` - indices via key=value, e.g. faceIndices=[0,1]
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb set-face-color [--target X] [--by X]` - color=[r,g,b,a] for the selected faces
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb set-face-material [--target X] [--by X] [--material X]` - material for the selected faces
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb set-face-uvs [--target X] [--by X]` - UV settings via key=value
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb set-pivot [--target X] [--by X]` - pivot via key=value
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb set-smoothing [--target X] [--by X]` - smoothing groups via key=value
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb split-vertices [--target X] [--by X]` - vertex indices via key=value
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb subdivide [--target X] [--by X]` - indices via key=value, e.g. faceIndices=[0,1]
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb validate-mesh [--target X] [--by X]` - mesh validation problems
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `pb weld-vertices [--target X] [--by X]` - vertex indices via key=value
  - `target`: ProBuilder GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag

## `phys`

- `phys add-joint <target> <joint-type> [--by X] [--dimension X] [--connected-body X]` - add a joint
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `dimension`: 2d|3d (default 3d)
- `phys apply-force <target> [--by X] [--dimension X] [--force-type X]` - apply force; force=[...] via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `dimension`: 2d|3d (default 3d)
- `phys assign-physics-material <target> <material> [--by X] [--collider-type X]` - assign a physics material to a collider
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `phys configure-joint <target> [--by X] [--joint-type X] [--index X]` - configure a joint; motor/limits/spring/drive via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `joint-type`: fixed|hinge|spring|...
  - `index`: which component when several
- `phys configure-physics-material <path> [--dimension X]` - set material friction and bounciness; properties={...} via key=value
  - `dimension`: 2d|3d (default 3d)
- `phys configure-rigidbody <target> [--by X] [--dimension X] [--set X]` - Rigidbody fields, e.g. --set mass=2
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `dimension`: 2d|3d (default 3d)
  - `set`: field=value; repeatable; dotted names nest
- `phys create-physics-material <name> [--path X] [--dimension X]` - create a physics material
  - `dimension`: 2d|3d (default 3d)
- `phys get-collision-matrix [--dimension X]` - layer collision matrix
  - `dimension`: 2d|3d (default 3d)
- `phys get-rigidbody <target> [--by X] [--dimension X]` - Rigidbody values
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `dimension`: 2d|3d (default 3d)
- `phys get-settings [--dimension X]` - Physics settings
  - `dimension`: 2d|3d (default 3d)
- `phys linecast [--dimension X]` - hit along a segment; start=[...] end=[...] via key=value
  - `dimension`: 2d|3d (default 3d)
- `phys overlap [--dimension X] [--shape X] [--layer-mask X]` - objects overlapping a shape; position/size via key=value
  - `dimension`: 2d|3d (default 3d)
- `phys raycast [--dimension X] [--max-distance X]` - first hit; origin=[...] direction=[...] via key=value
  - `dimension`: 2d|3d (default 3d)
- `phys raycast-all [--dimension X] [--max-distance X]` - all hits; origin=[...] direction=[...] via key=value
  - `dimension`: 2d|3d (default 3d)
- `phys remove-joint <target> [--by X] [--joint-type X] [--index X]` - remove a joint
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `joint-type`: fixed|hinge|spring|...
  - `index`: which component when several
- `phys set-collision-matrix [--dimension X] [--layer-a X] [--layer-b X] [--collide X]` - layer collision pair
  - `dimension`: 2d|3d (default 3d)
- `phys set-settings [--dimension X]` - Physics settings; settings={...} via key=value
  - `dimension`: 2d|3d (default 3d)
- `phys shapecast [--dimension X] [--shape X] [--max-distance X]` - sweep a shape; size/origin/direction via key=value
  - `dimension`: 2d|3d (default 3d)
- `phys simulate-step [--dimension X] [--steps X] [--step-size X]` - advance the simulation by steps
  - `dimension`: 2d|3d (default 3d)
- `phys validate [--target X] [--dimension X]` - physics setup problems
  - `dimension`: 2d|3d (default 3d)

## `pkg`

- `pkg add-package <package>` - install a package
  - `package`: package id, e.g. com.unity.cinemachine or a git/file URL
- `pkg add-registry <name> <url> [--scopes X]` - add a scoped registry
- `pkg embed-package <package>` - copy a package into Assets/
  - `package`: package id, e.g. com.unity.cinemachine or a git/file URL
- `pkg get-package-info <package>` - package details and versions
  - `package`: package id, e.g. com.unity.cinemachine or a git/file URL
- `pkg list-packages` - installed packages
- `pkg list-registries` - scoped registries
- `pkg remove-package <package> [--force]` - remove a package
  - `package`: package id, e.g. com.unity.cinemachine or a git/file URL
- `pkg remove-registry [--name X] [--url X]` - remove a scoped registry
- `pkg resolve-packages` - resolve the package manifest
- `pkg search-packages <query>` - search the registries
- `pkg status [--job-id X]` - job state
  - `job-id`: job id from a pending add or remove

## `prefab`

- `prefab apply <path>` - write the instance's overrides into the prefab asset
  - `path`: hierarchy path of an object inside a scene prefab instance, e.g. /Level/Door
- `prefab close [--save]` - close the prefab stage (without --save, unsaved changes are dropped)
- `prefab create <target> <path> [--overwrite] [--unlink] [--inactive]` - save a scene GameObject as a prefab
  - `target`: scene GameObject name or path
  - `inactive`: search inactive objects for the target
- `prefab hierarchy <path>` - objects inside a prefab
  - `path`: Assets/....prefab
- `prefab info <path>` - prefab asset info
  - `path`: Assets/....prefab
- `prefab open <path>` - open the prefab stage
  - `path`: Assets/....prefab
- `prefab overrides <path>` - what the scene instance changes from its prefab
  - `path`: hierarchy path of an object inside a scene prefab instance, e.g. /Level/Door
- `prefab revert <path>` - drop the instance's overrides
  - `path`: hierarchy path of an object inside a scene prefab instance, e.g. /Level/Door
- `prefab save` - save the open prefab stage
- `prefab stage` - the open prefab stage, if any

## `prof`

- `prof frame-debugger-disable` - disable the frame debugger
- `prof frame-debugger-enable` - enable the frame debugger
- `prof frame-debugger-get-events [--page-size X] [--cursor X]` - draw events of the last frame
- `prof get-counters <category> [--counters X]` - counter values for a category
  - `category`: Rendering|Memory|Scripts|...
  - `counters`: counter names
- `prof get-frame-timing` - frame CPU and GPU times
- `prof get-object-memory <object>` - memory used by one object
  - `object`: GameObject or asset path
- `prof memory-compare-snapshots <a> <b>` - difference between two snapshots
- `prof memory-list-snapshots [--search-path X]` - memory snapshots on disk
- `prof memory-take-snapshot [--path X]` - take a memory snapshot
  - `path`: .snap path
- `prof profiler-set-areas` - enabled areas; areas=[...] via key=value
- `prof profiler-start [--log-file X] [--callstacks]` - start profiling
- `prof profiler-status` - session state
- `prof profiler-stop` - stop profiling

## `rec`

- `rec start` - record the player's real taps as a ucli script
- `rec stop [--output X]` - stop recording; print the script (or save it with -o FILE)
  - `output`: write the script to this file

## `reflect`

- `reflect get-member <class> <member>` - one member of a type
- `reflect get-type <class>` - type summary
  - `class`: type name, e.g. UnityEngine.Transform
- `reflect search <query> [--scope X]` - find types by name
  - `scope`: unity|packages|project|all

## `refresh`

- `refresh [--wait] [--mode X] [--scope X] [--compile X]` - refresh assets; --wait blocks until compiled
  - `wait`: wait for compile + reload, then print `compiled ok` or the errors (exit 6)
  - `mode`: if_dirty|force
  - `scope`: all|assets|scripts
  - `compile`: none|request

## `refs`

- `refs <target> [--in X]` - files that reference an asset's guid; no Editor needed (rg when installed)
  - `target`: asset path (e.g. Assets/Foo.prefab) or 32-digit guid
  - `in`: only files matching these globs (default: scenes, prefabs, assets, ...)

## `replay`

- `replay <file> [--stop-on-error]` - run a script's lines in order; prints `[n] ok|fail <first line>`; all lines are parsed first
  - `file`: script file of ucli lines
  - `stop-on-error`: stop at the first failing line

## `run`

- `run` - batch-mode Unity: run -- <unity args>; refuses while the Editor holds the project

## `scene`

- `scene active` - active scene name/path
- `scene build` - scenes in the build settings
- `scene create <name> [--path X]` - create a new scene
  - `path`: folder under Assets/
- `scene list` - loaded scenes
- `scene load [path] [--name X] [--build-index X] [--additive X]` - open a scene
  - `path`: Assets/... scene path
- `scene save [--path X]` - save the active scene
- `scene tree [--depth X] [--root X]` - indented hierarchy: name [Comp1,Comp2] (inactive)
  - `depth`: levels to show (default 2)
  - `root`: start at this GameObject path, e.g. Canvas/Panel

## `script`

- `script create <name> [--path X] [--contents X] [--script-type X] [--namespace X]` - create a script
  - `name`: script name without .cs
  - `path`: folder under Assets/
  - `script-type`: MonoBehaviour|ScriptableObject|...
- `script delete <name> [--path X]` - delete a script
  - `name`: script name without .cs
  - `path`: folder under Assets/
- `script read <name> [--path X]` - script source
  - `name`: script name without .cs
  - `path`: folder under Assets/
- `script sha <name> [--path X]` - script content hash
  - `name`: script name without .cs
  - `path`: folder under Assets/
- `script validate <name> [--path X] [--level X]` - check a script for errors
  - `name`: script name without .cs
  - `path`: folder under Assets/
  - `level`: basic|standard|comprehensive|strict

## `set`

- `set <expr> <value>` - assign a value; prints what it reads back
  - `expr`: UcliPath, e.g. G:/Canvas/Btn:Button.interactable or S:SomeType.field
  - `value`: JSON literal, (x,y,z), enum name, or G:/S:/A: reference

## `shader`

- `shader create <name> [--path X]` - create a shader file; contents=... via key=value
  - `name`: shader name
  - `path`: folder under Assets/
- `shader delete <name> [--path X]` - delete a shader file
  - `name`: shader name
  - `path`: folder under Assets/
- `shader read <name> [--path X]` - read a shader file
  - `name`: shader name
  - `path`: folder under Assets/
- `shader update <name> [--path X]` - overwrite a shader file; contents=... via key=value
  - `name`: shader name
  - `path`: folder under Assets/

## `shot`

- `shot [--max-w X] [--q X] [--under X]` - screenshot of the game as a JPG in the temp folder; prints `path WxH bytes`
  - `max-w`: downscale to this width in px (default 540)
  - `q`: JPG quality 1-100 (default 70)
  - `under`: crop to this GameObject's screen rect

## `snap`

- `snap [name]` - store the current `ui` text (and the `here` line) for `diff`
  - `name`: default: last

## `snip`

- `snip ls` - list snippets with their scope
- `snip rm <name>` - delete a snippet (the project copy first)
- `snip run <name>` - run a snippet through exec: snip run NAME k=v ... fills {{k}}
- `snip save <name> [--code X] [--file X] [--user]` - save a snippet; project snippets shadow user ones
  - `code`: the C# body
  - `file`: read the body from a file
  - `user`: save to ~/.ucli/snippets instead of the project

## `so`

- `so create <type> <folder> <name> [--overwrite]` - create a ScriptableObject asset; patches=[...] via key=value
  - `type`: ScriptableObject class name
  - `folder`: Assets/... folder
- `so modify <target> [--dry-run]` - apply serialized property patches; patches=[{...}] via key=value
  - `target`: asset path

## `status`

- `status` - Editor state in one line: ready <version> port=N play=yes|no compiling=yes|no

## `tag`

- `tag add <name>` - add a tag
- `tag list` - project tags
- `tag remove <name>` - remove a tag

## `test`

- `test clear` - end a test job that can no longer finish (its run was killed) so `test run` works again
- `test job <id>` - resume following a test job
  - `id`: job id from a timed-out `test run`
- `test list [--mode X] [--filter X] [--page-size X] [--cursor X]` - available tests
  - `mode`: EditMode|PlayMode
- `test run [--mode X] [--group X] [--filter X] [--category X] [--assembly X]` - run tests; prints `G: P pass / F fail / S skip (t s)` + failures; exit 5 on failures. --filter: a full name (has a `.`) is exact, a bare class or method name is a regex on names
  - `mode`: EditMode|PlayMode (default EditMode)
  - `group`: regex of test full names, e.g. StarPass
  - `filter`: test full names (with a `.`, exact) or a bare class/method name (regex on names)

## `tex`

- `tex apply-gradient <path> [--width X] [--height X] [--gradient-type X] [--gradient-angle X]` - paint a gradient onto a texture
  - `path`: Assets/... texture path
- `tex apply-noise <path> [--width X] [--height X] [--noise-scale X] [--octaves X]` - paint noise onto a texture
  - `path`: Assets/... texture path
- `tex apply-pattern <path> [--width X] [--height X] [--pattern X]` - paint a pattern onto a texture
  - `path`: Assets/... texture path
  - `pattern`: checkerboard|stripes|stripes_v|stripes_h|stripes_diag|dots|grid|brick
- `tex create <path> [--width X] [--height X] [--pattern X] [--fill-color X]` - create a texture; palette=[...] via key=value
  - `path`: Assets/... texture path
  - `pattern`: checkerboard|stripes|stripes_v|stripes_h|stripes_diag|dots|grid|brick
- `tex create-sprite <path> [--width X] [--height X] [--pattern X] [--fill-color X]` - create a sprite texture
  - `path`: Assets/... texture path
  - `pattern`: checkerboard|stripes|stripes_v|stripes_h|stripes_diag|dots|grid|brick
- `tex delete <path>` - delete a texture
  - `path`: Assets/... texture path
- `tex modify <path>` - edit pixels; setPixels=[...] via key=value
  - `path`: Assets/... texture path
- `tex set-import-settings <path> [--as-sprite]` - texture import settings; import_settings.textureType=... via key=value
  - `path`: Assets/... texture path

## `ui`

- `ui [--all] [--text] [--under X]` - the visible UI, topmost canvas first: #id [b]utton/[t]ext name "label" (x,y) [off]
  - `all`: also list elements blocked at their centre (flagged `blocked by X`)
  - `text`: text elements only
  - `under`: only elements under this GameObject path

## `uitk`

- `uitk attach-ui-document <target> <source> [--panel-settings X] [--sort-order X]` - attach a UIDocument to a GameObject
  - `target`: GameObject name, path or instance id
  - `source`: UXML path
- `uitk create <path>` - create a UXML/USS file; contents=... via key=value
  - `path`: Assets/... UI asset path
- `uitk create-panel-settings <path> [--scale-mode X] [--reference-resolution X]` - create PanelSettings; settings={...} via key=value
  - `path`: Assets/... UI asset path
- `uitk delete <path>` - delete a UI asset
  - `path`: Assets/... UI asset path
- `uitk detach-ui-document <target>` - remove the UIDocument
  - `target`: GameObject name, path or instance id
- `uitk get-visual-tree <target> [--max-depth X]` - visual element tree of a UIDocument
  - `target`: GameObject name, path or instance id
- `uitk link-stylesheet <path> <stylesheet>` - link a stylesheet to a UXML file
  - `path`: Assets/... UI asset path
  - `stylesheet`: USS path
- `uitk list [--path X] [--filter-type X] [--page-size X] [--page-number X]` - UI assets
  - `path`: folder scope
- `uitk modify-visual-element <target> [--element-name X] [--text X] [--tooltip X] [--add-classes X] [--remove-classes X] [--enabled X] [--visible X]` - change a visual element; style={...} via key=value
  - `target`: GameObject name, path or instance id
- `uitk read <path>` - read a UXML/USS file
  - `path`: Assets/... UI asset path
- `uitk render-ui [--target X] [--path X] [--width X] [--height X] [--include-image]` - render a UI to an image
- `uitk update <path>` - overwrite a UXML/USS file; contents=... via key=value
  - `path`: Assets/... UI asset path
- `uitk update-panel-settings <path>` - update PanelSettings; settings={...} via key=value
  - `path`: Assets/... UI asset path

## `vfx`

- `vfx line-add-position <target> [--by X]` - position=[...] via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx line-clear <target> [--by X]` - remove all positions
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx line-create-arc` - create an arc; center=[...] radius=... via key=value
- `vfx line-create-bezier` - create a bezier; start=[...] end=[...] via key=value
- `vfx line-create-circle` - create a circle; center=[...] radius=... via key=value
- `vfx line-create-line` - create a line; start=[...] end=[...] via key=value
- `vfx line-get-info <target> [--by X]` - line positions and widths
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx line-set-color <target> [--by X]` - startColor/endColor via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx line-set-material <target> [--by X] [--material X]` - line material
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx line-set-position <target> [--by X] [--index X]` - position=[...] via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx line-set-positions <target> [--by X]` - positions=[...] via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx line-set-properties <target> [--by X]` - several line fields via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx line-set-width <target> [--by X]` - startWidth/endWidth via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx particle-add-burst <target> [--by X] [--time X] [--count X]` - add an emission burst
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx particle-clear <target> [--by X] [--with-children]` - clear the particle system
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `with-children`: also affect child particle systems
- `vfx particle-clear-bursts <target> [--by X]` - remove all bursts
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx particle-create [--target X] [--by X]` - create a ParticleSystem; extras set fields
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx particle-enable-module <target> [--by X] <module> [--enabled X]` - turn one module on or off
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx particle-get-info <target> [--by X]` - modules and main settings
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx particle-pause <target> [--by X] [--with-children]` - pause the particle system
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `with-children`: also affect child particle systems
- `vfx particle-play <target> [--by X] [--with-children]` - play the particle system
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `with-children`: also affect child particle systems
- `vfx particle-restart <target> [--by X] [--with-children]` - restart the particle system
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `with-children`: also affect child particle systems
- `vfx particle-set-color-over-lifetime <target> [--by X]` - color module via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx particle-set-emission <target> [--by X]` - emission; rateOverTime=... via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx particle-set-main <target> [--by X]` - main module; duration=... via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx particle-set-noise <target> [--by X]` - noise module via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx particle-set-renderer <target> [--by X]` - renderer module via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx particle-set-shape <target> [--by X]` - shape module via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx particle-set-size-over-lifetime <target> [--by X]` - size module via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx particle-set-velocity-over-lifetime <target> [--by X]` - velocity module via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx particle-stop <target> [--by X] [--with-children]` - stop the particle system
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `with-children`: also affect child particle systems
- `vfx trail-clear <target> [--by X]` - clear the trail
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx trail-emit <target> [--by X]` - emit trail points via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx trail-get-info <target> [--by X]` - trail time and widths
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx trail-set-color <target> [--by X]` - startColor/endColor via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx trail-set-material <target> [--by X] [--material X]` - trail material
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx trail-set-properties <target> [--by X]` - several trail fields via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx trail-set-time <target> [--by X] <time>` - trail lifetime
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx trail-set-width <target> [--by X]` - startWidth/endWidth via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx vfx-assign-asset <target> [--by X] <path>` - assign a VFX Graph asset to a VisualEffect
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx vfx-create-asset <name> [--folder X] [--template X] [--overwrite]` - create a VFX Graph asset
- `vfx vfx-get-info <target> [--by X]` - exposed parameters and state
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx vfx-list-assets [--folder X] [--search X]` - VFX Graph assets
- `vfx vfx-list-templates` - VFX Graph templates
- `vfx vfx-pause <target> [--by X]` - pause the VisualEffect
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx vfx-play <target> [--by X]` - play the VisualEffect
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx vfx-reinit <target> [--by X]` - reinit the VisualEffect
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx vfx-send-event <target> [--by X] [--event X]` - send a VFX event; position/velocity via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx vfx-set-bool <target> [--by X] <parameter> <value>` - set an exposed bool parameter
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `parameter`: exposed VFX Graph parameter name
- `vfx vfx-set-color <target> [--by X] <parameter>` - set an exposed color; value=[r,g,b,a]
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `parameter`: exposed VFX Graph parameter name
- `vfx vfx-set-curve <target> [--by X] <parameter>` - set an exposed animation curve
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `parameter`: exposed VFX Graph parameter name
- `vfx vfx-set-float <target> [--by X] <parameter> <value>` - set an exposed float parameter
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `parameter`: exposed VFX Graph parameter name
- `vfx vfx-set-gradient <target> [--by X] <parameter>` - set an exposed gradient
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `parameter`: exposed VFX Graph parameter name
- `vfx vfx-set-int <target> [--by X] <parameter> <value>` - set an exposed int parameter
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `parameter`: exposed VFX Graph parameter name
- `vfx vfx-set-mesh <target> [--by X] <parameter> [--mesh-path X]` - set an exposed mesh
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `parameter`: exposed VFX Graph parameter name
- `vfx vfx-set-playback-speed <target> [--by X] <speed>` - playback speed
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx vfx-set-seed <target> [--by X] <seed>` - random seed
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
- `vfx vfx-set-texture <target> [--by X] <parameter> [--texture-path X]` - set an exposed texture
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `parameter`: exposed VFX Graph parameter name
- `vfx vfx-set-vector2 <target> [--by X] <parameter>` - set an exposed Vector2; value=[...] via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `parameter`: exposed VFX Graph parameter name
- `vfx vfx-set-vector3 <target> [--by X] <parameter>` - set an exposed Vector3; value=[...] via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `parameter`: exposed VFX Graph parameter name
- `vfx vfx-set-vector4 <target> [--by X] <parameter>` - set an exposed Vector4; value=[...] via key=value
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag
  - `parameter`: exposed VFX Graph parameter name
- `vfx vfx-stop <target> [--by X]` - stop the VisualEffect
  - `target`: GameObject name, path or instance id
  - `by`: by_name|by_path|by_id|by_tag

## `wait-ui`

- `wait-ui <target> [--gone]` - block until a UI element is visible and unblocked (--gone: absent); --timeout S bounds it; exit 4 on timeout
  - `target`: #id from `ui`, "label", name, or /path suffix
  - `gone`: wait until it is no longer visible

## `x`

- `x` - run a project alias: x <name> [args...]; x alone lists the aliases
<!-- ucli-help:end -->
