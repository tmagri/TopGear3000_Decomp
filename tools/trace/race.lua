-- Top Gear 3000 Recomp — record the *race* code, not just the menus.
-- Run by `make trace` (tools/trace/record.sh). Environment:
--   TG_FRAMES  frames to run before dumping (default 16000)
--   TG_OUT     output .cdl path
--
-- One A press on the title screen starts a championship; the game then enters
-- a race by itself, so holding accelerate and steering from frame 3000 keeps
-- the race code (bank $02 mostly) executing for the rest of the run. This
-- reaches ~2,900 bytes of code the attract and menu recordings never touch.
local N = tonumber(os.getenv("TG_FRAMES") or "16000")
local OUT = os.getenv("TG_OUT") or "/tmp/mt/race2"
local out_path = string.match(OUT, "%.cdl$") and OUT or (OUT .. ".cdl")
local png_path = string.gsub(out_path, "%.cdl$", ".cdl.png")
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
  if f == N - 1 then
    local h = io.open(png_path, "wb")
    if h then h:write(emu.takeScreenshot()); h:close() end
  end
  if f == N then
    local cdl = emu.getCdlData(emu.memType.snesPrgRom)
    local parts = {}
    for i = 0, #cdl do parts[#parts+1] = string.char(cdl[i]) end
    local fh = io.open(out_path, "wb"); fh:write(table.concat(parts)); fh:close()
    print("wrote " .. out_path)
    emu.stop(0)
  end
end, emu.eventType.endFrame)
