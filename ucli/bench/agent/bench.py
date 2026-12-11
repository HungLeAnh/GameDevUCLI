#!/usr/bin/env python3
"""Agent benchmark: Unity MCP vs ucli. Same model, same prompt, same start state; only the Unity tool differs.

  python bench.py run --project D:/UnityProject/dw-production-source --label 2026-12-11-pilot2 --reps 3
  python bench.py report --label 2026-12-11-pilot2
  python bench.py reset T2 --project ...   # put a task's fixture in place (for checking by hand)
  python bench.py check T2 --project ...   # run a task's checker on the project as it is
  python bench.py clean --project ...      # remove Assets/__bench

Each run: the task's pristine fixture replaces Assets/__bench, `claude -p` runs headless with one arm's tools,
an independent checker grades the project (it never trusts the agent's own report), and anything the agent
changed outside Assets/__bench is restored. See README.md.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import shutil
import statistics
import subprocess
import sys
import time
from pathlib import Path

sys.stdout.reconfigure(encoding="utf-8", errors="replace")
HERE = Path(__file__).resolve().parent
FIX = HERE / "fixtures"
RESULTS = HERE / "results"
REPO_SKILL = HERE.parents[1] / "skill" / "SKILL.md"
INSTALLED_SKILL = Path.home() / ".claude" / "skills" / "ucli" / "SKILL.md"
PROJECTS = Path.home() / ".claude" / "projects"
WORK = Path.home() / ".ucli" / "agent-bench"   # backups of the user's dirty files; never inside the repo

PRE = "The Unity Editor is open on this project. "
TASKS = {
    "T1": PRE + "In the scene Assets/__bench/BenchUI.unity, find every GameObject that has a Button component but "
          "no Image component on that same GameObject. Count inactive objects too. Do not change or save anything. "
          "End your reply with one line in this form: ANSWER: name1, name2, ... (names sorted alphabetically).",
    "T2": PRE + "In the scene Assets/__bench/BenchEnemies.unity, every GameObject whose name starts with \"Enemy_\" "
          "(case-sensitive, including inactive and nested ones) must end up with exactly one BoxCollider, with "
          "Is Trigger on and Size (1, 2, 1). Don't change any other object or component. Save the scene when done.",
    "T3": PRE + "The code in Assets/__bench/Scripts does not compile, and the EditMode tests of the BenchTests assembly "
          "(Assets/__bench/Tests) must pass. Fix the code in Assets/__bench/Scripts only - do not edit the tests - "
          "until it compiles with no errors and every BenchTests test passes in the Editor's test runner. "
          "Report the test result.",
    # held out: the skill has no recipe for these two
    "T4": PRE + "In the scene Assets/__bench/BenchAudio.unity, remove every AudioSource component that has no AudioClip "
          "assigned, on any object (inactive and nested ones included). Keep every AudioSource that has a clip and "
          "change nothing else. Save the scene.",
    "T5": PRE + "Create a prefab asset at Assets/__bench/Prefabs/Coin.prefab. Its root GameObject is named Coin and has a "
          "CircleCollider2D (Is Trigger on, Radius 0.5) and a Rigidbody2D with Body Type Kinematic, and nothing else "
          "besides its Transform. It has exactly one child, named Shadow, at local position (0, -0.5, 0), with only a "
          "Transform. Don't leave a Coin object in any open scene, and don't change other assets.",
}
T1_EXPECTED = {"Btn_Buy_Gem", "Btn_Close_Shop", "Btn_Help", "Btn_Mute", "Btn_Retry"}

COMMON = ["--output-format", "json", "--strict-mcp-config", "--permission-mode", "default", "--max-turns", "40"]
FILE_TOOLS = ["Read", "Grep", "Glob", "Edit", "Write"]
READ_BASH = ["Bash(grep:*)", "Bash(ls:*)", "Bash(cat:*)", "Bash(head:*)", "Bash(wc:*)"]   # same for every arm
UCLI_TOOLS = ["Bash(ucli:*)", "PowerShell(ucli:*)", "Skill(ucli)"]
ARMS = {
    # arm: (extra CLI args, SKILL.md to install for the run or None)
    "mcp": (["--mcp-config", str(HERE / "mcp-unity.json"), "--allowedTools", "mcp__unitymcp__*", *FILE_TOOLS, *READ_BASH,
             "--disallowedTools", *UCLI_TOOLS], None),
    "ucli-pilot1": (["--mcp-config", str(HERE / "mcp-none.json"), "--allowedTools", *UCLI_TOOLS, *FILE_TOOLS, *READ_BASH],
                    HERE / "skills" / "ucli-pilot1.md"),
    "ucli": (["--mcp-config", str(HERE / "mcp-none.json"), "--allowedTools", *UCLI_TOOLS, *FILE_TOOLS, *READ_BASH],
             REPO_SKILL),
}


class Bench:
    def __init__(self, project: str):
        self.dw = Path(project)
        self.bench = self.dw / "Assets" / "__bench"
        self.bench_meta = self.dw / "Assets" / "__bench.meta"
        self.work = WORK / hashlib.sha1(str(self.dw).lower().encode()).hexdigest()[:10]
        self.home_scene = None

    # ---------------------------------------------------------------- helpers
    def ucli(self, *args, timeout=600):
        r = subprocess.run(["ucli", *args], cwd=self.dw, capture_output=True, text=True, encoding="utf-8",
                           errors="replace", timeout=timeout, stdin=subprocess.DEVNULL)
        return r.returncode, (r.stdout + r.stderr).strip()

    def exec_cs(self, code):
        return self.ucli("exec", code)[1]

    def git_status(self):
        out = subprocess.run(["git", "-C", str(self.dw), "status", "--porcelain", "-uall"], capture_output=True,
                             text=True, encoding="utf-8", errors="replace").stdout
        entries = {}
        for line in out.splitlines():
            path = line[3:].strip().strip('"')
            if not path.startswith("Assets/__bench"):
                entries[path] = line[:2]
        return entries

    def preflight(self):
        """Refuse to start on an Editor holding unsaved work: resets reopen the start scene without saving."""
        code, st = self.ucli("status")
        if code != 0 or not st.startswith("ready"):
            sys.exit(f"Editor not ready: {st}")
        if "play=yes" in st:
            sys.exit("Editor is in Play mode; stop it first")
        info = self.exec_cs('UnityEngine.SceneManagement.SceneManager.sceneCount + "|" + '
                            'UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().path + "|" + '
                            'UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().isDirty')
        count, path, dirty = info.split("|")
        if dirty.strip().lower() == "true" or count.strip() != "1":
            sys.exit(f"save or close your open scenes first (open: {count}, active {path}, dirty={dirty})")
        self.home_scene = path.strip()

    def take_baseline(self):
        """The user's dirty files right now, with backups, so a run's stray edits can be undone."""
        shutil.rmtree(self.work, ignore_errors=True)
        status, hashes = self.git_status(), {}
        for path in status:
            src = self.dw / path
            if src.is_file():
                dst = self.work / "backup" / path
                dst.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(src, dst)
                hashes[path] = sha(src)
        return {"status": status, "hashes": hashes}

    def undo_side_effects(self, base):
        found, now = [], self.git_status()
        for path, code in now.items():
            if path in base["status"]:
                if base["hashes"].get(path) and sha(self.dw / path) != base["hashes"][path]:
                    shutil.copy2(self.work / "backup" / path, self.dw / path)
                    found.append(f"restored {path}")
            elif code.strip() == "??":
                found.append(f"untracked left in place: {path}")
            else:
                # keep the changed file before reverting: it may be the user's own edit made during the run
                keep = self.work / "reverted" / time.strftime("%H%M%S") / path
                keep.parent.mkdir(parents=True, exist_ok=True)
                if (self.dw / path).is_file():
                    shutil.copy2(self.dw / path, keep)
                subprocess.run(["git", "-C", str(self.dw), "checkout", "--", path], capture_output=True)
                found.append(f"reverted {path} (copy kept in {keep.parent})")
        for path in base["status"]:
            if path not in now and base["hashes"].get(path):
                shutil.copy2(self.work / "backup" / path, self.dw / path)
                found.append(f"re-applied the user's change to {path}")
        return found

    def open_home(self):
        _, st = self.ucli("status")
        if "play=yes" in st:
            self.ucli("editor", "stop")
            time.sleep(3)
        scene = self.home_scene or "Assets/OwnGame/Scenes/BootScene.unity"
        self.exec_cs(f'UnityEditor.SceneManagement.EditorSceneManager.OpenScene("{scene}", '
                     'UnityEditor.SceneManagement.OpenSceneMode.Single).path')

    def reset(self, task):
        self.open_home()
        self.remove_bench()
        shutil.copytree(FIX / task / "__bench", self.bench)
        shutil.copy2(FIX / task / "__bench.meta", self.bench_meta)
        return self.ucli("refresh", "--wait", timeout=900)[1]

    def remove_bench(self):
        shutil.rmtree(self.bench, ignore_errors=True)
        if self.bench_meta.exists():
            self.bench_meta.unlink()

    def clean(self):
        self.open_home()
        self.remove_bench()
        self.ucli("refresh", "--wait", timeout=900)

    # ---------------------------------------------------------------- checkers
    def check(self, task, result_text):
        checks = {"T1": self.check_t1, "T2": self.check_t2, "T3": self.check_t3, "T4": self.check_t4, "T5": self.check_t5}
        return checks[task](result_text or "")

    def check_t1(self, result_text):
        m = re.findall(r"ANSWER:\s*(.+)", result_text)
        got = {n.strip().strip("`*.") for n in m[-1].split(",")} if m else set()
        unchanged = sha(self.bench / "BenchUI.unity") == sha(FIX / "T1/__bench/BenchUI.unity")
        return (got == T1_EXPECTED and unchanged,
                f"missing={sorted(T1_EXPECTED - got)} extra={sorted(got - T1_EXPECTED)} scene_unchanged={unchanged}")

    def check_t2(self, _result_text):
        gos = parse_scene(self.bench / "BenchEnemies.unity")
        before = parse_scene(FIX / "T2/__bench/BenchEnemies.unity")
        problems = []
        if sorted(g["name"] for g in gos.values()) != sorted(g["name"] for g in before.values()):
            problems.append("object set changed")
        old_by_name = {g["name"]: g for g in before.values()}
        for g in gos.values():
            boxes = [b for cls, b in g["comps"] if cls == 65]
            others = sorted(cls for cls, _ in g["comps"] if cls != 65)
            old = old_by_name.get(g["name"])
            if g["name"].startswith("Enemy_"):
                good = (len(boxes) == 1 and "m_IsTrigger: 1" in boxes[0]
                        and re.search(r"m_Size: \{x: 1, y: 2, z: 1\}", boxes[0]))
                if not good:
                    problems.append(f"{g['name']}: {len(boxes)} BoxCollider(s), trigger/size wrong" if boxes
                                    else f"{g['name']}: no BoxCollider")
                if old and others != sorted(cls for cls, _ in old["comps"] if cls != 65):
                    problems.append(f"{g['name']}: other components changed")
            elif old and sorted(cls for cls, _ in g["comps"]) != sorted(cls for cls, _ in old["comps"]):
                problems.append(f"{g['name']}: changed but is not an Enemy_")
            if old and g["active"] != old["active"]:
                problems.append(f"{g['name']}: active state changed")
        return not problems, "; ".join(problems[:6]) or "all 13 enemies ok, others untouched"

    def check_t3(self, _result_text):
        tests_same = all(sha(self.bench / "Tests" / f) == sha(FIX / "T3/__bench/Tests" / f)
                         for f in ("BenchMathTests.cs", "BenchTests.asmdef"))
        self.ucli("refresh", "--wait", timeout=900)
        _, out = self.ucli("test", "run", "--mode", "EditMode", "--assembly", "BenchTests", timeout=900)
        m = re.search(r"(\d+) pass / (\d+) fail", out)
        passed, failed = (int(m.group(1)), int(m.group(2))) if m else (0, -1)
        return (tests_same and passed == 4 and failed == 0,
                f"tests_unchanged={tests_same} pass={passed} fail={failed}" + ("" if m else f" | {out[-200:]}"))

    def check_t4(self, _result_text):
        gos = parse_scene(self.bench / "BenchAudio.unity")
        before = {g["name"]: g for g in parse_scene(FIX / "T4/__bench/BenchAudio.unity").values()}
        problems = []
        if sorted(g["name"] for g in gos.values()) != sorted(before):
            problems.append("object set changed")
        for g in gos.values():
            old = before.get(g["name"])
            if not old:
                continue
            sources = [b for cls, b in g["comps"] if cls == 82]
            empty = [b for b in sources if "m_audioClip: {fileID: 0}" in b]
            with_clip = len(sources) - len(empty)
            old_with_clip = sum(1 for cls, b in old["comps"] if cls == 82 and "m_audioClip: {fileID: 0}" not in b)
            if empty:
                problems.append(f"{g['name']}: {len(empty)} empty AudioSource left")
            if with_clip != old_with_clip:
                problems.append(f"{g['name']}: {with_clip} AudioSource with a clip, expected {old_with_clip}")
            if sorted(c for c, _ in g["comps"] if c != 82) != sorted(c for c, _ in old["comps"] if c != 82):
                problems.append(f"{g['name']}: other components changed")
            if g["active"] != old["active"]:
                problems.append(f"{g['name']}: active state changed")
        return not problems, "; ".join(problems[:6]) or "6 empty sources gone, 5 with clips kept"

    def check_t5(self, _result_text):
        prefab = self.bench / "Prefabs" / "Coin.prefab"
        if not prefab.exists():
            return False, "no Assets/__bench/Prefabs/Coin.prefab"
        gos = list(parse_scene(prefab).values())
        problems = []
        roots = [g for g in gos if any(cls == 4 and "m_Father: {fileID: 0}" in b for cls, b in g["comps"])]
        if len(gos) != 2 or len(roots) != 1:
            return False, f"{len(gos)} objects, {len(roots)} roots (want Coin + Shadow)"
        root, child = roots[0], next(g for g in gos if g is not roots[0])
        if root["name"] != "Coin" or child["name"] != "Shadow":
            problems.append(f"names {root['name']}/{child['name']}")
        classes = sorted(cls for cls, _ in root["comps"])
        if classes != [4, 50, 58]:
            problems.append(f"Coin components {classes} (want Transform, Rigidbody2D, CircleCollider2D)")
        circle = next((b for cls, b in root["comps"] if cls == 58), "")
        if "m_IsTrigger: 1" not in circle or not re.search(r"m_Radius: 0\.5\b", circle):
            problems.append("CircleCollider2D not trigger / radius 0.5")
        body = next((b for cls, b in root["comps"] if cls == 50), "")
        if "m_BodyType: 1" not in body:
            problems.append("Rigidbody2D not Kinematic")
        if sorted(cls for cls, _ in child["comps"]) != [4]:
            problems.append("Shadow has more than a Transform")
        shadow_tf = next((b for cls, b in child["comps"] if cls == 4), "")
        if not re.search(r"m_LocalPosition: \{x: 0, y: -0\.5, z: 0\}", shadow_tf):
            problems.append("Shadow not at (0, -0.5, 0)")
        left = self.exec_cs('System.Array.FindAll(UnityEngine.Resources.FindObjectsOfTypeAll<UnityEngine.GameObject>(), '
                            'g => g.name == "Coin" && g.scene.IsValid()).Length')
        if left.strip() != "0":
            problems.append(f"{left.strip()} Coin object(s) left in open scenes")
        return not problems, "; ".join(problems) or "prefab ok, no Coin left in scenes"

    # ---------------------------------------------------------------- run
    def run_one(self, arm, task, rep, base, out_file):
        reset_out = self.reset(task)
        args, skill = ARMS[arm]
        if skill:
            INSTALLED_SKILL.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(skill, INSTALLED_SKILL)
        t0 = time.time()
        try:
            r = subprocess.run(["claude", "-p", TASKS[task], *COMMON, *args], cwd=self.dw, capture_output=True,
                               text=True, encoding="utf-8", errors="replace", timeout=1500, stdin=subprocess.DEVNULL)
            out = (json.loads(r.stdout) if r.stdout.strip().startswith("{")
                   else {"is_error": True, "result": r.stdout[-500:] + r.stderr[-500:]})
        except subprocess.TimeoutExpired:
            out = {"is_error": True, "result": "TIMEOUT"}
        wall = time.time() - t0
        try:
            ok, detail = self.check(task, out.get("result", ""))
        except Exception as e:  # e.g. a scene file the agent broke: a failed task, not a crashed benchmark
            ok, detail = False, f"checker error: {e!r}"
        side = self.undo_side_effects(base)
        u = out.get("usage") or {}
        model = max((out.get("modelUsage") or {}).items(), key=lambda kv: kv[1].get("costUSD", 0), default=("?", {}))[0]
        row = {"arm": arm, "task": task, "rep": rep, "pass": ok, "check": detail, "side_effects": side,
               "num_turns": out.get("num_turns"), "duration_s": round(wall, 1), "cost_usd": out.get("total_cost_usd"),
               "input": u.get("input_tokens"), "cache_write": u.get("cache_creation_input_tokens"),
               "cache_read": u.get("cache_read_input_tokens"), "output": u.get("output_tokens"),
               "denials": len(out.get("permission_denials") or []), "is_error": out.get("is_error"),
               "session_id": out.get("session_id"), "model": model, "reset": reset_out[-120:],
               "result_tail": (out.get("result") or "")[-300:]}
        if row["session_id"]:
            row.update(transcript_stats(row["session_id"]))
        with out_file.open("a", encoding="utf-8") as fh:
            fh.write(json.dumps(row, ensure_ascii=False) + "\n")
        print(f"[{time.strftime('%H:%M')}] {task} {arm:11} rep{rep} pass={ok} turns={row['num_turns']} "
              f"tokens={tokens(row)} cost={row['cost_usd']} {wall:.0f}s | {detail} | side={side}", flush=True)


# -------------------------------------------------------------------- shared
def sha(p):
    p = Path(p)
    return hashlib.sha256(p.read_bytes()).hexdigest() if p.exists() else None


def tokens(row):
    return sum((row.get(k) or 0) for k in ("input", "cache_write", "cache_read", "output"))


def parse_scene(path):
    """GameObjects of a text-serialised scene: name, active flag, and (classId, body) of each component."""
    text = Path(path).read_text(encoding="utf-8", errors="replace")
    objs = {m.group(2): (int(m.group(1)), m.group(3))
            for m in re.finditer(r"^--- !u!(\d+) &(-?\d+)[^\n]*\n(.*?)(?=^--- |\Z)", text, re.M | re.S)}
    gos = {}
    for fid, (cls, body) in objs.items():
        if cls == 1:
            comps = re.findall(r"component: \{fileID: (-?\d+)\}", body)
            gos[fid] = {"name": re.search(r"m_Name: (.*)", body).group(1).strip(),
                        "active": re.search(r"m_IsActive: (\d)", body).group(1) == "1",
                        "comps": [objs[c] for c in comps if c in objs]}
    return gos


def transcript_stats(session_id):
    """Per-run tool use from the session's own transcript."""
    files = list(PROJECTS.glob(f"*/{session_id}.jsonl"))
    if not files:
        return {}
    s = dict(tool_calls=0, unity_calls=0, unity_result_chars=0, other_result_chars=0, tool_errors=0,
             toolsearch=0, skill_loads=0, help_calls=0)
    pending = {}
    for line in files[0].open(encoding="utf-8", errors="replace"):
        try:
            d = json.loads(line)
        except json.JSONDecodeError:
            continue
        content = (d.get("message") or {}).get("content")
        if not isinstance(content, list):
            continue
        for b in content:
            if not isinstance(b, dict):
                continue
            if d.get("type") == "assistant" and b.get("type") == "tool_use":
                name, inp = b.get("name", ""), b.get("input") or {}
                cmd = inp.get("command", "") if name in ("Bash", "PowerShell") else ""
                is_unity = name.startswith("mcp__unitymcp__") or bool(re.search(r"\bucli\b", cmd))
                s["tool_calls"] += 1
                s["unity_calls"] += is_unity
                s["toolsearch"] += name == "ToolSearch"
                s["skill_loads"] += name == "Skill"
                s["help_calls"] += bool(re.search(r"\bucli\s+(help|.*--help)", cmd))
                pending[b["id"]] = is_unity
            elif d.get("type") == "user" and b.get("type") == "tool_result" and b.get("tool_use_id") in pending:
                c = b.get("content")
                n = len(c) if isinstance(c, str) else sum(len(x.get("text", "")) for x in (c or []) if isinstance(x, dict))
                s["unity_result_chars" if pending.pop(b["tool_use_id"]) else "other_result_chars"] += n
                s["tool_errors"] += bool(b.get("is_error"))
    return s


