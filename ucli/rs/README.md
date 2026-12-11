# ucli-rs

The Rust build of `ucli`, a port of the Python CLI (`../ucli/`) that aims for identical behaviour. The goal is
startup time. A Python `ucli status` takes about 130 ms, mostly interpreter start. `ucli-rs status` takes about
16 ms, and `ucli-rs help` about 9 ms.

It has no crate dependencies. `src/json.rs` reimplements Python's `json.loads`/`json.dumps`, `str()`/`repr()` and
float formatting. Output therefore matches byte for byte, including error messages.

## Build

```sh
cd rs
cargo build --release          # target/release/ucli-rs(.exe)
cargo test --release           # unit tests of the JSON / argparse / SHA-1 pieces
```

The command table is `registry.json`, embedded at compile time. It is exported from the Python registry, so a
change to any spec needs a re-export and a rebuild:

```sh
python tools/export_registry.py   # tests/test_export_registry.py fails while it is stale
```

## Parity suite

The Python test suite runs against the binary when `UCLI_BIN` is set. Every `ucli.cli.main(argv)` call then
runs the binary as a subprocess (see `external_binary` in `tests/conftest.py`):

```sh
UCLI_BIN=$PWD/rs/target/release/ucli-rs.exe python -m pytest -q tests
```

The harness (`tests/rs_harness.py`) keeps the Python tests as the spec. It sets these variables for the binary;
they are test hooks only and are never set in normal use:

| Variable | What it carries |
|---|---|
| `UCLI_RS_POLL_INTERVAL`, `UCLI_RS_NOT_RUNNING_GRACE`, `UCLI_RS_RELOAD_STALE_AFTER`, `UCLI_RS_REPLY_MARGIN`, `UCLI_RS_CONNECT_TIMEOUT` | the bridge timings the fixtures patch |
| `UCLI_RS_JOB_POLL_SECONDS`, `UCLI_RS_FOLLOW_POLL_SECONDS`, `UCLI_RS_CLOSE_POLL_SECONDS` | the `test run`, `elog --follow` and `close` poll intervals |
| `UCLI_RS_DEVICE_LOCAL_PORT` | `agent.DEVICE_LOCAL_PORT` (the local end of `adb forward`) |
| `UCLI_RS_TEST_HUB_DIR` | `editors.DEFAULT_HUB_EDITOR_DIR` |
| `UCLI_RS_TEST_CALLBACK`, `UCLI_RS_TEST_PATCHED` | the address of the harness's callback server, and the functions to send through it |
| `TMPDIR` | a patched `tempfile.tempdir` |

Several tests replace a module-level Python function with a fake: FakeAdb for `adb.run`, a Recorder for
`editors.run_unity` and `start_detached`, lambdas for `files.find_rg`/`run_rg`, `editors.installed_editors`,
`adb.devices`/`find_adb` and `shutil.which`. For exactly those functions the binary calls the test's own fake through
the harness's callback server. The fakes still record every call, so the assertions stay as written.
Everything else, including real process starts, runs as in normal use.

## What is ported

- Global flags: `--json`, `-q/--quiet`, `--verbose`, `--max-chars`, `--limit`, `--port`, `--timeout`, `--fields`,
  `--project`, `-d/--device [serial]`, plus `UCLI_PROJECT` and `UCLI_TARGET`. The `--help`/`-h` rewrite is ported
  too.
- Per-command parsing, emulating Python 3.12 argparse `parse_known_args` for the actions the registry builds:
  - positionals, options, flags and short options;
  - `--opt=value` and `-fVALUE`;
  - the `--` handling and `key=value` extras with dotted nesting;
  - the arg types int, float, bool, csv, json and kv (`--set`);
  - argparse's error texts, with exit code 2.
