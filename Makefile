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
# Mesen 2 for the emulator gates (override with MESEN=/path/to/Mesen).
MESEN   ?= $(HOME)/Tools/Mesen2/Mesen.app/Contents/MacOS/Mesen

# --- Paths ---
SRC_DIR   := src/asm
BUILD_DIR := build
TOOLS_DIR := tools
BASEROM   := baserom/baserom.sfc
OUTPUT    := $(BUILD_DIR)/topgear3000.sfc

# --- ROM identity ---
EXPECTED_SHA1 := 058aadf1ee719cb9e0c7333e665797f990a6381d

.PHONY: all clean generate-src verify disasm check_baserom setup mcp password password-gen password-guitest password-gui password-publish dsp4-vectors recomp recomp-check codemap trace trace-full trace-check trace-honest eval wram-check check-cites dsp4-trace dsp4-sites dsp4-vectors-real dsp4-verify dsp4-attrib dsp4-prove dsp4-op00-oracle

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
# The ROM-derived disassembly is not stored in the repository: it is generated
# from YOUR ROM (scripts/generate_src.sh). It is regenerated automatically when
# missing; `make generate-src` forces a rebuild.
GENERATED_STAMP := $(SRC_DIR)/bank01/bank01_code.asm

$(GENERATED_STAMP):
	@$(MAKE) --no-print-directory check_baserom split_baserom
	@bash scripts/generate_src.sh

generate-src: check_baserom split_baserom
	@bash scripts/generate_src.sh