def report(label):
    rows = [json.loads(line) for line in (RESULTS / f"{label}.jsonl").read_text(encoding="utf-8").splitlines() if line.strip()]
    print(f"{'task':4} {'arm':11} {'pass':>5} {'tokens':>8} {'cost $':>7} {'turns':>5} {'unity':>5} "
          f"{'u.chars':>7} {'help':>4} {'deny':>4} {'time s':>6}   (medians)")
    for task in sorted({r["task"] for r in rows}):
        for arm in [a for a in ARMS if any(r["arm"] == a and r["task"] == task for r in rows)]:
            rs = [r for r in rows if r["task"] == task and r["arm"] == arm]
            med = lambda f: statistics.median([f(r) for r in rs])
            print(f"{task:4} {arm:11} {sum(r['pass'] for r in rs)}/{len(rs):<3} {med(tokens):8.0f} "
                  f"{med(lambda r: r['cost_usd'] or 0):7.3f} {med(lambda r: r['num_turns'] or 0):5.0f} "
                  f"{med(lambda r: r.get('unity_calls', 0)):5.0f} {med(lambda r: r.get('unity_result_chars', 0)):7.0f} "
                  f"{med(lambda r: r.get('help_calls', 0)):4.0f} {med(lambda r: r['denials']):4.0f} "
                  f"{med(lambda r: r['duration_s']):6.0f}")


