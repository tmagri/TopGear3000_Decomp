#!/usr/bin/env bash
# ------------------------------------------------------------------------------
# Regenerate the ROM-derived assembly source from YOUR OWN ROM.
#
# The annotated disassembly (src/asm/bank00/{init,subroutines,ppu_dma_render,
# interrupts,engine}.asm and src/asm/bankNN/bankNN_code.asm for NN = 01-06, 0A)
# is NOT stored in this repository: it contains the game's code and data, so it
# is produced locally from baserom/baserom.sfc by the same tools that built it.
#
#   tools/recomp.py   - region recompiler (bank $00 slices)
#   tools/bankmap.py  - whole-ROM code map, emits every other bank
#   data/trace_*.txt  - entry points / register widths / data runs measured from
#                       real emulator runs (addresses only, no ROM bytes)
#
# Every emitted slice is assembled and byte-compared against the ROM, and the
# final `make verify` checks the whole-ROM SHA-1.
#
# Usage:  bash scripts/generate_src.sh        (or: make generate-src)
# ------------------------------------------------------------------------------
set -euo pipefail
cd "$(dirname "$0")/.."
PY="${PYTHON:-python3}"

[ -f baserom/baserom.sfc ] || { echo "ERROR: baserom/baserom.sfc not found (see docs/SETUP.md)"; exit 1; }
"$PY" tools/verify_rom.py
[ -f baserom/banks/bank1F.bin ] || "$PY" tools/split_rom.py

echo "--- bank \$00 slices (tools/recomp.py)"
for slice in "8000 80A0 init.asm" "80A0 8373 subroutines.asm" "8373 8807 ppu_dma_render.asm" \
             "8807 89DB interrupts.asm" "89DB FFC0 engine.asm"; do
  set -- $slice
  echo "    $3  (\$00:$1-$2)"
  "$PY" tools/recomp.py --bank 00 --start "$1" --end "$2" --seed "$1:16/16" \
        --trace-seeds --auto-seeds --traced-runs --verify --out "src/asm/bank00/$3" | tail -1
done

echo "--- banks \$01-\$06 and \$0A (tools/bankmap.py)"
"$PY" tools/bankmap.py --emit all --force --quiet

echo "OK: ROM-derived sources generated under src/asm/. Run 'make verify' to check the SHA-1."
