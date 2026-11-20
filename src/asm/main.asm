; ============================================================
; Top Gear 3000 Recomp — Root Assembly File
;
; Assemble with: asar --no-title-check src/asm/main.asm build/topgear3000.sfc
;
; Bank layout (LoROM FastROM):
;   Bank $00/$80: Boot, Init, NMI, IRQ, core engine
;   Bank $01/$81: Race logic
;   Bank $02/$82: Track data / geometry
;   Bank $03/$83: DSP-4 interface routines
;   Bank $04/$84: AI / opponent logic
;   Bank $05/$85: Graphics / PPU setup
;   Bank $06/$86: Audio driver interface
;   Bank $07/$87: Menu / UI
;   SPC bank:     SPC-700 audio program
; ============================================================

arch snes.cpu
lorom

; ---- Header ----
; The SNES internal header lives at $7FB0–$7FFF (file offset $7FB0)
; Pad from org 0 to $7FB0 is handled by the bank $00 include below,
; then header.asm fills $7FC0–$7FFF.

; ---- Bank $00/$80 — Boot, Init, NMI, IRQ ----
incsrc "bank00/init.asm"
incsrc "bank00/nmi.asm"
incsrc "bank00/irq.asm"
incsrc "bank00/dsp4_io.asm"

; ---- Bank $01/$81 — Race Engine ----
incsrc "bank01/race_main.asm"
incsrc "bank01/physics.asm"
incsrc "bank01/opponents.asm"

; ---- Bank $02/$82 — Track Geometry / Mode 7 ----
incsrc "bank02/track_data.asm"
incsrc "bank02/mode7_setup.asm"

; ---- Bank $03/$83 — DSP-4 Command Dispatch ----
incsrc "bank03/dsp4_commands.asm"

; ---- Bank $04/$84 — AI / Opponent Routing ----
incsrc "bank04/ai_logic.asm"

; ---- Bank $05/$85 — PPU / Graphics ----
incsrc "bank05/ppu_init.asm"
incsrc "bank05/sprites.asm"
incsrc "bank05/hdma.asm"

; ---- Bank $06/$86 — Audio Interface ----
incsrc "bank06/spc_comm.asm"

; ---- Bank $07/$87 — Menus / UI ----
incsrc "bank07/menus.asm"
incsrc "bank07/text.asm"

; ---- SPC-700 Audio Program ----
incsrc "bankSPC/spc_driver.asm"
