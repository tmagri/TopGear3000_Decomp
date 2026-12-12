-- Top Gear 3000 Recomp — record the real DSP-4 I/O stream of the attract demo.
--
-- Why a separate driver: tools/trace/dsp4.lua presses buttons (one A press,
-- then accelerate + steering), which forces a 1-player championship race. That
-- race never issues OP0D (the multi-player track projection). The attract demo
-- the game plays by itself after the title screen is a 2-player race, and that
-- is the only unattended way to put OP0D on the real chip.
--
-- So this script presses NOTHING. Boot -> title -> demo, unattended.
--
-- Run (same flags as tools/trace/record_dsp4.sh):
--   TMPDIR=/tmp/ Mesen --testRunner --doNotSaveSettings \
--     --Snes.RamPowerOnState=AllZeros --Snes.Port1.Type=SnesController \
--     --Debug.ScriptWindow.AllowIoOsAccess=true \
--     --Debug.ScriptWindow.ScriptTimeout=3000 \
--     tools/trace/attractdsp4.lua baserom/baserom.sfc
--
-- Environment:
--   TG_FRAMES=<n>      stop after n frames (default 14000)
--   TG_DSP4=<path>     output file (nil = recording disabled)
--   TG_DSP4_NAME=<s>   recorded in the header
--   TG_DSP4_STATE=<n>  also capture CPU state for the first n events (slow)
--
-- The DSP-4 is not touched until the demo race starts, about frame 5900. A
-- recording that ends before then contains only open-bus $FF reads: correct,
-- not a failure (tools/trace/record_dsp4.sh says the same).
local N = tonumber(os.getenv("TG_FRAMES") or "14000")
local dir = os.getenv("TG_TRACE_DIR") or "tools/trace"

local ok, dsp4 = pcall(dofile, dir .. "/dsp4io.lua")
if not ok or type(dsp4) ~= "table" then
  print("[attractdsp4] cannot load dsp4io.lua: " .. tostring(dsp4))
  dsp4 = { on_start = function() end, on_frame = function() end,
           on_end = function() end }
end

-- The memory callbacks must be registered before the first frame.
dsp4.on_start()

local f = 0
emu.addEventCallback(function()
  emu.setInput({}, 0)                 -- no input at all: let the demo play
end, emu.eventType.inputPolled)

emu.addEventCallback(function()
  f = f + 1
  dsp4.on_frame(f)
  if f == N then
    dsp4.on_end(f)
    print("[attractdsp4] stopped at frame " .. f)
    emu.stop(0)
  end
end, emu.eventType.endFrame)
