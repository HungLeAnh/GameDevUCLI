# GameDevUCLI

Unity CLI tool, created with Claude and CLI-Anything.

`ucli` drives the Unity Editor, the running game and project files from the shell, with compact one-fact-per-line
output (`--json` for raw data). It talks to the Editor through its own bridge in the `com.gamedev.ucli` package: no
MCP server or other Unity package is needed.

## Quick start

1. Install the CLI (Python 3.11+):

   ```
   git clone git@github.com:HungLeAnh/GameDevUCLI.git
   cd GameDevUCLI/ucli
   pip install -e .
   ```

2. Add the package to your Unity project's `Packages/manifest.json`:

   ```json
   "com.gamedev.ucli": "git@github.com:HungLeAnh/GameDevUCLI.git?path=/ucli/unity#Dev"
   ```

3. Open the project in Unity (2022.3 or 6000.x), then from the project folder:

   ```
   ucli doctor                 # checks the project, the Editor and the bridge
   ucli status                 # ready <version> port=6500 play=no compiling=no
   ucli scene tree --depth 2
   ucli help                   # every command group
   ```

4. Optional, for Claude Code: `ucli install-skill`.

Full guide, usage examples and the command reference: [ucli/README.md](ucli/README.md).
