#!/usr/bin/env python3
"""Simple trace runner CLI — one command to record CDL execution traces.

Usage:
    python3 tools/trace/run_trace.py                 # run all standard traces
    python3 tools/trace/run_trace.py --mode race     # run just one recording
    python3 tools/trace/run_trace.py --mode all      # run all (same as default)
    python3 tools/trace/run_trace.py --list          # list available modes
    python3 tools/trace/run_trace.py --coverage      # show current coverage

Designed so an agent (even a simple local model) can invoke a single command
to record and analyse execution traces. No knowledge of Mesen internals needed.

Environment:
    MESEN   path to Mesen 2 binary (auto-detected if unset)
"""
import argparse
import os
import subprocess
import sys
import glob
import shutil

# ── Paths ────────────────────────────────────────────────────────
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
TOOLS = os.path.join(ROOT, 'tools')
TRACE_DIR = os.path.join(TOOLS, 'trace')
BUILD_TRACE = os.path.join(ROOT, 'build', 'trace')
BASEROM = os.path.join(ROOT, 'baserom', 'baserom.sfc')
TRACECHECK = os.path.join(TOOLS, 'tracecheck.py')

# Default Mesen locations (macOS)
MESEN_CANDIDATES = [
    os.path.expanduser('~/Tools/Mesen2/Mesen.app/Contents/MacOS/Mesen'),
    '/Applications/Mesen.app/Contents/MacOS/Mesen',
    shutil.which('Mesen') or '',
    shutil.which('mesen') or '',
]

# ── Recording definitions ────────────────────────────────────────
# Each entry: (name, script_type, script_path, frames, timeout, extra_env, extra_args)
# script_type: 'cdl' uses cdl.lua with TG_SEQ; 'lua' uses a custom script.
RECORDINGS = {
    'attract': {
        'script': 'cdl',
        'frames': 20000,
        'timeout': 100,
        'seq': 'none:1',
        'desc': 'Attract mode — no input, watches demo playback.',
    },
    'menus_race': {
        'script': 'cdl',
        'frames': 14000,
        'timeout': 100,
        'seq': None,  # built dynamically
        'desc': 'Menu navigation — walks through option screens.',
    },
    'race': {
        'script': 'lua',
        'lua_file': 'race.lua',
        'frames': 16000,
        'timeout': 400,
        'desc': 'Single championship race — accelerate + steer.',
    },
    'shop': {
        'script': 'lua',
        'lua_file': 'shop.lua',
        'frames': 30000,
        'timeout': 800,
        'desc': 'Race + Part Shop — browses the between-race shop.',
    },
    'twoplayer': {
        'script': 'lua',
        'lua_file': 'twoplayer.lua',
        'frames': 12000,
        'timeout': 400,
        'desc': '2-player VS mode — exercises split-screen DSP-4.',
        'extra_args': ['--Snes.Port2.Type=SnesController'],
    },
    'championship': {
        'script': 'lua',
        'lua_file': 'championship.lua',
        'frames': 22000,
        'timeout': 600,
        'desc': 'Full championship — race + results + Part Shop.',
    },
}

# Default set (what `make trace` runs — excludes the long championship)
STANDARD_SET = ['attract', 'menus_race', 'race', 'shop', 'twoplayer']
FULL_SET = STANDARD_SET + ['championship']


def find_mesen():
    """Find the Mesen 2 binary."""
    env = os.environ.get('MESEN')
    if env and os.path.isfile(env):
        return env
    for candidate in MESEN_CANDIDATES:
        if candidate and os.path.isfile(candidate):
            return candidate
    return None


def build_menus_seq():
    """Build the menus_race button sequence (matches record.sh)."""
    parts = ['start:120', 'down:40', 'start:120']
    for _ in range(40):
        parts.append('start:150')
    return ','.join(parts)


def run_recording(name, mesen_path, verbose=False):
    """Run a single recording. Returns True on success."""
    rec = RECORDINGS[name]
    os.makedirs(BUILD_TRACE, exist_ok=True)
    out_cdl = os.path.join(BUILD_TRACE, f'{name}.cdl')

    env = {
        **os.environ,
        'TMPDIR': '/tmp/',
        'TG_FRAMES': str(rec['frames']),
        'TG_OUT': out_cdl,
        'TG_TRACE_DIR': TRACE_DIR,
        'TG_WRAM': os.path.join(BUILD_TRACE, f'{name}.wram'),
        'TG_WRAM_NAME': name,
        'TG_SNAP': '60',
    }

    base_args = [
        mesen_path,
        '--testRunner', '--doNotSaveSettings',
        '--Snes.RamPowerOnState=AllZeros',
        '--Snes.Port1.Type=SnesController',
        '--Debug.ScriptWindow.AllowIoOsAccess=true',
        f'--Debug.ScriptWindow.ScriptTimeout={rec["timeout"]}',
    ]

    # Add any extra args (e.g. port 2 controller)
    extra = rec.get('extra_args', [])
    base_args.extend(extra)

    if rec['script'] == 'cdl':
        seq = rec.get('seq')
        if seq is None:
            seq = build_menus_seq()
        env['TG_SEQ'] = seq
        base_args.append(os.path.join(TRACE_DIR, 'cdl.lua'))
    else:
        base_args.append(os.path.join(TRACE_DIR, rec['lua_file']))

    base_args.append(BASEROM)

    desc = rec.get('desc', name)
    print(f'  ▶ {name}: {desc}')
    print(f'    frames={rec["frames"]}  timeout={rec["timeout"]}s')

    # Mesen prints thousands of [CPU] Uninitialized memory read lines to stdout/stderr.
    # To prevent pipe buffer deadlocks on macOS (64KB pipe limit), redirect to DEVNULL
    # unless verbose is explicitly requested.
    stdout_dest = None if verbose else subprocess.DEVNULL
    stderr_dest = None if verbose else subprocess.DEVNULL

    try:
        result = subprocess.run(
            base_args, env=env,
            stdout=stdout_dest,
            stderr=stderr_dest,
            timeout=rec['timeout'] + 60,  # extra 60s grace
        )
        if result.returncode == 0:
            size = os.path.getsize(out_cdl) if os.path.exists(out_cdl) else 0
            wram_ok = os.path.exists(env['TG_WRAM'])
            print(f'    ✅ recorded {out_cdl} ({size:,} bytes)')
            if wram_ok:
                print(f'    + {name}.wram')
            return True
        else:
            print(f'    ❌ FAILED (exit code {result.returncode})')
            if not verbose and result.stderr:
                # Show last few lines of stderr
                lines = result.stderr.decode('utf-8', errors='replace').strip().split('\n')
                for line in lines[-5:]:
                    print(f'       {line}')
            return False
    except subprocess.TimeoutExpired:
        print(f'    ❌ TIMED OUT (>{rec["timeout"] + 60}s)')
        return False
    except Exception as e:
        print(f'    ❌ ERROR: {e}')
        return False


