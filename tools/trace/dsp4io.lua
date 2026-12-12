-- Top Gear 3000 Recomp — DSP-4 I/O stream recorder.
--
-- Why this exists: Phase 3 (the DSP-4 shim) is gated on reproducing the real
-- chip, but every vector in build/dsp4_vectors/ is *synthetic* — 7 of the 15
-- opcodes, with hand-built parameter blocks. They cannot say what the game
-- actually sends, and they say nothing about the six call sites that read a
--
--   $01:8869  $01:DF17  $01:E462  $02:CB89  $02:F13B  $02:F8D7
--
-- This records the real stream: every byte the CPU writes to and reads from the
-- DSP-4 window, in order. That is the ground truth a shim must match byte for
-- byte.
--
-- Byte order matters. The ROM talks to the DSP-4 with 16-bit `STA.l $308000`,
-- which the Snes9x-style HLE consumes as two DSP4SetByte calls (low byte at
-- $308000, high byte at $308001). The callback range therefore spans BOTH
-- bytes and every event records its own address, so the order is observed
-- rather than assumed.
--
-- PERFORMANCE. `emu.getState()` costs ~0.1 ms. A race generates ~230 DSP-4
-- accesses per frame, so capturing state on every event costs ~186 s over an
-- 8000-frame run — it times the script out. So:
--
--   * default: NO state. Records `E <frame> <dir> <addr> <value>` only.
--     This is the byte-exact parity oracle and costs almost nothing.
--   * TG_DSP4_STATE=<n>: also capture CPU state for the first n events.
--     Use a small n to attribute call sites; large n is slow by construction.
--
-- Output is flushed to disk in chunks so a long recording cannot exhaust
-- memory.
--
-- Artifact format:
--   # TG3000 DSP4 I/O v1
--   E <frame> <dir> <addr> <value>                 (no state)
--   E <frame> <dir> <addr> <value> <A> <X> <Y> <D> <PB> <PC> <DB>   (with state)
-- dir is W (CPU wrote) or R (CPU read).

local M = {}

M.out_path = os.getenv("TG_DSP4")               -- nil = recording disabled
M.name = os.getenv("TG_DSP4_NAME") or "unnamed"
M.state_events = tonumber(os.getenv("TG_DSP4_STATE") or "0") or 0

local DSP4_LO = 0x308000
local DSP4_HI = 0x308001

local CHUNK = 20000                             -- lines per disk flush
-- Hard cap on recorded events. Past it the stream is TRUNCATED and the file
-- ends with a `# TRUNCATED` trailer, so no reader can take a partial stream
-- for a complete one. The 2-player demo race makes ~2,900 events per frame,
-- so the default 4,000,000 covers only ~1,400 frames of it: raise it with
-- TG_DSP4_MAX when recording the attract demo (about 22 bytes per event).
local MAX_EVENTS = tonumber(os.getenv("TG_DSP4_MAX") or "4000000")

local buf = {}
local buf_n = 0
local fh = nil
local frame = 0
local n_write, n_read, n_state = 0, 0, 0
local closed = false
local cap_frame = nil                           -- frame at which the cap was hit

local function flush()
  if fh and buf_n > 0 then
    fh:write(table.concat(buf, "\n"))
    fh:write("\n")
    buf = {}
    buf_n = 0
  end
end

-- Only called for the first M.state_events events, so its cost stays bounded.
local function cpu_state()
  local ok, st = pcall(emu.getState)
  if not ok or type(st) ~= "table" then return "0000 0000 0000 0000 00 0000 00" end
  local function g(k) local v = st[k]; if type(v) == "number" then return v end return 0 end
  return string.format("%04X %04X %04X %04X %02X %04X %02X",
                       g("cpu.a") & 0xFFFF, g("cpu.x") & 0xFFFF, g("cpu.y") & 0xFFFF,
                       g("cpu.d") & 0xFFFF, g("cpu.k") & 0xFF,
                       g("cpu.pc") & 0xFFFF, g("cpu.dbr") & 0xFF)
end

local function record(dir, addr, value)
  if closed then return end
  if n_write + n_read > MAX_EVENTS then
    if not cap_frame then
      cap_frame = frame
      print(string.format("[dsp4] TRUNCATED: cap of %d events reached at frame %d; later frames are NOT recorded",
                          MAX_EVENTS, frame))
    end
    return
  end
  local line
  if n_write + n_read <= M.state_events then
    n_state = n_state + 1
    line = string.format("E %d %s %06X %02X %s",
                         frame, dir, addr, value & 0xFF, cpu_state())
  else
    line = string.format("E %d %s %06X %02X", frame, dir, addr, value & 0xFF)
  end
  buf_n = buf_n + 1
  buf[buf_n] = line
  if buf_n >= CHUNK then flush() end
end

local function on_write(addr, value)
  n_write = n_write + 1
  record("W", addr, value)
end

local function on_read(addr, value)
  n_read = n_read + 1
  record("R", addr, value)
end

function M.on_start()
  if not M.out_path then return end
  local ok, err = pcall(function()
    emu.addMemoryCallback(on_write, emu.callbackType.write, DSP4_LO, DSP4_HI)
    emu.addMemoryCallback(on_read,  emu.callbackType.read,  DSP4_LO, DSP4_HI)
  end)
  if not ok then
    print("[dsp4] addMemoryCallback failed: " .. tostring(err))
    M.out_path = nil
    return
  end
  fh = io.open(M.out_path, "w")
  if not fh then
    print("[dsp4] cannot open " .. tostring(M.out_path))
    M.out_path = nil
    return
  end
  fh:write("# TG3000 DSP4 I/O v1\n")
  fh:write("# recording " .. M.name .. "\n")
  fh:write("# window $30:8000-$30:8001; W = CPU write, R = CPU read\n")
  fh:write("# state captured for first " .. M.state_events .. " event(s)\n")
  fh:write("# E <frame> <dir> <addr> <value> [<A> <X> <Y> <D> <PB> <PC> <DB>]\n")
end

function M.on_frame(f)
  frame = f
end

function M.on_end(f)
  if not M.out_path or closed then return end
  frame = f
  flush()
  if cap_frame then
    fh:write(string.format("# TRUNCATED: cap of %d events reached at frame %d; frames after it are NOT recorded\n",
                           MAX_EVENTS, cap_frame))
  else
    fh:write(string.format("# complete: %d frames\n", f))
  end
  fh:close()
  closed = true
  print(string.format("[dsp4] wrote %s  %d events (%d writes, %d reads, %d with state)",
                      M.out_path, n_write + n_read, n_write, n_read, n_state))
  if cap_frame then
    print(string.format("[dsp4] WARNING: %s is a TRUNCATED stream (stopped at frame %d)",
                        M.out_path, cap_frame))
  end
end

return M
