#!/usr/bin/env python3
"""
Top Gear 3000 Recomp — MCP Server
Bridges an AI model (Ollama / LM Studio / llama.cpp) to a SNES emulator
via the Model Context Protocol (MCP).

Supports two transports:
  --stdio   : stdio JSON-RPC (for Ollama, llama.cpp direct integration)
  --port N  : HTTP SSE on http://localhost:N/sse  (for LM Studio, web clients)

The server connects to bridge.lua running inside Mesen via TCP on port 9877.

Usage:
  python3 mcp_server/server.py --stdio
  python3 mcp_server/server.py --port 9876
"""

import asyncio
import json
import sys
import socket
import struct
import argparse
import logging
from typing import Any

logging.basicConfig(level=logging.INFO, stream=sys.stderr)
log = logging.getLogger("tg3000-mcp")

BRIDGE_HOST = "127.0.0.1"
BRIDGE_PORT = 9877

# ─── Lua Bridge Communication ────────────────────────────────────────────────

class EmulatorBridge:
    """Thin TCP client to the bridge.lua running inside Mesen."""

    def __init__(self, host=BRIDGE_HOST, port=BRIDGE_PORT):
        self.host = host
        self.port = port

    def _send(self, cmd: dict) -> dict:
        try:
            with socket.create_connection((self.host, self.port), timeout=5) as s:
                payload = json.dumps(cmd).encode() + b"\n"
                s.sendall(payload)
                response = b""
                while True:
                    chunk = s.recv(4096)
                    if not chunk:
                        break
                    response += chunk
                    if b"\n" in response:
                        break
            return json.loads(response.strip())
        except (ConnectionRefusedError, TimeoutError) as e:
            return {"error": f"Bridge not reachable: {e}. Is Mesen running bridge.lua?"}
        except Exception as e:
            return {"error": str(e)}

    def call(self, method: str, **kwargs) -> dict:
        return self._send({"method": method, "params": kwargs})


bridge = EmulatorBridge()


# ─── Tool Definitions ─────────────────────────────────────────────────────────