# -------------------------------------------------------
# Assemble the recompiled ROM using asar
$(OUTPUT): $(SRC_DIR)/main.asm $(GENERATED_STAMP) check_baserom split_baserom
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
trace: check_baserom
	$(TOOLS_DIR)/trace/record.sh
	$(PYTHON) $(TOOLS_DIR)/tracecheck.py build/trace/*.cdl --export data/trace_seeds.txt
	$(PYTHON) $(TOOLS_DIR)/tracecheck.py build/trace/*.cdl --export-widths data/trace_widths.txt
	$(PYTHON) $(TOOLS_DIR)/tracecheck.py build/trace/*.cdl --export-data data/trace_data.txt

# Full trace: standard recordings + the long championship playthrough.
# Championship exercises multiple planetary tracks, shop visits between races,
# and maximal DSP-4 path variant coverage.
trace-full: trace
	TG_CHAMPIONSHIP=1 $(TOOLS_DIR)/trace/record.sh
	$(PYTHON) $(TOOLS_DIR)/tracecheck.py build/trace/*.cdl --export data/trace_seeds.txt
	$(PYTHON) $(TOOLS_DIR)/tracecheck.py build/trace/*.cdl --export-widths data/trace_widths.txt
	$(PYTHON) $(TOOLS_DIR)/tracecheck.py build/trace/*.cdl --export-data data/trace_data.txt

trace-check: check_baserom
	$(PYTHON) $(TOOLS_DIR)/tracecheck.py build/trace/*.cdl
	@echo "--- the source that ships"
	@$(PYTHON) $(TOOLS_DIR)/tracecheck.py build/trace/*.cdl --shipped

# DSP-4 I/O ground truth: the real command/result byte stream a Phase-1 shim
# must reproduce, and the access sites it flows through.
#   make dsp4-trace  record build/dsp4io/<mode>.txt for each mode
#   make dsp4-sites  print the executed access sites + opcode histogram
# Unlike `make trace` (which records CODE coverage), this records DATA traffic:
# every byte the CPU writes to and reads from $30:8000. The vectors in
# build/dsp4_vectors/ are synthetic and cover 7 of 15 opcodes; this is the
# actual mixed stream, including the six sites that read with no settle.
dsp4-trace: check_baserom
	$(TOOLS_DIR)/trace/record_dsp4.sh
	@$(PYTHON) $(TOOLS_DIR)/dsp4sites.py build/dsp4io/race.txt --top 15

dsp4-sites: check_baserom
	@test -f build/dsp4io/race.txt || { echo "no artifact; run make dsp4-trace"; exit 1; }
	@$(PYTHON) $(TOOLS_DIR)/dsp4sites.py build/dsp4io/race.txt

# Decode the recorded stream through the Snes9x HLE's own state machine, which
# is the authoritative protocol (no hand-written model can disagree with it),
# then emit real golden vectors from the commands it identifies.
#   build/dsp4io/<mode>.txt  raw I/O          (tools/trace/dsp4io.lua)
#   build/dsp4io/cmds.txt    one line per command (dsp4_harness trace)
#   build/dsp4_vectors_real/ replayable .dsp4script + .out pairs
dsp4-vectors-real: build/dsp4_harness
	@test -f build/dsp4io/race.txt || { echo "no trace; run make dsp4-trace"; exit 1; }
	$(BUILD_DIR)/dsp4_harness trace build/dsp4io/race.txt build/dsp4io/cmds.txt
	@rm -rf build/dsp4_vectors_real
	$(PYTHON) $(TOOLS_DIR)/dsp4vectors.py build/dsp4io/cmds.txt --verify

# Gate: replay every recorded vector through the HLE and diff. 15 cases covering
# OP00, OP0A and OP11. (The projection loops and OP0B are stateful, so one
# parameter block does not determine their result and they are not vectorised.)
# Prove which direct-page words a DSP-4 call site consumes, from traced A/D.
# OP11's four operands resolve to $7E:0116/$0118/$011A/$011C.
# Needs a state-carrying trace:
#   TG_DSP4_STATE=400000 TG_DSP4=build/dsp4io/state.txt make dsp4-trace
dsp4-attrib:
	@test -f build/dsp4io/state6800.txt || { \
		echo "no state trace; record one with TG_DSP4_STATE and TG_DSP4 set"; exit 1; }
	@$(PYTHON) $(TOOLS_DIR)/dsp4attrib.py build/dsp4io/state6800.txt

# Prove a DSP-4 call site's WRAM operands with VALUES, not just addresses.
# Joins a per-frame WRAM dump with the traced A register on the same frame.
# Record one with:
#   TG_CORR=build/dsp4io/corr.txt TG_FRAMES=6400 \
#     mesen --testRunner ... tools/trace/correlate.lua baserom/baserom.sfc
dsp4-prove:
	@test -f build/dsp4io/corr.txt || { \
		echo "no correlation artifact; run tools/trace/correlate.lua first"; exit 1; }
	@$(PYTHON) $(TOOLS_DIR)/dsp4prove.py build/dsp4io/corr.txt

# Exhaustive per-opcode oracles: every distinct command the game actually sends,
# replayed through the HLE and drained exactly as the game drains it.
#   OP00 (multiply)  73.7% of traffic
#   OP11 (mapping)   11.6%
#   OP0A (polygon)    6.2%
# Together 91.5%. The remaining opcodes are stateful/streaming and are covered by
# the replayed vectors in dsp4-verify instead.
dsp4-op00-oracle: build/dsp4_harness
	@test -f build/dsp4io/cmds.txt || { echo "no cmds; run make dsp4-vectors-real"; exit 1; }
	$(BUILD_DIR)/dsp4_harness oracle build/dsp4io/cmds.txt build/dsp4io/oracle_0000.txt 0000
	$(BUILD_DIR)/dsp4_harness oracle build/dsp4io/cmds.txt build/dsp4io/oracle_0011.txt 0011
	$(BUILD_DIR)/dsp4_harness oracle build/dsp4io/cmds.txt build/dsp4io/oracle_000a.txt 000a
	@# keep the older single-op name working
	@cp build/dsp4io/oracle_0000.txt build/dsp4io/op00_oracle.txt

dsp4-verify: build/dsp4_harness
	@test -f build/dsp4io/cmds.txt || { echo "no commands; run make dsp4-vectors-real"; exit 1; }
	@test -f build/dsp4io/oracle_0000.txt || $(MAKE) --no-print-directory dsp4-op00-oracle
	@$(PYTHON) $(TOOLS_DIR)/dsp4verify.py build/dsp4io/cmds.txt --vectors

# Out-of-sample: rebuild the map without each bank's trace input and score that
# bank. This is the figure to quote; the in-sample 100% is guaranteed by
# construction.
trace-honest: check_baserom
	$(PYTHON) $(TOOLS_DIR)/tracecheck.py build/trace/*.cdl --leave-one-out

# WRAM activity: gzip the raw .wram artifacts into the committed data/trace_wram/
# folder and score every wram_map.md row against them. Only the four recordings
# record.sh produces are scored; leftovers from earlier experiments (build/trace
# also holds a `smoke` run) are deliberately not pulled in.
wram-check:
	@mkdir -p data/trace_wram
	@$(PYTHON) $(TOOLS_DIR)/wramcheck.py data/trace_wram/attract.wram.gz data/trace_wram/menus_race.wram.gz data/trace_wram/race.wram.gz data/trace_wram/shop.wram.gz data/trace_wram/twoplayer.wram.gz data/trace_wram/championship.wram.gz --map docs/memory_map/wram_map.md --export data/wram_activity.txt --regions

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
# Top Gear 3000 password generator (C#, cross-platform).
# Layout mirrors RomPatcherCs: csproj at root, Program.cs + src/.
password:
	cd $(TOOLS_DIR)/PasswordGenerator && export MSBUILDDISABLENODEREUSE=1 && dotnet run -- selftest && \
	dotnet run --no-build -- cheats

# Generate a password directly from make with inline args:
#   make password-gen ARGS="--planet 5 --credits 6000 --engine 7 --boost --weapons all"
password-gen:
	cd $(TOOLS_DIR)/PasswordGenerator && export MSBUILDDISABLENODEREUSE=1 && dotnet run -- gen $(ARGS)

# Headless Avalonia GUI test (drives the real window, no display needed)
password-guitest:
	cd $(TOOLS_DIR)/PasswordGenerator && export MSBUILDDISABLENODEREUSE=1 && dotnet run -- guitest

# Run the GUI now (opens the window on this machine)
password-gui:
	cd $(TOOLS_DIR)/PasswordGenerator && export MSBUILDDISABLENODEREUSE=1 && dotnet run -- gui

# Publish a single self-contained binary per platform + the macOS .app bundle:
#   make password-publish                      (osx-arm64 default)
#   make password-publish RID=linux-x64        (linux, single binary, no bundle)
#   make password-publish RID=win-x64          (windows, single binary, no bundle)
RID ?= osx-arm64
password-publish:
	cd $(TOOLS_DIR)/PasswordGenerator && export MSBUILDDISABLENODEREUSE=1 && dotnet publish -c Release -r $(RID) -nodeReuse:false && \
	echo "output: tools/PasswordGenerator/bin/Release/net10.0/$(RID)/publish/"

.PHONY: password password-gen password-guitest password-gui password-publish

# -------------------------------------------------------
# Start the MCP server
mcp:
	$(PYTHON) mcp_server/server.py --port 9876

# -------------------------------------------------------
clean:
	@rm -rf $(BUILD_DIR)/*.sfc $(BUILD_DIR)/*.cdl $(BUILD_DIR)/*.log
	@echo "Cleaned build artifacts."
