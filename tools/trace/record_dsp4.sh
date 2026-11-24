#!/bin/zsh
# Record the real DSP-4 I/O stream (not code coverage) for the phases that
# produce it. Needs Mesen 2 (MESEN=path to the binary).
#
# build/dsp4_vectors/ holds only synthetic vectors for 7 of the 15 opcodes. This
# records what the game actually sends, including the six call sites that read a
#
# Verified behaviour: the DSP-4 is not touched until a race starts (~frame
# 5766). Boot and the attract demo produce reads only, so a short recording
# looks empty — that is correct, not a failure.
set -e
MESEN=${MESEN:-$HOME/Tools/Mesen2/Mesen.app/Contents/MacOS/Mesen}
ROOT=${0:A:h:h:h}
OUT=$ROOT/build/dsp4io
mkdir -p $OUT
# Mesen's .NET single-instance pipe breaks on long $TMPDIR paths (>104 chars)
export TMPDIR=/tmp/

# TG_DSP4_STATE bounds how many events carry CPU state (emu.getState() costs
# ~0.1 ms, and a race generates ~230 DSP-4 accesses per frame). The byte stream
# itself is always complete; the state prefix exists to attribute call sites.
record() {
  local name=$1 frames=$2 state=$3
  TG_FRAMES=$frames TG_TRACE_DIR=$ROOT/tools/trace \
  TG_DSP4=$OUT/$name.txt TG_DSP4_NAME=$name TG_DSP4_STATE=$state \
    "$MESEN" --testRunner --doNotSaveSettings --Snes.RamPowerOnState=AllZeros \
    --Snes.Port1.Type=SnesController \
    --Debug.ScriptWindow.AllowIoOsAccess=true --Debug.ScriptWindow.ScriptTimeout=900 \
    $ROOT/tools/trace/dsp4.lua $ROOT/baserom/baserom.sfc 2>&1 | grep '\[dsp4\]' || true
}

# race: the main stream. 8000 frames reaches the finish of track 1 and covers
# OP00 (multiplication), OP11 and OP0A/OP0B (multi-player projection).
record race 8000 2000

echo "artifacts in $OUT:"
ls -la $OUT