- Project root discovery, the project hash and the discovery file (dead-Editor cleanup and the disabled marker).
- The wire framing, the token handshake and timeouts.
- The bridge client's whole reload and dropped-connection retry policy. A `pending` reply is followed by polling it.
- Every plain bridge command: all 353 native specs plus `call`, or raw `--json`.
- `status`, `help`, `help <group>` and `help --markdown`.
- The Editor-side handlers (`src/handlers.rs`):
  - `scene tree`, `go find`;
  - `go match` and `comp ensure`, whose C# bodies come from `registry.json` (`templates`), exported from
    `ucli/scenebulk.py`;
  - `console` (all four, and `--new` with its per-project cursor in `UCLI_HOME`);
  - `refresh` (`--wait` included), `test run`, `test job`;
  - `exec` (`-f FILE` and the `L<n>: msg` compile-error lines), `missing`.
- The formatters `auto`, `item_list`, `editor_state`, `tree`, `go_list`, `console`, `compile_errors` and
  `test_summary`.
- A handler or formatter given a reply of an unexpected shape fails the way Python's would, for example
  `error: AttributeError: 'list' object has no attribute 'get'` with exit 1.
- Scripts and meta commands (`src/commands.rs`):
  - `batch`: line splitting and quoting, every line parsed first, plain bridge lines sent as `bridge.batch` runs of
    up to 25, dual specs settled with one route probe;
  - `replay`, `x` (aliases from `.ucli/config.toml`);
  - `config init`, whose example text comes from `registry.json`;
  - `install-skill`, which copies `skill/SKILL.md` from the checkout this binary was built from.
- The in-game agent (`src/agent.rs`): its port file, token and 1 MB limit, plus route resolution (the agent while
  it answers a ping, else the bridge). Commands using it:
  - `get`/`set`/`dump`/`find`/`invoke` (`A:` stays on the bridge);
  - `ui`, `click` (an ambiguous target lists the candidates), `wait-ui`, `here`, `shot`, `rec start`/`stop`;
  - `snap`/`diff`;
  - `snip` save/ls/run/rm (`{{name}}` placeholders, project snippets shadowing user ones).
- Ports of the Python library code these rely on:
  - `tomllib` (`src/toml.rs`): a broken config warns with Python's exact message and position;
  - `difflib.ndiff` (`src/difflib.rs`): `diff` lists `+`/`-` lines in the same order;
  - strict `base64`, `tempfile.gettempdir()`, text-mode file writes (CRLF on Windows).
- The offline group and `doctor` (`src/offline.rs`):
  - `refs`: `rg` when it is on PATH, else the byte scan that skips hidden and `~` folders;
  - `loc`: the I2 source reader;
  - `elog`: tail, `--errors`, `--new` with its byte cursor, `--follow`;
  - `editors` (the Hub folder plus `secondaryInstallPath.json`), `open` (detached), `close`;
  - `run` / `btest` / `bbuild`: batch-mode Unity with the lockfile check; `btest` reads NUnit XML (`src/xml.rs`);
  - `doctor`.
- adb, the `dev` group and the device target `-d` (`src/adb.rs`):
  - adb lookup in Python's order: PATH via `shutil.which` rules, then `ANDROID_HOME` / `ANDROID_SDK_ROOT`, then the
    Editor's Android module;
  - device selection, `adb forward`, the agent token from `run-as` or logcat;
  - `logcat` with its cursor, `shell` (`shlex.split` rules).
- `loc /regex/` and `dev log --grep` use `src/regex.rs`, a backtracking engine for Python `re` syntax with
  `re.error`'s messages.

Every command in the registry is ported.

## Known differences

- `NaN` and `Infinity` floats in a bridge reply are formatted as `nan`/`inf`. Python raises in `fmt_number` for them.
- `str.isprintable` (used by `repr`) is approximated for non-ASCII characters.
- Python's `int()`/`float()` accept non-ASCII digits; ucli-rs does not.
- `src/regex.rs` covers the `re` syntax people type: classes, groups, alternation, greedy, lazy and possessive
  quantifiers, lookarounds, backreferences, and the `(?imsx)` flags at the start. It does not cover scoped flags
  `(?i:...)` with `-`, conditionals, or `\N{...}`.
- `btest` parses NUnit XML with a small reader: entities, CDATA, comments. Its error texts follow expat's for the
  common cases only.
