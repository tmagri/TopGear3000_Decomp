-- Top Gear 3000 Recomp — record a Mesen 2 code/data log (CDL) headlessly.
-- Run by `make trace` (tools/trace/record.sh). Environment:
--   TG_FRAMES  frames to run before dumping (default 9000)
--   TG_OUT     output .cdl path (a .png screenshot of the last frame is written next to it)
--   TG_SEQ     button script "button:gap,button:gap,..." pressed once each, gap frames apart,
--              starting at frame 300; afterwards B+A are held with periodic steering
-- The CDL is 1 byte per PRG-ROM byte: bit0 code, bit1 data, bit2 jump target,
-- bit3 sub entry, bit4 X 8-bit, bit5 M 8-bit (see tools/tracecheck.py).
local N = tonumber(os.getenv("TG_FRAMES") or "9000")
local OUT = os.getenv("TG_OUT")
local seq = {}
for item in string.gmatch(os.getenv("TG_SEQ") or "start:60", "[^,]+") do
  local b, g = string.match(item, "(%a+):(%d+)"); seq[#seq+1] = {b, tonumber(g)}
end
local schedule, t = {}, 300
for rep = 1, 1 do for _, s in ipairs(seq) do t = t + s[2]; schedule[t] = s[1] end end
local drive_from = t + 300
local f = 0
emu.addEventCallback(function()
  local inp = {}
  for k = 0, 3 do local b = schedule[f - k]; if b then inp[b] = true end end
  if f > drive_from then
    inp.b = true; inp.a = true
    inp.left = (f % 400) < 40; inp.right = (f % 400) >= 200 and (f % 400) < 240
  end
  emu.setInput(inp, 0)
end, emu.eventType.inputPolled)
emu.addEventCallback(function()
  f = f + 1
  if f == N - 1 then local h = io.open(OUT .. ".png", "wb"); h:write(emu.takeScreenshot()); h:close() end
  if f == N then
    local cdl = emu.getCdlData(emu.memType.snesPrgRom)
    local parts = {}
    for i = 0, #cdl do parts[#parts+1] = string.char(cdl[i]) end
    local fh = io.open(OUT, "wb"); fh:write(table.concat(parts)); fh:close()
    emu.stop(0)
  end
end, emu.eventType.endFrame)
