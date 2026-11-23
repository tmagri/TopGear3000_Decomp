-- Top Gear 3000 Recomp — record 2-Player Split-Screen mode.
-- Run by `make trace` (tools/trace/record.sh). Environment:
--   TG_FRAMES  frames to run before dumping (default 12000)
--   TG_OUT     output .cdl path
--
-- Navigates from title screen -> VS MODE -> 2 PLAYERS -> starts race,
-- then drives both Player 1 and Player 2 vehicles simultaneously.
-- Exercises multi-player menu setup (Bank $0A) and split-screen
-- track projection / DSP-4 multi-player algorithms (Bank $03).

local N = tonumber(os.getenv("TG_FRAMES") or "12000")
local OUT = os.getenv("TG_OUT") or "build/trace/twoplayer.cdl"
local out_path = string.match(OUT, "%.cdl$") and OUT or (OUT .. ".cdl")
local png_path = string.gsub(out_path, "%.cdl$", ".cdl.png")
-- Optional WRAM sampler; no-ops when TG_WRAM is unset (see wram.lua header).
local wram = (function()
  local dir = os.getenv("TG_TRACE_DIR")
  if not dir then return { on_frame = function() end, on_end = function() end } end
  local ok, m = pcall(dofile, dir .. "/wram.lua")
  if ok and type(m) == "table" then return m end
  print("[2p] wram.lua failed to load: " .. tostring(m))
  return { on_frame = function() end, on_end = function() end }
end)()
local f = 0

emu.addEventCallback(function()
  local p1 = {}
  local p2 = {}

  -- Title menu: select VS MODE
  if f >= 620 and f < 626 then p1.down = true end
  if f >= 680 and f < 686 then p1.a = true end

  -- VS Mode player setup menu:
  -- Cursor starts on Player 1; move down to Player 2, then to START RACE
  if f >= 900 and f < 906 then p1.down = true end
  if f >= 960 and f < 966 then p1.down = true end

  -- Trigger START RACE
  if f >= 1040 and f < 1046 then p1.start = true; p1.a = true end
  if f >= 1140 and f < 1146 then p1.start = true; p1.a = true end
  if f >= 1240 and f < 1246 then p1.start = true; p1.a = true end

  -- During race: throttle and steer both player vehicles
  if f > 1500 then
    p1.a = true; p1.b = true
    p2.a = true; p2.b = true
    local c1 = f % 480
    p1.left  = c1 < 34
    p1.right = (c1 >= 240 and c1 < 274)

    -- Alternate Player 2 steering line to maximize track width coverage
    local c2 = (f + 120) % 500
    p2.left  = c2 < 40
    p2.right = (c2 >= 220 and c2 < 260)
  end

  emu.setInput(p1, 0)
  emu.setInput(p2, 1)
end, emu.eventType.inputPolled)

emu.addEventCallback(function()
  f = f + 1
  wram.on_frame(f)
  if f == N - 1 then
    local h = io.open(png_path, "wb")
    if h then
      h:write(emu.takeScreenshot())
      h:close()
    end
  end
  if f == N then
    wram.on_end(f)
    local cdl = emu.getCdlData(emu.memType.snesPrgRom)
    local parts = {}
    for i = 0, #cdl do parts[#parts+1] = string.char(cdl[i]) end
    local fh = io.open(out_path, "wb")
    fh:write(table.concat(parts))
    fh:close()
    print("wrote " .. out_path)
    emu.stop(0)
  end
end, emu.eventType.endFrame)
