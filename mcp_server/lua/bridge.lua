-- ============================================================
-- Top Gear 3000 Recomp — Mesen Lua Bridge
-- Load this via Mesen → Tools → Script Window → Run
--
-- Listens on TCP port 9877 for JSON commands from server.py.
-- Translates them to Mesen's Lua API calls and returns results.
-- ============================================================

local socket = require("socket")
local json   = require("json")   -- Mesen bundles a json lib

local LISTEN_PORT = 9877
local server = assert(socket.bind("127.0.0.1", LISTEN_PORT))
server:settimeout(0)  -- non-blocking accept
print("[MCP Bridge] Listening on :" .. LISTEN_PORT)

-- ── Pending connections ───────────────────────────────────────
local clients = {}
local dsp4_trace_file = nil

-- ── Dispatch ─────────────────────────────────────────────────
local function dispatch(method, params)
    params = params or {}

    -- Emulator control
    if method == "emu_reset" then
        emu.reset()
        return {ok = true}

    elseif method == "emu_pause" then
        emu.pause()
        return {ok = true}

    elseif method == "emu_resume" then
        emu.resume()
        return {ok = true}

    elseif method == "emu_step_frame" then
        local n = params.frames or 1
        for i = 1, n do emu.step() end
        return {ok = true, frames = n}

    elseif method == "emu_step_cpu" then
        local n = params.steps or 1
        for i = 1, n do emu.step("cpu") end
        return {ok = true, steps = n}

    elseif method == "emu_get_state" then
        local cpu = emu.getState().cpu
        return {
            registers = {
                A  = cpu.a,
                X  = cpu.x,
                Y  = cpu.y,
                S  = cpu.sp,
                D  = cpu.d,
                DB = cpu.db,
                PB = cpu.k,
                PC = cpu.pc
            },
            flags = {
                N = (cpu.ps >> 7) & 1,
                V = (cpu.ps >> 6) & 1,
                M = (cpu.ps >> 5) & 1,
                X = (cpu.ps >> 4) & 1,
                D = (cpu.ps >> 3) & 1,
                I = (cpu.ps >> 2) & 1,
                Z = (cpu.ps >> 1) & 1,
                C = (cpu.ps >> 0) & 1,
            }
        }

    -- Memory
    elseif method == "mem_read_byte" then
        local addr = params.address or 0
        return {value = emu.read(addr, emu.memType.cpu)}

    elseif method == "mem_read_word" then
        local addr = params.address or 0
        local lo = emu.read(addr,   emu.memType.cpu)
        local hi = emu.read(addr+1, emu.memType.cpu)
        return {value = lo | (hi << 8)}

    elseif method == "mem_read_range" then
        local addr = params.address or 0
        local len  = params.length  or 16
        local data = {}
        for i = 0, len-1 do
            data[i+1] = emu.read(addr + i, emu.memType.cpu)
        end
        return {data = data}

    elseif method == "mem_write_byte" then
        emu.write(params.address, params.value, emu.memType.cpu)
        return {ok = true}

    elseif method == "mem_search" then
        local pattern = params.pattern or {}
        local plen = #pattern
        local results = {}
        -- Search WRAM ($7E:0000 - $7F:FFFF)
        for offset = 0, 0x1FFFF - plen do
            local match = true
            for j = 1, plen do
                if emu.read(0x7E0000 + offset + j - 1, emu.memType.cpu) ~= pattern[j] then
                    match = false
                    break
                end
            end
            if match then
                results[#results+1] = offset
                if #results >= 100 then break end
            end
        end
        return {results = results}

    -- Disassembly
    elseif method == "disasm_at" then
        local addr  = params.address or 0
        local count = params.count   or 20
        local lines = {}
        for i = 1, count do
            local info = emu.disassemble(addr)
            if not info then break end
            lines[#lines+1] = string.format("$%06X  %s", addr, info.text)
            addr = addr + info.length
        end
        return {lines = lines}

    elseif method == "disasm_function" then
        local addr  = params.address or 0
        local lines = {}
        local stop_ops = {["RTS"]=true,["RTL"]=true,["RTI"]=true,["STP"]=true,["BRK"]=true}
        for _ = 1, 500 do
            local info = emu.disassemble(addr)
            if not info then break end
            lines[#lines+1] = string.format("$%06X  %s", addr, info.text)
            local mnem = info.text:match("^(%u+)")
            if stop_ops[mnem] then break end
            addr = addr + info.length
        end
        return {lines = lines}

    -- Breakpoints
    elseif method == "cpu_add_breakpoint" then
        local bpType = emu.breakpointType.execute
        if params.type == "read"  then bpType = emu.breakpointType.read  end
        if params.type == "write" then bpType = emu.breakpointType.write end
        local id = emu.addBreakpoint({
            address   = params.address,
            addressEnd = params.address,
            type      = bpType,
            enabled   = true,
            cpuType   = emu.cpuType.snes
        })
        return {id = id}

    elseif method == "cpu_remove_breakpoint" then
        emu.removeBreakpoint(params.id)
        return {ok = true}

    -- Input
    elseif method == "input_press" then
        local buttons = params.buttons or {}
        local frames  = params.frames  or 1
        local mask = 0
        local btn_map = {
            up=0x0800, down=0x0400, left=0x0200, right=0x0100,
            a=0x0080,  b=0x8000,    x=0x0040,    y=0x4000,
            l=0x0020,  r=0x0010,    start=0x1000, select=0x2000
        }
        for _, b in ipairs(buttons) do
            mask = mask | (btn_map[b] or 0)
        end
        for i = 1, frames do
            emu.setInput(0, {value = mask})
            emu.step()
        end
        emu.setInput(0, {value = 0})
        return {ok = true}

    elseif method == "input_tap" then
        local btn_map = {
            up=0x0800, down=0x0400, left=0x0200, right=0x0100,
            a=0x0080,  b=0x8000,    x=0x0040,    y=0x4000,
            l=0x0020,  r=0x0010,    start=0x1000, select=0x2000
        }
        local mask = btn_map[params.button] or 0
        emu.setInput(0, {value = mask})
        emu.step()
        emu.setInput(0, {value = 0})
        return {ok = true}

    -- DSP-4
    elseif method == "dsp4_read_dr" then
        return {value = emu.read(0x003001, emu.memType.cpu)}

    elseif method == "dsp4_read_sr" then
        return {value = emu.read(0x003002, emu.memType.cpu)}

    elseif method == "dsp4_trace_enable" then
        dsp4_trace_file = io.open(params.path, "w")
        if dsp4_trace_file then
            dsp4_trace_file:write("# DSP-4 Trace Log — Top Gear 3000\n")
            dsp4_trace_file:write("# Format: FRAME TYPE ADDRESS VALUE\n")
        end
        return {ok = true, path = params.path}

    else
        return {error = "Unknown method: " .. tostring(method)}
    end
end

-- ── DSP-4 write trace callback ────────────────────────────────
emu.addMemoryCallback(function(addr, value)
    if dsp4_trace_file then
        local frame = emu.getState().ppu.frameCount
        dsp4_trace_file:write(string.format("%d WRITE $%04X $%02X\n", frame, addr, value))
        dsp4_trace_file:flush()
    end
end, emu.callbackType.cpuWrite, 0x3000, 0x3001)

emu.addMemoryCallback(function(addr, value)
    if dsp4_trace_file then
        local frame = emu.getState().ppu.frameCount
        dsp4_trace_file:write(string.format("%d READ  $%04X $%02X\n", frame, addr, value))
        dsp4_trace_file:flush()
    end
end, emu.callbackType.cpuRead, 0x3000, 0x3001)

-- ── Main frame loop ───────────────────────────────────────────
emu.addEventCallback(function()
    -- Accept new connections
    local client = server:accept()
    if client then
        client:settimeout(0)
        clients[#clients+1] = client
        print("[MCP Bridge] Client connected")
    end

    -- Service existing clients
    local alive = {}
    for _, c in ipairs(clients) do
        local line, err = c:receive("*l")
        if line then
            local ok, req = pcall(json.decode, line)
            local resp
            if ok and req then
                local method = req.method or ""
                local params = req.params or {}
                local ok2, result = pcall(dispatch, method, params)
                if ok2 then
                    resp = json.encode(result)
                else
                    resp = json.encode({error = tostring(result)})
                end
            else
                resp = json.encode({error = "JSON parse error"})
            end
            c:send(resp .. "\n")
            alive[#alive+1] = c
        elseif err == "timeout" then
            alive[#alive+1] = c  -- keep alive, no data yet
        else
            print("[MCP Bridge] Client disconnected: " .. tostring(err))
            c:close()
        end
    end
    clients = alive
end, emu.eventType.endFrame)
