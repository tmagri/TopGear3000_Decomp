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
  # RamPowerOnState=AllZeros: Mesen's default (Random) makes every recording a
  # different run - the game reads uninitialized WRAM during init and branches
  # on it. AllZeros is bit-reproducible; without it, re-recorded traces do not
  # reproduce and make recomp-check flap between builds.
  TG_FRAMES=$2 TG_SEQ="$3" TG_OUT=$OUT/$1.cdl \
  TG_TRACE_DIR=$ROOT/tools/trace TG_WRAM=$OUT/$1.wram TG_WRAM_NAME=$1 TG_SNAP=30 \
    "$MESEN" --testRunner --doNotSaveSettings --Snes.RamPowerOnState=AllZeros \
    --Snes.Port1.Type=SnesController --Debug.ScriptWindow.AllowIoOsAccess=true \
    --Debug.ScriptWindow.ScriptTimeout=100 $ROOT/tools/trace/cdl.lua $ROOT/baserom/baserom.sfc >/dev/null 2>&1
  echo "recorded $OUT/$1.cdl"
  if [ -f $OUT/$1.wram ]; then echo "  + $1.wram"; fi
}
# attract: never touches a button
run attract 20000 "none:1"
# menus: works through the option screens without starting a game
S="start:120,down:40,start:120"; for i in {1..40}; do S="$S,start:150"; done
run menus_race 14000 "$S"
# race: cdl.lua's schedule cannot hold a throttle, so this one has its own script
TG_FRAMES=16000 TG_OUT=$OUT/race.cdl \
TG_TRACE_DIR=$ROOT/tools/trace TG_WRAM=$OUT/race.wram TG_WRAM_NAME=race TG_SNAP=30 \
  "$MESEN" --testRunner --doNotSaveSettings --Snes.RamPowerOnState=AllZeros \
  --Snes.Port1.Type=SnesController --Debug.ScriptWindow.AllowIoOsAccess=true \
  --Debug.ScriptWindow.ScriptTimeout=400 $ROOT/tools/trace/race.lua \
  $ROOT/baserom/baserom.sfc >/dev/null 2>&1
echo "recorded $OUT/race.cdl"; [ -f $OUT/race.wram ] && echo "  + race.wram"
# shop: the between-race Part Shop. Same schedule as race.lua until the
# post-race screens (A held auto-advances the championship setup menus), then
# the script browses the shop — the only recording that executes bank $0A
# $B0AD-$B0D2 / $B678-$B67E (shop idle handler + a text-print path) and the
# only one whose WRAM shows the $1FBE-$1FD2 draw staging hammered ~12x harder.
TG_FRAMES=30000 TG_OUT=$OUT/shop.cdl \
  TG_TRACE_DIR=$ROOT/tools/trace TG_WRAM=$OUT/shop.wram TG_WRAM_NAME=shop TG_SNAP=30 \
  "$MESEN" --testRunner --doNotSaveSettings --Snes.RamPowerOnState=AllZeros \
  --Snes.Port1.Type=SnesController --Debug.ScriptWindow.AllowIoOsAccess=true \
  --Debug.ScriptWindow.ScriptTimeout=800 $ROOT/tools/trace/shop.lua \
  $ROOT/baserom/baserom.sfc >/dev/null 2>&1
echo "recorded $OUT/shop.cdl"; [ -f $OUT/shop.wram ] && echo "  + shop.wram"
# twoplayer: 2-player VS-mode race (the VS-mode setup menu and its race code
# live in bank $0A $A500-$AE83, which the attract/menu/championship recordings
# never execute; 2-player projection in bank $03)
TG_FRAMES=12000 TG_OUT=$OUT/twoplayer.cdl \
TG_TRACE_DIR=$ROOT/tools/trace TG_WRAM=$OUT/twoplayer.wram TG_WRAM_NAME=twoplayer TG_SNAP=30 \
  "$MESEN" --testRunner --doNotSaveSettings --Snes.RamPowerOnState=AllZeros \
  --Snes.Port1.Type=SnesController --Snes.Port2.Type=SnesController \
  --Debug.ScriptWindow.AllowIoOsAccess=true \
  --Debug.ScriptWindow.ScriptTimeout=400 $ROOT/tools/trace/twoplayer.lua \
  $ROOT/baserom/baserom.sfc >/dev/null 2>&1
echo "recorded $OUT/twoplayer.cdl"; [ -f $OUT/twoplayer.wram ] && echo "  + twoplayer.wram"
# championship: full championship playthrough (multiple races + shop visits).
# This is the longest recording — exercises multiple planetary tracks, their
# unique DSP-4 projection variants (turnoffs, elevation), and repeated shop
# visits. Run only by `make trace-full` (not `make trace`) to keep the
# standard set fast.
if [ "${TG_CHAMPIONSHIP:-0}" = "1" ]; then
  TG_FRAMES=22000 TG_OUT=$OUT/championship.cdl \
  TG_TRACE_DIR=$ROOT/tools/trace TG_WRAM=$OUT/championship.wram TG_WRAM_NAME=championship TG_SNAP=60 \
    "$MESEN" --testRunner --doNotSaveSettings --Snes.RamPowerOnState=AllZeros \
    --Snes.Port1.Type=SnesController --Debug.ScriptWindow.AllowIoOsAccess=true \
    --Debug.ScriptWindow.ScriptTimeout=600 $ROOT/tools/trace/championship.lua \
    $ROOT/baserom/baserom.sfc >/dev/null 2>&1
  echo "recorded $OUT/championship.cdl"; [ -f $OUT/championship.wram ] && echo "  + championship.wram"
fi
