#!/bin/zsh
# Record the two reference traces used by tools/tracecheck.py and bankmap.py.
# Needs Mesen 2 (MESEN=path to the binary) and the DSP-4 firmware copied into
# Mesen's Firmware folder (~/Library/Application Support/Mesen2/Firmware on macOS).
set -e
MESEN=${MESEN:-$HOME/Tools/Mesen2/Mesen.app/Contents/MacOS/Mesen}
ROOT=${0:A:h:h:h}
OUT=$ROOT/build/trace
mkdir -p $OUT
# Mesen's .NET single-instance pipe breaks on long $TMPDIR paths (>104 chars)
export TMPDIR=/tmp/
run() {
  TG_FRAMES=$2 TG_SEQ="$3" TG_OUT=$OUT/$1.cdl "$MESEN" --testRunner --doNotSaveSettings \
    --Snes.Port1.Type=SnesController --Debug.ScriptWindow.AllowIoOsAccess=true \
    --Debug.ScriptWindow.ScriptTimeout=100 $ROOT/tools/trace/cdl.lua $ROOT/baserom/baserom.sfc >/dev/null 2>&1
  echo "recorded $OUT/$1.cdl"
}
run attract 20000 "none:1"
S="start:120,down:40,start:120"; for i in {1..40}; do S="$S,start:150"; done
run menus_race 14000 "$S"
