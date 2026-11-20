#!/bin/bash
# ============================================================
# Top Gear 3000 Recomp — Tool Setup Script
# Installs: asar assembler, Python deps, optional mcp-snes
# ============================================================
set -e

echo "=== Top Gear 3000 Recomp — Tool Setup ==="
echo ""

# ---- Detect OS ----
OS="$(uname -s)"

# ---- Python dependencies ----
echo "→ Installing Python dependencies..."
pip3 install --upgrade pip -q
pip3 install aiohttp -q
echo "  ✅ Python deps installed"

# ---- asar assembler ----
echo ""
echo "→ Checking for asar..."
if command -v asar &>/dev/null; then
    echo "  ✅ asar found: $(asar --version 2>/dev/null || asar -v)"
else
    echo "  ⚠️  asar not found. Installing..."
    if [[ "$OS" == "Darwin" ]]; then
        if command -v brew &>/dev/null; then
            # asar isn't in homebrew but we can point to GitHub releases
            echo "  → Download asar from: https://github.com/RPGHacker/asar/releases"
            echo "  → Or build from source:"
            echo "       git clone https://github.com/RPGHacker/asar && cd asar/src && cmake . && make"
        fi
    elif [[ "$OS" == "Linux" ]]; then
        echo "  → sudo apt install asar  OR  build from source"
    fi
    echo ""
    echo "  After installing asar, re-run this script to verify."
fi

# ---- Node.js / mcp-snes (optional) ----
echo ""
echo "→ Checking for Node.js (optional, for mcp-snes)..."
if command -v node &>/dev/null; then
    echo "  ✅ Node.js found: $(node --version)"
    echo "  → To install mcp-snes: npm install -g mcp-snes"
else
    echo "  ⚠️  Node.js not found (optional — only needed for mcp-snes)."
    echo "  → Install from: https://nodejs.org"
fi

# ---- Mesen ----
echo ""
echo "→ Mesen SNES Emulator (required for MCP bridge):"
if [[ "$OS" == "Darwin" ]]; then
    echo "  brew install --cask mesen  OR  https://www.mesen.ca"
else
    echo "  Download from: https://www.mesen.ca  OR  https://github.com/SourMesen/Mesen2"
fi

echo ""
echo "=== Setup complete. Next steps ==="
echo "1. Place your ROM: cp 'Top Gear 3000 (USA).sfc' baserom/baserom.sfc"
echo "2. Verify ROM:     python3 tools/verify_rom.py"
echo "3. Run disasm:     make disasm"
echo "4. Start MCP:      make mcp"
echo ""
