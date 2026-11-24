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

.PHONY: all clean verify disasm check_baserom setup mcp dsp4-vectors recomp recomp-check codemap trace trace-check trace-honest eval wram-check check-cites

# -------------------------------------------------------
all: check_baserom $(OUTPUT) verify check-cites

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
# Byte-exactness gate for recompiled source slices.
# Every slice must still reassemble to the exact ROM bytes; the full-ROM
# SHA-1 gate is `make verify`. Add a slice here when its source lands.
# The gate, in two halves. Every slice the build includes must reassemble to
# the ROM bytes it replaced, and every committed slice must equal what the map
# would emit today - otherwise the scored map and the shipped source diverge.
recomp-check: check_baserom
	@set -eo pipefail; for slice in "8000 80A0 init.asm" "80A0 8373 subroutines.asm" "8373 8807 ppu_dma_render.asm" "8807 89DB interrupts.asm" "89DB FFC0 engine.asm"; do \
		set -- $$slice; start=$${1}; end=$${2}; file=$${3}; \
		echo "--- bank 00:$$start-$$end ($$file)"; \
		$(PYTHON) $(TOOLS_DIR)/recomp.py --bank 00 --start $$start --end $$end \
			--seed $$start:16/16 --trace-seeds --auto-seeds --traced-runs \
			--verify --check $(SRC_DIR)/bank00/$$file | tail -2; \
	done
	@echo "--- whole-bank slices (tools/bankmap.py)"
	@$(PYTHON) $(TOOLS_DIR)/bankmap.py --no-write --quiet --emit-check
	@echo "--- the shipped source against the execution trace"
	@test -n "$$(ls build/trace/*.cdl 2>/dev/null)" || { echo "no trace recorded; run make trace"; exit 1; }
	@$(PYTHON) $(TOOLS_DIR)/tracecheck.py build/trace/*.cdl --shipped

# -------------------------------------------------------
# Documentation citations: every `file.asm:line` reference in the docs must
# point at a real decoded source line in src/asm/. Run as part of `make all`.
check-cites:
	@$(PYTHON) $(TOOLS_DIR)/checkcites.py

# -------------------------------------------------------
# Rebuild the whole-ROM code map and re-emit every bank slice.
# The map is derived: descent from vectors and call sites, so this regenerates
# src/asm/bankNN/bankNN_code.asm and proves each one byte-exact.
codemap: check_baserom
	$(PYTHON) $(TOOLS_DIR)/bankmap.py --emit all --force
	@$(MAKE) --no-print-directory verify

# -------------------------------------------------------
# Ground truth from a real emulator run (Mesen 2, headless).
#   make trace        record build/trace/*.cdl and refresh data/trace_seeds.txt
#   make trace-check  how much executed code the map covers, and where it is wrong
#   make wram-check   record, then score docs/memory_map/wram_map.md against WRAM writes
trace: check_baserom
	$(TOOLS_DIR)/trace/record.sh
	$(PYTHON) $(TOOLS_DIR)/tracecheck.py build/trace/*.cdl --export data/trace_seeds.txt
	$(PYTHON) $(TOOLS_DIR)/tracecheck.py build/trace/*.cdl --export-widths data/trace_widths.txt

trace-check: check_baserom
	$(PYTHON) $(TOOLS_DIR)/tracecheck.py build/trace/*.cdl
	@echo "--- the source that ships"
	@$(PYTHON) $(TOOLS_DIR)/tracecheck.py build/trace/*.cdl --shipped

# Out-of-sample: rebuild the map without each bank's trace input and score that
# bank. This is the figure to quote; the in-sample 100% is guaranteed by
# construction.
trace-honest: check_baserom
	$(PYTHON) $(TOOLS_DIR)/tracecheck.py build/trace/*.cdl --leave-one-out

# WRAM activity: gzip the raw .wram artifacts into the committed data/trace_wram/
# folder and score every wram_map.md row against them. Only the four recordings
# record.sh produces are scored; leftovers from earlier experiments (build/trace
# also holds a `smoke` run) are deliberately not pulled in.
wram-check: trace
	@mkdir -p data/trace_wram
	@for n in attract menus_race race shop twoplayer; do \
		test -f build/trace/$$n.wram || { echo "missing build/trace/$$n.wram; run make trace"; exit 1; }; \
		gzip -9 -c build/trace/$$n.wram > data/trace_wram/$$n.wram.gz; \
	done
	@$(PYTHON) $(TOOLS_DIR)/wramcheck.py data/trace_wram/attract.wram.gz data/trace_wram/menus_race.wram.gz data/trace_wram/race.wram.gz data/trace_wram/shop.wram.gz data/trace_wram/twoplayer.wram.gz --map docs/memory_map/wram_map.md --export data/wram_activity.txt --regions

# Score the map against bank $00's independently-written reference decode.
# Disagreement is a lead, not a verdict: one of the two decodes is wrong there,
# and an executed byte (--cdl) says which.
eval: check_baserom
	$(PYTHON) $(TOOLS_DIR)/evalmap.py --cdl build/trace/*.cdl

# -------------------------------------------------------
# Recompile one region: make recomp BANK=00 START=9000 END=9400 SEED=9000:16/16
BANK  ?=
START ?=
END   ?=
SEED  ?=
recomp: check_baserom
	@test -n "$(BANK)$(START)$(END)" || { echo "usage: make recomp BANK=00 START=9000 END=9400 SEED=9000:16/16 [OUT=path]"; exit 1; }
	$(PYTHON) $(TOOLS_DIR)/recomp.py --bank $(BANK) --start $(START) --end $(END) \
		--seed $(SEED) --auto-seeds --verify $(if $(OUT),--out $(OUT),--print)

# -------------------------------------------------------
# Run the linear dumper (tools/disasm65816.py) over the boot code as a
# sanity check. NOTE: it does not recurse and does not write files, despite
# what docs/SETUP.md used to say — use `make recomp` for real slices.
disasm: check_baserom
	$(PYTHON) $(TOOLS_DIR)/disasm65816.py $(BASEROM)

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