def show_coverage():
    """Run tracecheck.py on existing CDLs and show results."""
    cdls = sorted(glob.glob(os.path.join(BUILD_TRACE, '*.cdl')))
    if not cdls:
        print('No CDL files found in build/trace/. Run a recording first.')
        print('  python3 tools/trace/run_trace.py --mode race')
        return False
    print(f'Found {len(cdls)} CDL file(s):')
    for c in cdls:
        print(f'  {os.path.basename(c)} ({os.path.getsize(c):,} bytes)')
    print()

    result = subprocess.run(
        [sys.executable, TRACECHECK] + cdls,
        capture_output=False,
    )
    return result.returncode == 0


def main():
    parser = argparse.ArgumentParser(
        description='Top Gear 3000 — trace recording runner',
        formatter_class=argparse.RawDescriptionHelpFormatter,
        epilog='''
Examples:
  %(prog)s                       Run standard recordings (attract, menus, race, shop, 2P)
  %(prog)s --mode championship   Run the long championship recording only
  %(prog)s --mode all            Run all recordings including championship
  %(prog)s --mode race,shop      Run specific recordings (comma-separated)
  %(prog)s --coverage            Show current coverage from existing CDLs
  %(prog)s --list                List available recording modes
''')
    parser.add_argument('--mode', '-m', default='standard',
                        help='Recording mode(s): name, comma-separated list, "standard", "all"')
    parser.add_argument('--list', '-l', action='store_true',
                        help='List available recording modes and exit')
    parser.add_argument('--coverage', '-c', action='store_true',
                        help='Show current trace coverage and exit')
    parser.add_argument('--verbose', '-v', action='store_true',
                        help='Show Mesen output')
    args = parser.parse_args()

    if args.list:
        print('Available recording modes:')
        print()
        for name, rec in RECORDINGS.items():
            tag = '⏱' if rec['frames'] > 30000 else '⚡'
            std = '(standard)' if name in STANDARD_SET else '(extended)'
            print(f'  {tag} {name:16s} {std:12s} {rec["frames"]:>6d} frames  {rec.get("desc", "")}')
        print()
        print('Sets:')
        print(f'  standard  {", ".join(STANDARD_SET)}')
        print(f'  all       {", ".join(FULL_SET)}')
        return

    if args.coverage:
        show_coverage()
        return

    # Find Mesen
    mesen = find_mesen()
    if not mesen:
        print('❌ Mesen 2 not found. Set MESEN=/path/to/Mesen or install it.')
        print('   macOS: brew install --cask mesen')
        print('   Or download from: https://www.mesen.ca')
        sys.exit(1)
    print(f'Using Mesen: {mesen}')

    # Check baserom
    if not os.path.isfile(BASEROM):
        print(f'❌ Baserom not found: {BASEROM}')
        print('   Place your legally-owned Top Gear 3000 (USA).sfc there.')
        sys.exit(1)
    print(f'Using ROM: {BASEROM}')
    print()

    # Determine which recordings to run
    mode = args.mode.strip().lower()
    if mode == 'standard':
        to_run = STANDARD_SET
    elif mode == 'all':
        to_run = FULL_SET
    else:
        to_run = [m.strip() for m in mode.split(',')]
        for m in to_run:
            if m not in RECORDINGS:
                print(f'❌ Unknown mode: {m}')
                print(f'   Available: {", ".join(RECORDINGS.keys())}')
                sys.exit(1)

    print(f'Recording: {", ".join(to_run)}')
    total_frames = sum(RECORDINGS[r]['frames'] for r in to_run)
    print(f'Total frames: {total_frames:,} (~{total_frames / 3600:.0f} minutes at 60fps)')
    print()

    # Run recordings
    results = {}
    for name in to_run:
        results[name] = run_recording(name, mesen, verbose=args.verbose)
        print()

    # Summary
    ok = sum(1 for v in results.values() if v)
    fail = sum(1 for v in results.values() if not v)
    print(f'═══════════════════════════════════════════')
    print(f'Results: {ok} passed, {fail} failed')
    if fail:
        for name, v in results.items():
            if not v:
                print(f'  ❌ {name}')
        print()

    # Show coverage
    print()
    print('Coverage:')
    show_coverage()

    sys.exit(1 if fail else 0)


if __name__ == '__main__':
    main()
