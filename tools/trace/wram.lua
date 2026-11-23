-- Top Gear 3000 Recomp — WRAM state sampler.
-- Records what the game actually writes to work RAM during a headless run:
--   * per-byte write counts + read counts + last-write clocks (core counters)
--   * low-page snapshots ($7E:0000-$7E:07FF) every TG_SNAP frames
--   * one final full-WRAM value dump
--
-- Loaded by the recording scripts (cdl.lua / race.lua / twoplayer.lua) with
--   local wram = dofile(... "wram.lua")   -- see TG_WRAM below
-- and driven via three hooks; with TG_WRAM unset all hooks are no-ops:
--   wram.on_frame(frame)   -- call once per endFrame, BEFORE emu.stop()
--   wram.on_end(frame)     -- call after the last frame, before emu.stop()
--   wram.err              -- error strings from the arg-order probe (nil if ok)
--
-- Output artifact (little-endian, written by on_end):
--   header:  magic "TGWRAM" (6B) | version u32 | frames u32 | snap interval u32
--            | snap count u32 | flags u32 (bit0: counters are (memType,counterType))
--            | name string (pascal: u8 len + bytes, max 31)
--   writeCount u32[131072] | lastWriteClock u64[131072] | readCount u32[131072]
--   final WRAM values (131072B)
--   snapshots: (frame u32 + 2048B low page) * snap count
-- Layout note: all arrays are 0-indexed by WRAM offset — entry N is $7E:N.
-- Counters are never reset by this script, so they cover power-on → dump.
--
-- Mesen 2 quirk (see tools/wramcheck.py): the published source binds
-- emu.getAccessCounters(counterType, memoryType), but the installed macOS
-- build reads them swapped. on_start probes both orders and records in
-- `flags` which one worked, so a fixed future build is detected, not silent.

local M = {}

local WRAM_SIZE   = 131072          -- $7E:0000-$7F:FFFF
local LOW_PAGE    = 2048            -- $7E:0000-$7E:07FF snapshot window
local MAGIC       = "TGWRAM"
local VERSION     = 1

M.out_path  = os.getenv("TG_WRAM")      -- nil = sampling disabled
M.name      = os.getenv("TG_WRAM_NAME") or "unnamed"
M.snap_every = tonumber(os.getenv("TG_SNAP") or "30")

-- state
local f               = 0     -- frames seen
local snaps           = {}   -- array of {frame, data(2048B string)}
local arg_order       = nil   -- "src" | "swapped" | nil (probed on first frame)
local err_msgs        = {}

local function fail(msg)
  err_msgs[#err_msgs+1] = msg
  print("[wram] " .. msg)
end

-- Try both getAccessCounters argument orders; remember which works.
-- Returns "src", "swapped", or nil (both failed -> sampling disabled).
local function probe_arg_order()
  local WC = emu.counterType.writeCount
  local WR = emu.memType.snesWorkRam
  local ok, res = pcall(emu.getAccessCounters, WC, WR)     -- published order
  if ok and type(res) == "table" and #res >= WRAM_SIZE - 1 then return "src" end
  ok, res = pcall(emu.getAccessCounters, WR, WC)           -- installed build's order
  if ok and type(res) == "table" and #res >= WRAM_SIZE - 1 then return "swapped" end
  return nil
end

local function get_counters(order, counter_type)
  if order == "src"     then return emu.getAccessCounters(counter_type, emu.memType.snesWorkRam) end
  if order == "swapped" then return emu.getAccessCounters(emu.memType.snesWorkRam, counter_type) end
  return nil
end

local function read_low_page()
  -- 2048 individual emu.read calls; measured acceptable every 30 frames.
  -- NOTE: emu.read takes the OFFSET within the memory type, not the CPU
  -- address (0x7E0000+i reads past the end of the 128K array and returns 0).
  local out = {}
  for i = 0, LOW_PAGE - 1 do out[#out+1] = string.char(emu.read(i, emu.memType.snesWorkRam) & 0xFF) end
  return table.concat(out)
end

-- u32/u64 little-endian packers
local function u32(v)
  return string.char(v & 0xFF, (v >> 8) & 0xFF, (v >> 16) & 0xFF, (v >> 24) & 0xFF)
end
local function u64(v)
  return u32(v & 0xFFFFFFFF) .. u32(v // 4294967296)
end

-- Serialize a 0-indexed Lua table of integers into LE bytes, n entries.
local function pack_counters(tbl, n, entry_bytes)
  local parts = {}
  local pack = entry_bytes == 8 and u64 or u32
  for i = 0, n - 1 do
    parts[#parts+1] = pack(tbl[i] or 0)
  end
  return table.concat(parts)
end

local function write_artifact()
  local fh = io.open(M.out_path, "wb")
  if not fh then fail("cannot open " .. tostring(M.out_path)); return end

  local name = M.name:sub(1, 31)
  local header = MAGIC
    .. u32(VERSION)
    .. u32(f)
    .. u32(M.snap_every)
    .. u32(#snaps)
    .. u32(arg_order == "swapped" and 1 or 0)
    .. string.char(#name) .. name

  local write_counts = get_counters(arg_order, emu.counterType.writeCount)
  local last_write   = get_counters(arg_order, emu.counterType.lastWriteClock)
  local read_counts  = get_counters(arg_order, emu.counterType.readCount)

  local parts = { header }
  parts[#parts+1] = pack_counters(write_counts, WRAM_SIZE, 4)
  parts[#parts+1] = pack_counters(last_write,   WRAM_SIZE, 8)
  parts[#parts+1] = pack_counters(read_counts,  WRAM_SIZE, 4)

  -- final full-WRAM value dump: 131072 individual reads (offset form)
  local val = {}
  for i = 0, WRAM_SIZE - 1 do val[#val+1] = string.char(emu.read(i, emu.memType.snesWorkRam) & 0xFF) end
  parts[#parts+1] = table.concat(val)

  for _, s in ipairs(snaps) do
    parts[#parts+1] = u32(s.frame) .. s.data
  end

  fh:write(table.concat(parts))
  fh:close()
  print("[wram] wrote " .. M.out_path .. "  frames=" .. f .. " snaps=" .. #snaps
        .. " order=" .. tostring(arg_order))
end

-- ── hooks ───────────────────────────────────────────────────────
function M.on_frame(frame)
  if not M.out_path then return end
  f = frame
  if not arg_order then
    arg_order = probe_arg_order()
    if not arg_order then
      fail("getAccessCounters failed in BOTH argument orders — sampling disabled")
      M.out_path = nil
      return
    end
  end
  if frame % M.snap_every == 0 then
    snaps[#snaps+1] = { frame = frame, data = read_low_page() }
  end
end

function M.on_end(frame)
  if not M.out_path then return end
  f = frame
  write_artifact()
end

M.err = function() return table.concat(err_msgs, "; ") end

return M
