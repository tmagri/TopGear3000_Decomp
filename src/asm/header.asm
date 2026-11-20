; ============================================================
; Top Gear 3000 — SNES Internal ROM Header
; LoROM FastROM | NEC uPD7725 DSP-4 | 1MB
;
; This file defines the cartridge header and interrupt vectors.
; It must assemble to file offsets $7FB0–$7FFF.
; ============================================================

; ---- Cartridge Title (21 bytes, ASCII, space-padded) ----
db "TOP GEAR 3000        "   ; $7FC0–$7FD4

; ---- Header Fields ----
db $30          ; $7FD5  Map Mode: LoROM FastROM
db $03          ; $7FD6  ROM Type: ROM + DSP coprocessor (DSP-4)
db $0A          ; $7FD7  ROM Size: 2^(10) = 1024 KB
db $00          ; $7FD8  RAM Size: none (password saves)
db $01          ; $7FD9  Country: USA/Canada
db $33          ; $7FDA  Developer ID
db $00          ; $7FDB  Version: 1.0

; ---- Checksum (must equal $5327, complement $ACD8) ----
; These values are recalculated by tools/gen_header.py after assembly
dw $ACD8        ; $7FDC  Checksum Complement
dw $5327        ; $7FDE  Checksum

; ---- Native Mode Interrupt Vectors ($7FE4–$7FF3) ----
dw $8000        ; $7FE4  COP
dw $8000        ; $7FE6  BRK
dw $89CC        ; $7FE8  ABORT
dw $0000        ; $7FEA  NMI  → NMI_Handler (bank $00)
dw $89CC        ; $7FEC  (unused)
dw $0004        ; $7FEE  IRQ  → IRQ_Handler

; ---- Emulation Mode Interrupt Vectors ($7FF4–$7FFF) ----
dw $8000        ; $7FF4  COP_e
dw $89CC        ; $7FF6  BRK_e / RESET_e
dw $89CC        ; $7FF8  ABORT_e
dw $89CC        ; $7FFA  NMI_e
dw $8002        ; $7FFC  RESET → entry point
dw $8000        ; $7FFE  IRQ_e
