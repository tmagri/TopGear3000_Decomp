-- Top Gear 3000 Recomp — full championship playthrough for maximum CDL coverage.
-- Run by `make trace` (tools/trace/record.sh). Environment:
--   TG_FRAMES  frames to run before dumping (default 35000)
--   TG_OUT     output .cdl path (a .png of the last frame is written next to it)
--
-- Purpose: play an entire championship from title screen through multiple
-- races, visiting the Part Shop between each race, to sweep as many code paths
-- as possible in banks $00-$06 and $0A.
--
-- Strategy: The championship auto-advances through menus while A is HELD
-- (confirmed empirically — holding A walks past the race setup screens,
-- opponent selection, and planet-select/track intro animations). After the
-- title A press, the script holds A continuously with periodic steering.
-- Between races the shop appears; the script browses it (up/down/left/right +
-- A taps) to exercise shop code, then re-holds A to auto-advance into the next
-- race. Each race lasts ~6000-9000 frames; with 3-4 races in this budget we
-- cover multiple planetary tracks and their unique track geometry/DSP-4 path
-- variants (turns, turnoffs, elevation, obstacles).

local N = tonumber(os.getenv("TG_FRAMES") or "22000")
local OUT = os.getenv("TG_OUT") or "/tmp/mt/championship"
local out_path = string.match(OUT, "%.cdl$") and OUT or (OUT .. ".cdl")
local png_path = string.gsub(out_path, "%.cdl$", ".cdl.png")

-- Optional WRAM sampler; no-ops when TG_WRAM is unset (see wram.lua header).
local wram = (function()
  local dir = os.getenv("TG_TRACE_DIR")
  if not dir then return { on_frame = function() end, on_end = function() end } end
  local ok, m = pcall(dofile, dir .. "/wram.lua")
  if ok and type(m) == "table" then return m end
  print("[championship] wram.lua failed to load: " .. tostring(m))
  return { on_frame = function() end, on_end = function() end }
end)()

local f = 0

-- Track game state at $3E to detect shop/race transitions.
-- $3E is the game state dispatcher index (zero-page).
local function read_state()
  return emu.read(0x3E, emu.memType.snesWorkRam)
end

-- Shop detection: when the game enters the shop state, we stop holding A
-- and instead browse with directional taps. We use a simple timer-based
-- approach since the shop always appears at a predictable point after results.
-- Shop detection via frame-counter cycling. After each race (~f6000-9000 from
-- race start), post-race results appear (~500 frames), then the shop at
-- ~1000 frames after race end. Rather than trying to precisely detect the
-- shop state transition (which is fragile), we use a 10000-frame super-cycle:
--   phase_in_cycle 0-6500: racing (A held + steer)
--   phase_in_cycle 6500-8000: post-race auto-advance (A held, no steer)
--   phase_in_cycle 8000-10000: shop browsing (no A hold, wiggles + taps)

local RACE_START = 3000  -- first race begins around here
local CYCLE_LEN = 10000  -- frames per race+shop cycle

emu.addEventCallback(function()
  local inp = {}

  -- Title screen: tap A to start championship
  if f >= 600 and f < 606 then inp.a = true end

  -- Menu setup auto-advance: hold A from first tap through race start
  if f >= 607 and f < RACE_START then inp.a = true end

  if f >= RACE_START then
    local cycle_pos = (f - RACE_START) % CYCLE_LEN

    if cycle_pos < 6500 then
      -- === RACING PHASE ===
      -- Hold A (accelerate), periodic B taps (turbo/item use), and steer.
      inp.a = true
      -- Tap B every 600 frames for 6 frames to use items / turbo
      if (cycle_pos % 600) < 6 then inp.b = true end
      -- Steering: alternate left/right with varying patterns per cycle to
      -- maximise different track curve DSP-4 paths.
      local race_num = math.floor((f - RACE_START) / CYCLE_LEN)
      local steer_period = 400 + (race_num * 80) % 200  -- 400-580 frame periods
      local c = cycle_pos % steer_period
      local steer_width = 30 + (race_num * 7) % 20
      inp.left  = c < steer_width
      inp.right = c >= (steer_period / 2) and c < (steer_period / 2 + steer_width)

    elseif cycle_pos < 8000 then
      -- === POST-RACE RESULTS PHASE ===
      -- Hold A to auto-advance through results screens.
      inp.a = true

    else
      -- === SHOP BROWSING PHASE ===
      -- Do NOT hold A continuously — that would skip the shop.
      -- Instead, tap A periodically and browse with d-pad.
      local shop_f = cycle_pos - 8000  -- 0 to 2000

      -- Slow A taps: tap every 180 frames for 6 frames.
      -- This selects/buys items without exiting the shop too fast.
      if (shop_f % 180) < 6 then inp.a = true end

      -- Tap START once at the end to exit the shop (frame 1800-1806)
      if shop_f >= 1800 and shop_f < 1806 then inp.start = true end

      -- Browse categories and items with d-pad
      local browse = shop_f % 360
      if browse < 20 then inp.up = true
      elseif browse < 40 then inp.down = true
      elseif browse < 60 then inp.down = true
      elseif browse < 80 then inp.left = true
      elseif browse < 100 then inp.right = true
      elseif browse < 120 then inp.right = true
      end
    end
  end

  emu.setInput(inp, 0)
end, emu.eventType.inputPolled)

emu.addEventCallback(function()
  f = f + 1
  wram.on_frame(f)

  if f % 1000 == 0 then
    print("[championship] frame " .. f)
  end

  -- Periodic screenshots every 15000 frames (for debug / visual verification)
  if f % 15000 == 0 then
    local spath = string.gsub(out_path, "%.cdl$", "_f" .. f .. ".png")
    local h = io.open(spath, "wb")
    if h then h:write(emu.takeScreenshot()); h:close() end
  end

  -- Final screenshot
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
