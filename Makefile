# ============================================================
# Top Gear 3000 Recompilation — Makefile
# ============================================================
SHELL := /bin/bash

# --- Toolchain ---
ASAR    ?= asar
PYTHON  ?= python3
SHA1    ?= sha1sum
CXX     ?= c++
CXXFLAGS ?= -O2 -Wall

# --- Paths ---
SRC_DIR   := src/asm
BUILD_DIR := build
TOOLS_DIR := tools
BASEROM   := baserom/baserom.sfc
OUTPUT    := $(BUILD_DIR)/topgear3000.sfc

# --- ROM identity ---
EXPECTED_SHA1 := 058aadf1ee719cb9e0c7333e665797f990a6381d

.PHONY: all clean verify disasm check_baserom setup mcp dsp4-vectors

# -------------------------------------------------------
all: check_baserom $(OUTPUT) verify

# -------------------------------------------------------
# Verify baserom exists and has correct SHA-1
check_baserom:
	@if [ ! -f "$(BASEROM)" ]; then \
		echo "ERROR: $(BASEROM) not found."; \
		echo "Place your legally-owned Top Gear 3000 (USA).sfc at $(BASEROM)"; \
		exit 1; \
	fi
	@$(PYTHON) $(TOOLS_DIR)/verify_rom.py

# -------------------------------------------------------
# Ensure baserom is split into bank chunks for assembly
split_baserom: check_baserom
	@if [ ! -d "baserom/banks" ] || [ ! -f "baserom/banks/bank1F.bin" ]; then \
		echo "Splitting baserom into banks..."; \
		$(PYTHON) $(TOOLS_DIR)/split_rom.py; \
	fi

# -------------------------------------------------------
# Assemble the recompiled ROM using asar
$(OUTPUT): $(SRC_DIR)/main.asm check_baserom split_baserom
	@mkdir -p $(BUILD_DIR)
	$(ASAR) --no-title-check -I. $(SRC_DIR)/main.asm $(OUTPUT)
	@echo "Build complete: $(OUTPUT)"

# -------------------------------------------------------
# Verify the built ROM matches the original SHA-1
verify: $(OUTPUT)
	@echo "Verifying SHA-1..."
	@ACTUAL=$$($(SHA1) $(OUTPUT) | cut -d' ' -f1); \
	if [ "$$ACTUAL" = "$(EXPECTED_SHA1)" ]; then \
		echo "✅ SHA-1 matches! ROM is identical to original."; \
	else \
		echo "❌ SHA-1 MISMATCH:"; \
		echo "   Expected: $(EXPECTED_SHA1)"; \
		echo "   Got:      $$ACTUAL"; \
		exit 1; \
	fi

# -------------------------------------------------------
# Build the DSP-4 golden-vector harness (standalone Snes9x HLE reference)
$(BUILD_DIR)/dsp4_harness: $(TOOLS_DIR)/dsp4_ref/harness.cpp $(TOOLS_DIR)/dsp4_reference.cpp $(TOOLS_DIR)/dsp4_ref/dsp4_compat.h $(TOOLS_DIR)/dsp.h
	@mkdir -p $(BUILD_DIR)
	$(CXX) $(CXXFLAGS) -I$(TOOLS_DIR)/dsp4_ref -o $@ $(TOOLS_DIR)/dsp4_ref/harness.cpp $(TOOLS_DIR)/dsp4_reference.cpp
	@echo "DSP-4 harness built: $@"

# -------------------------------------------------------
# Regenerate DSP-4 golden vectors (Phase-1 math-parity oracle)
dsp4-vectors: $(BUILD_DIR)/dsp4_harness
	@mkdir -p $(BUILD_DIR)/dsp4_vectors
	$(BUILD_DIR)/dsp4_harness gen $(BUILD_DIR)/dsp4_vectors

# -------------------------------------------------------
# Run the disassembler to generate initial ASM scaffold
disasm: check_baserom
	@mkdir -p $(BUILD_DIR)
	$(PYTHON) $(TOOLS_DIR)/disasm65816.py $(BASEROM) $(SRC_DIR)
	@echo "Disassembly scaffold written to $(SRC_DIR)/"

# -------------------------------------------------------
# Install tools (asar, python deps)
setup:
	@bash scripts/setup_tools.sh

# -------------------------------------------------------
# Start the MCP server
mcp:
	$(PYTHON) mcp_server/server.py --port 9876

# -------------------------------------------------------
clean:
	@rm -rf $(BUILD_DIR)/*.sfc $(BUILD_DIR)/*.cdl $(BUILD_DIR)/*.log
	@echo "Cleaned build artifacts."