def main():
    p = argparse.ArgumentParser()
    sub = p.add_subparsers(dest="cmd", required=True)
    for name in ("run", "reset", "check", "clean"):
        sp = sub.add_parser(name)
        sp.add_argument("--project", required=True, help="Unity project with the Editor open, ucli and MCP for Unity installed")
        if name == "run":
            sp.add_argument("--label", required=True)
            sp.add_argument("--reps", type=int, default=3)
            sp.add_argument("--tasks", default="T1,T2,T3")
            sp.add_argument("--arms", default="mcp,ucli")
        if name in ("reset", "check"):
            sp.add_argument("task")
        if name == "check":
            sp.add_argument("--text", default="")
    rp = sub.add_parser("report")
    rp.add_argument("--label", required=True)
    a = p.parse_args()

    if a.cmd == "report":
        return report(a.label)
    bench = Bench(a.project)
    if a.cmd == "reset":
        print(bench.reset(a.task))
    elif a.cmd == "check":
        print(bench.check(a.task, a.text))
    elif a.cmd == "clean":
        bench.clean()
    elif a.cmd == "run":
        bench.preflight()
        base = bench.take_baseline()
        RESULTS.mkdir(exist_ok=True)
        out_file = RESULTS / f"{a.label}.jsonl"
        tasks, arms = a.tasks.split(","), a.arms.split(",")
        saved_skill = INSTALLED_SKILL.read_bytes() if INSTALLED_SKILL.exists() else None
        try:
            for rep in range(1, a.reps + 1):
                for i, task in enumerate(tasks):
                    shift = (rep + i) % len(arms)            # rotate which arm goes first
                    for arm in arms[shift:] + arms[:shift]:
                        bench.run_one(arm, task, rep, base, out_file)
        finally:
            if saved_skill is not None:
                INSTALLED_SKILL.write_bytes(saved_skill)  # the user's installed skill, as it was
            bench.clean()
        report(a.label)


if __name__ == "__main__":
    main()
