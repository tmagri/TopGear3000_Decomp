-- Top Gear 3000 Recomp — record the real DSP-4 I/O stream during a race.
--
-- Difference from tools/trace/race.lua: that one records CDL + WRAM. This one
-- additionally records every read/write at the DSP-4 window ($30:8000), which
--
-- Run by tools/trace/record.sh with TG_DSP4 set; see make dsp4-trace.
--
-- Input schedule is the same shape as race.lua so the traces stay comparable:
-- one A press starts a championship, the game enters a race by itself, then
-- holding accelerate and steering from frame 3000 keeps race code running.
local N = tonumber(os.getenv("TG_FRAMES") or "16000")
local dir = os.getenv("TG_TRACE_DIR")

local function load(name, fallback)
  if not dir then return fallback end
  local ok, m = pcall(dofile, dir .. "/" .. name)
  if ok and type(m) == "table" then return m end
  print("[dsp4] " .. name .. " failed to load: " .. tostring(m))
  return fallback
end

local noop = { on_start = function() end, on_frame = function() end,
               on_end = function() end }
local dsp4 = load("dsp4io.lua", noop)
local wram = load("wram.lua",  noop)

-- The DSP-4 callbacks must be registered before the first frame.
dsp4.on_start()

local f = 0
emu.addEventCallback(function()
  local inp = {}
  if f >= 600 and f < 606 then inp.a = true end
  if f > 3000 then
    inp.a = true
    local c = f % 480
    inp.left  = c < 34
    inp.right = c >= 240 and c < 274
  end
  emu.setInput(inp, 0)
end, emu.eventType.inputPolled)

emu.addEventCallback(function()
  f = f + 1
  dsp4.on_frame(f)
  wram.on_frame(f)
  if f == N then
    dsp4.on_end(f)
    wram.on_end(f)
    emu.stop(0)
  end
end, emu.eventType.endFrame)