TOOLS = [
    # Emulator control
    {
        "name": "emu_reset",
        "description": "Soft-reset the SNES (equivalent to pressing the reset button).",
        "inputSchema": {"type": "object", "properties": {}, "required": []}
    },
    {
        "name": "emu_pause",
        "description": "Pause emulation.",
        "inputSchema": {"type": "object", "properties": {}, "required": []}
    },
    {
        "name": "emu_resume",
        "description": "Resume emulation from a paused state.",
        "inputSchema": {"type": "object", "properties": {}, "required": []}
    },
    {
        "name": "emu_step_frame",
        "description": "Advance emulation by exactly N frames (1 frame = ~16.7ms at 60fps).",
        "inputSchema": {
            "type": "object",
            "properties": {"frames": {"type": "integer", "default": 1, "minimum": 1, "maximum": 3600}},
            "required": []
        }
    },
    {
        "name": "emu_step_cpu",
        "description": "Execute exactly N 65816 CPU instructions then pause.",
        "inputSchema": {
            "type": "object",
            "properties": {"steps": {"type": "integer", "default": 1, "minimum": 1}},
            "required": []
        }
    },
    {
        "name": "emu_get_state",
        "description": "Get the current CPU register state: A, X, Y, S (stack), D (direct page), DB (data bank), PB (program bank), PC, and P (status flags: N V M X D I Z C).",
        "inputSchema": {"type": "object", "properties": {}, "required": []}
    },
    {
        "name": "emu_screenshot",
        "description": "Capture the current framebuffer as a base64-encoded PNG.",
        "inputSchema": {"type": "object", "properties": {}, "required": []}
    },
    # Memory
    {
        "name": "mem_read_byte",
        "description": "Read a single byte from a 24-bit CPU address (bank * 0x10000 + addr).",
        "inputSchema": {
            "type": "object",
            "properties": {"address": {"type": "integer", "description": "24-bit CPU address (e.g. 0x7E0010 for WRAM offset $0010)"}},
            "required": ["address"]
        }
    },
    {
        "name": "mem_read_word",
        "description": "Read a 16-bit little-endian word from a 24-bit CPU address.",
        "inputSchema": {
            "type": "object",
            "properties": {"address": {"type": "integer"}},
            "required": ["address"]
        }
    },
    {
        "name": "mem_read_range",
        "description": "Read N bytes starting from a 24-bit CPU address. Returns hex string.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "address": {"type": "integer"},
                "length":  {"type": "integer", "minimum": 1, "maximum": 4096}
            },
            "required": ["address", "length"]
        }
    },
    {
        "name": "mem_write_byte",
        "description": "Write a single byte to a 24-bit CPU address (useful for patching/testing).",
        "inputSchema": {
            "type": "object",
            "properties": {
                "address": {"type": "integer"},
                "value":   {"type": "integer", "minimum": 0, "maximum": 255}
            },
            "required": ["address", "value"]
        }
    },
    {
        "name": "mem_read_wram",
        "description": "Read N bytes from WRAM starting at WRAM offset (0x000000–0x01FFFF). Equivalent to CPU address 0x7E0000 + offset.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "offset": {"type": "integer", "minimum": 0, "maximum": 0x1FFFF},
                "length": {"type": "integer", "minimum": 1, "maximum": 4096}
            },
            "required": ["offset", "length"]
        }
    },
    {
        "name": "mem_search",
        "description": "Search WRAM ($7E:0000–$7F:FFFF) for a byte pattern. Returns list of WRAM offsets.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "pattern": {"type": "array", "items": {"type": "integer"}, "minItems": 1, "maxItems": 32}
            },
            "required": ["pattern"]
        }
    },
    # Disassembly
    {
        "name": "disasm_at",
        "description": "Disassemble N 65816 instructions starting at a 24-bit CPU address.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "address": {"type": "integer"},
                "count":   {"type": "integer", "default": 20, "minimum": 1, "maximum": 200}
            },
            "required": ["address"]
        }
    },
    {
        "name": "disasm_function",
        "description": "Disassemble from a 24-bit CPU address until RTS/RTL/RTI/STP. Returns annotated assembly text.",
        "inputSchema": {
            "type": "object",
            "properties": {"address": {"type": "integer"}},
            "required": ["address"]
        }
    },
    # Breakpoints
    {
        "name": "cpu_add_breakpoint",
        "description": "Add a CPU breakpoint. type: 'execute', 'read', 'write'.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "address": {"type": "integer"},
                "type":    {"type": "string", "enum": ["execute", "read", "write"]}
            },
            "required": ["address", "type"]
        }
    },
    {
        "name": "cpu_remove_breakpoint",
        "description": "Remove a breakpoint by ID (returned from cpu_add_breakpoint).",
        "inputSchema": {
            "type": "object",
            "properties": {"id": {"type": "integer"}},
            "required": ["id"]
        }
    },
    # Input
    {
        "name": "input_press",
        "description": "Hold controller buttons for N frames. Buttons: up/down/left/right/a/b/x/y/l/r/start/select.",
        "inputSchema": {
            "type": "object",
            "properties": {
                "buttons": {"type": "array", "items": {"type": "string"}},
                "frames":  {"type": "integer", "default": 1, "minimum": 1}
            },
            "required": ["buttons"]
        }
    },
    {
        "name": "input_tap",
        "description": "Tap a single button for 1 frame.",
        "inputSchema": {
            "type": "object",
            "properties": {"button": {"type": "string"}},
            "required": ["button"]
        }
    },
    # DSP-4
    {
        "name": "dsp4_read_dr",
        "description": "Read the DSP-4 Data Register at CPU $00:$3001.",
        "inputSchema": {"type": "object", "properties": {}, "required": []}
    },
    {
        "name": "dsp4_read_sr",
        "description": "Read the DSP-4 Status Register at CPU $00:$3002. Bit 7 = busy.",
        "inputSchema": {"type": "object", "properties": {}, "required": []}
    },
    {
        "name": "dsp4_trace_enable",
        "description": "Start logging all DSP-4 reads/writes to a file.",
        "inputSchema": {
            "type": "object",
            "properties": {"path": {"type": "string"}},
            "required": ["path"]
        }
    },
]


# ─── Tool Dispatch ────────────────────────────────────────────────────────────

