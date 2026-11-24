-- Top Gear 3000 Recomp — record the Part Shop (between-race championship screen).
-- Run by `make trace` (tools/trace/record.sh). Environment:
--   TG_FRAMES  frames to run before dumping (default 30000)
--   TG_OUT     output .cdl path (a .png of the last frame is written next to it)
--
-- Why the funny schedule: the championship setup screens auto-advance while A
-- is HELD (they poll the raw latch), so phase 1 replays race.lua verbatim —
-- title A tap, then A held with periodic steering. That deterministically
-- walks the menus, runs the whole race and lands on the post-race screens
-- (measured: results appear ~f11670, the shop by ~f12420). Phase 2 stops
-- holding A so the game settles on the shop, then wiggles the cursor and
-- taps to exercise the shop's draw/selection paths:
--   +45 bytes of bank $0A shop code the four earlier recordings never run
--   ($B0AD-$B0D2 shop idle handler, $B678-$B67E a text-print path).
-- The WRAM sampler hooks (TG_WRAM) record the shop's activity: the per-frame
-- draw staging at $7E:1FBE-$1FD2 is written up to ~1M times in this run
-- (~12x the race recording's rate).
local N = tonumber(os.getenv("TG_FRAMES") or "30000")
local OUT = os.getenv("TG_OUT") or "/tmp/mt/shop"
local out_path = string.match(OUT, "%.cdl$") and OUT or (OUT .. ".cdl")
local png_path = string.gsub(out_path, "%.cdl$", ".cdl.png")
-- Optional WRAM sampler; no-ops when TG_WRAM is unset (see wram.lua header).
local wram = (function()
  local dir = os.getenv("TG_TRACE_DIR")
  if not dir then return { on_frame = function() end, on_end = function() end } end
  local ok, m = pcall(dofile, dir .. "/wram.lua")
  if ok and type(m) == "table" then return m end
  print("[shop] wram.lua failed to load: " .. tostring(m))
  return { on_frame = function() end, on_end = function() end }
end)()
-- Phase boundary: committed race recording reaches the post-race screens at
-- ~f12120 (low-churn results); 12250 is past them, before the shop settles.
local PHASE2 = 12250
local f = 0
emu.addEventCallback(function()
  local inp = {}
  if f < PHASE2 then
    -- race.lua verbatim: title A tap, then hold accelerate + steer.
    if f >= 600 and f < 606 then inp.a = true end
    if f > 3000 then
      inp.a = true
      local c = f % 480
      inp.left  = c < 34
      inp.right = c >= 240 and c < 274
    end
  else
    -- Shop browsing: slow A taps, occasional START, cursor wiggles. Slow taps
    -- (120f apart) do not exit the shop — the recording stays on it for the
    -- rest of the run, cycling the category/items (see the .wram churn).
    if (f % 120) < 6 then inp.a = true end
    if (f % 3000) == 1500 then inp.start = true end
    local c = f % 1440
    if c < 30 then inp.up = true
    elseif c < 60 then inp.down = true
    elseif c < 90 then inp.left = true
    elseif c < 120 then inp.right = true
    end
  end
  emu.setInput(inp, 0)
end, emu.eventType.inputPolled)
emu.addEventCallback(function()
  f = f + 1
  wram.on_frame(f)
  if f == N - 1 then
    local h = io.open(png_path, "wb")
    if h then h:write(emu.takeScreenshot()); h:close() end
  end
  if f == N then
    wram.on_end(f)
    local cdl = emu.getCdlData(emu.memType.snesPrgRom)
    local parts = {}
    for i = 0, #cdl do parts[#parts+1] = string.char(cdl[i]) end
    local fh = io.open(out_path, "wb"); fh:write(table.concat(parts)); fh:close()
    print("wrote " .. out_path)
    emu.stop(0)
  end
end, emu.eventType.endFrame)
