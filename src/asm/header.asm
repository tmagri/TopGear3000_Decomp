
db "TOP GEAR 3000        "   ; $7FC0-$7FD4 (21 bytes)
db $30                      ; $7FD5 Map Mode
db $03                      ; $7FD6 ROM Type
db $0A                      ; $7FD7 ROM Size
db $00                      ; $7FD8 RAM Size
db $01                      ; $7FD9 Country
db $33                      ; $7FDA Developer ID
db $00                      ; $7FDB Version
dw $ACD8                    ; $7FDC Checksum Complement
dw $5327                    ; $7FDE Checksum

; Native Mode Vectors ($7FE0-$7FEF)
dw $0000, $0000             ; $7FE0-$7FE3 padding
dw $8000                    ; $7FE4 COP
dw $8000                    ; $7FE6 BRK
dw $89CC                    ; $7FE8 ABORT
dw $0000                    ; $7FEA NMI
dw $89CC                    ; $7FEC Unused
dw $0004                    ; $7FEE IRQ

; Emulation Mode Vectors ($7FF0-$7FFF)
dw $0000, $0000             ; $7FF0-$7FF3 padding
dw $8000                    ; $7FF4 COP_e
dw $89CC                    ; $7FF6 BRK_e
dw $89CC                    ; $7FF8 ABORT_e
dw $89CC                    ; $7FFA NMI_e
dw $8002                    ; $7FFC RESET
dw $8000                    ; $7FFE IRQ_e