def dispatch_tool(name: str, args: dict) -> str:
    """Call the bridge and format result as text."""

    # Shortcut: mem_read_wram → mem_read_range on $7E:xxxx
    if name == "mem_read_wram":
        offset = args.get("offset", 0)
        args = {"address": 0x7E0000 + offset, "length": args.get("length", 16)}
        name = "mem_read_range"

    result = bridge.call(name, **args)

    if "error" in result:
        return f"❌ Error: {result['error']}"

    # Pretty format
    if name == "emu_get_state":
        regs = result.get("registers", {})
        flags = result.get("flags", {})
        lines = [f"CPU Registers:"]
        for r, v in regs.items():
            lines.append(f"  {r}: ${v:04X}" if isinstance(v, int) else f"  {r}: {v}")
        lines.append(f"Flags: " + " ".join(f"{k}={v}" for k, v in flags.items()))
        return "\n".join(lines)

    if name == "mem_read_range":
        addr = args.get("address", 0)
        data = result.get("data", [])
        lines = []
        for i in range(0, len(data), 16):
            chunk = data[i:i+16]
            hex_str = " ".join(f"{b:02X}" for b in chunk)
            asc_str = "".join(chr(b) if 32 <= b < 127 else "." for b in chunk)
            lines.append(f"  ${addr+i:06X}: {hex_str:<48}  {asc_str}")
        return "\n".join(lines) if lines else "(empty)"

    if name == "disasm_at" or name == "disasm_function":
        lines = result.get("lines", [])
        return "\n".join(lines) if lines else "(no output)"

    return json.dumps(result, indent=2)


# ─── MCP Protocol Handler ─────────────────────────────────────────────────────

def handle_request(req: dict) -> dict:
    method = req.get("method", "")
    req_id = req.get("id")
    params = req.get("params", {})

    if method == "initialize":
        return {
            "jsonrpc": "2.0", "id": req_id,
            "result": {
                "protocolVersion": "2024-11-05",
                "capabilities": {"tools": {}},
                "serverInfo": {"name": "topgear3000-mcp", "version": "0.1.0"}
            }
        }

    if method == "tools/list":
        return {"jsonrpc": "2.0", "id": req_id, "result": {"tools": TOOLS}}

    if method == "tools/call":
        tool_name = params.get("name", "")
        tool_args = params.get("arguments", {})
        log.info(f"Tool call: {tool_name}({tool_args})")
        content_text = dispatch_tool(tool_name, tool_args)
        return {
            "jsonrpc": "2.0", "id": req_id,
            "result": {
                "content": [{"type": "text", "text": content_text}],
                "isError": content_text.startswith("❌")
            }
        }

    return {"jsonrpc": "2.0", "id": req_id, "error": {"code": -32601, "message": f"Method not found: {method}"}}


# ─── Transport: stdio ─────────────────────────────────────────────────────────

def run_stdio():
    log.info("MCP server running on stdio")
    for line in sys.stdin:
        line = line.strip()
        if not line:
            continue
        try:
            req = json.loads(line)
            resp = handle_request(req)
            print(json.dumps(resp), flush=True)
        except json.JSONDecodeError as e:
            print(json.dumps({"jsonrpc": "2.0", "id": None, "error": {"code": -32700, "message": f"Parse error: {e}"}}), flush=True)


# ─── Transport: HTTP SSE ──────────────────────────────────────────────────────

async def run_http(port: int):
    try:
        from aiohttp import web
    except ImportError:
        log.error("aiohttp not installed. Run: pip install aiohttp")
        sys.exit(1)

    async def handle_sse(request):
        resp = web.StreamResponse(headers={"Content-Type": "text/event-stream", "Cache-Control": "no-cache", "Access-Control-Allow-Origin": "*"})
        await resp.prepare(request)

        async def send_event(data: str):
            await resp.write(f"data: {data}\n\n".encode())

        # Read JSON-RPC from query param or POST body in SSE session
        async for msg in request.content:
            try:
                req = json.loads(msg)
                result = handle_request(req)
                await send_event(json.dumps(result))
            except Exception as e:
                await send_event(json.dumps({"error": str(e)}))

        return resp

    async def handle_post(request):
        try:
            req = await request.json()
            resp_data = handle_request(req)
            return web.json_response(resp_data, headers={"Access-Control-Allow-Origin": "*"})
        except Exception as e:
            return web.json_response({"error": str(e)}, status=400)

    app = web.Application()
    app.router.add_get("/sse", handle_sse)
    app.router.add_post("/mcp", handle_post)

    log.info(f"MCP server listening on http://localhost:{port}/sse (SSE) and http://localhost:{port}/mcp (POST)")
    runner = web.AppRunner(app)
    await runner.setup()
    site = web.TCPSite(runner, "0.0.0.0", port)
    await site.start()
    await asyncio.Event().wait()


# ─── Entry Point ─────────────────────────────────────────────────────────────

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Top Gear 3000 MCP Server")
    group = parser.add_mutually_exclusive_group(required=True)
    group.add_argument("--stdio", action="store_true", help="Run in stdio mode")
    group.add_argument("--port", type=int, help="Run HTTP SSE on this port")
    args = parser.parse_args()

    if args.stdio:
        run_stdio()
    else:
        asyncio.run(run_http(args.port))
