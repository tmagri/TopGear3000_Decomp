; Bank $00 / $80 — Boot, Init, Header, Vectors
org $008000
    incsrc "src/asm/bank00/init.asm"

org $0080A0
    incbin "baserom/banks/bank00.bin":$00A0..$7FC0

org $00FFC0
    incsrc "src/asm/header.asm"
