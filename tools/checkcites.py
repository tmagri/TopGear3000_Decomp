#!/usr/bin/env python3
"""
Verify every `file.asm:line` citation in the documentation against the shipped
source in src/asm/.

Why this exists: docs/memory_map/wram_map.md supports its verdicts with source
citations (e.g. "ROL $21, bank03_code.asm:315"). A citation that points at the
wrong line is as wrong as a wrong verdict, and nothing else in the toolchain
checks line numbers -- tracecheck.py scores executed bytes, not prose. This tool
closes that gap and is run by `make check-cites` (part of `make all`).

Rules:
  * the referenced file must exist under src/asm/
  * the line number must be within the file
  * the cited line must be a real decoded instruction/data line, i.e. carry the
    ROM address comment " ; $ADDR: BB BB" that tools/recomp.py and bankmap.py
    emit on every line they produce
  * a "file.asm:A-B" range is checked at A and B

Exit status 1 if any citation fails, so it can gate a build.
"""
import re
import sys
from pathlib import Path

ROOT = Path(__file__).parent.parent

DOCS = [
    "docs/memory_map/wram_map.md",
    "docs/memory_map/lorom_map.md",
    "docs/game_systems/bonus_systems.md",
    "docs/hardware/dsp4.md",
    "README.md",
    "docs/SETUP.md",
    "agents.md",
    "reference/65816_opcodes.md",
    "reference/dsp4_protocol.md",
    "reference/snes_registers.md",
]

# file.asm:123 or file.asm:123-130
CITE = re.compile(r"([A-Za-z0-9_]+\.(?:asm|py|lua|sh)):(\d+)(?:-(\d+))?")
# a line produced by the recompiler carries its ROM address comment
SRC_LINE = re.compile(r";\s*\$[0-9A-F]{4}:\s")


def source_files():
    out = {}
    for p in ROOT.glob("src/asm/**/*"):
        if p.suffix == ".asm":
            out[p.name] = p
    return out


def check(doc, files):
    problems = []
    text = (ROOT / doc).read_text(errors="replace")
    for ln, line in enumerate(text.splitlines(), 1):
        for m in CITE.finditer(line):
            name, a, b = m.group(1), int(m.group(2)), m.group(3)
            f = files.get(name)
            if f is None:
                problems.append((doc, ln, name, a, "no such file under src/asm/"))
                continue
            src = f.read_text(errors="replace").splitlines()
            for n in (a, int(b)) if b else (a,):
                if n < 1 or n > len(src):
                    problems.append((doc, ln, name, n,
                                     f"out of range (file has {len(src)} lines)"))
                elif not SRC_LINE.search(src[n - 1]):
                    problems.append((doc, ln, name, n,
                                     f"line is not a decoded source line: {src[n-1][:60]!r}"))
    return problems


def main():
    files = source_files()
    total = 0
    bad = []
    for doc in DOCS:
        if not (ROOT / doc).exists():
            continue
        p = check(doc, files)
        # count citations seen
        n = sum(len(CITE.findall(l)) for l in (ROOT / doc).read_text(errors="replace").splitlines())
        total += n
        bad.extend(p)

    print(f"citation check: {total} `file:line` references across {len(DOCS)} docs")
    if bad:
        for doc, ln, name, n, why in bad:
            print(f"  FAIL {doc}:{ln} -> {name}:{n}  ({why})")
        print(f"{len(bad)} bad citation(s)")
        return 1
    print("  all citations resolve to a decoded source line")
    return 0


if __name__ == "__main__":
    sys.exit(main())
