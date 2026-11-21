; Bank $00 / $80 — Boot, Init, Subroutines, Interrupts, Header, Vectors
org $008000
    incsrc "src/asm/bank00/init.asm"

org $0080A0
    incsrc "src/asm/bank00/subroutines.asm"

org $008373
    incsrc "src/asm/bank00/ppu_dma_render.asm"

org $008807
    incsrc "src/asm/bank00/interrupts.asm"

org $0089DB
    incsrc "src/asm/bank00/engine.asm"

org $00FFC0
    incsrc "src/asm/header.asm"
