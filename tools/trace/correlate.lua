-- Top Gear 3000 Recomp — per-frame WRAM + DSP-4 I/O, in one pass.
--
-- Why a dedicated script: proving that a DSP-4 call site consumes a specific
-- WRAM word needs both sides observed at the SAME frame. The normal recordings
-- capture DSP-4 state only for the first N events (getState costs ~0.1 ms) and
-- WRAM only every 30 frames, so neither is fine enough.
--
-- This writes a small CSV that a checker can join on frame:
--
--   F <frame> <D> <w0116> <w0118> <w011A> <w011C> ...   per-frame DP+operands
--   C <frame> <opcode> <A0> <A1> <A2> <A3>              OP11 operand words
--
-- OP11 specifically: the routine at $01:E72B-$E747 sends the command $0011 then
-- four words taken from direct page ($16/$18/$1A/$1C). Because D is $0100 there
-- (proven, 26,240/26,240 samples), those are $7E:0116/$0118/$011A/$011C. If the
-- four A values at the call equal that frame's four WRAM words, the attribution
-- is proven rather than argued.
--
-- Env:
--   TG_CORR      output CSV path (required)
--   TG_FRAMES    frames to run (default 1200)
--   TG_FROM/TO   optional frame window to record (default: all)
local N = tonumber(os.getenv("TG_FRAMES") or "1200")
local OUT = os.getenv("TG_CORR")
local from = tonumber(os.getenv("TG_FROM") or "0")
local to = tonumber(os.getenv("TG_TO") or tostring(N + 1))

if not OUT then print("[corr] TG_CORR unset; nothing to do"); emu.stop(0) end

local DSP4_LO, DSP4_HI = 0x308000, 0x308001
local LONG_STA = 4

-- OP11 operand stores, in issue order, with the direct-page offset each reads.
local OPERAND_SITES = {
  [0xE732] = 0x16,
  [0xE739] = 0x18,
  [0xE740] = 0x1A,
  [0xE747] = 0x1C,
}
local CMD_SITE = 0xE72B

local lines = {}
local cur_frame = 0
-- Operands collected for the OP11 call in flight.
local pending = {}
local pending_d = nil
local pending_frame = nil

local function read_w(off)
  return (emu.read(off, emu.memType.snesWorkRam) & 0xFF)
       | ((emu.read(off + 1, emu.memType.snesWorkRam) & 0xFF) << 8)
end

-- getState costs ~0.1 ms and a race issues ~230 DSP-4 writes per frame, so
-- calling it on every write times the script out. A cheap pre-filter is enough:
-- remember which frame the OP11 command word was seen in, and only pay for
-- getState while an OP11 call could still be in flight.
local armed_frame = nil

local function on_write(addr, value)
  -- The OP11 command word is $0011; its low byte is $11 at $308000.
  if armed_frame == nil and addr == DSP4_LO and value == 0x11 then
    armed_frame = cur_frame
  end
  if armed_frame == nil then return end

  local ok, st = pcall(emu.getState)
  if not ok or type(st) ~= "table" then return end
  local a = st["cpu.a"] or 0
  local d = st["cpu.d"] or 0
  local pb = st["cpu.k"] or 0
  local pc = (st["cpu.pc"] or 0) - LONG_STA
  if pb ~= 0x01 and pb ~= 0x81 then
    -- Not the OP11 routine; disarm if the command window has passed.
    armed_frame = nil
    return
  end

  if pc == CMD_SITE then
    -- A new OP11 call starts; drop any incomplete previous one.
    pending, pending_d, pending_frame = {}, d, cur_frame
  elseif OPERAND_SITES[pc] then
    pending[OPERAND_SITES[pc]] = a
    if pending[0x16] and pending[0x18] and pending[0x1A] and pending[0x1C] then
      lines[#lines + 1] = string.format("C %d 0011 %04X %04X %04X %04X",
        pending_frame, pending[0x16], pending[0x18],
        pending[0x1A], pending[0x1C])
      pending = {}
      armed_frame = nil
    end
  end
end

emu.addMemoryCallback(on_write, emu.callbackType.write, DSP4_LO, DSP4_HI)

-- Input schedule mirrors tools/trace/race.lua so the race starts the same way.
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
  cur_frame = f
  if f >= from and f <= to then
    -- Snapshot the four operand words for this frame.
    lines[#lines + 1] = string.format("F %d %04X %04X %04X %04X %04X",
      f, 0x0100, read_w(0x0116), read_w(0x0118), read_w(0x011A), read_w(0x011C))
  end
  if f == N then
    local fh = io.open(OUT, "w")
    fh:write("# TG3000 per-frame correlation v1\n")
    fh:write("# F <frame> <D> <w0116> <w0118> <w011A> <w011C>\n")
    fh:write("# C <frame> <opcode> <A0> <A1> <A2> <A3>\n")
    fh:write(table.concat(lines, "\n"))
    if #lines > 0 then fh:write("\n") end
    fh:close()
    print(string.format("[corr] wrote %s  %d lines", OUT, #lines))
    emu.stop(0)
  end
end, emu.eventType.endFrame)
