; Bank $00 / $80 — Boot, Init, Subroutines, Interrupts, Header, Vectors
org $008000
    incsrc "src/asm/bank00/init.asm"

org $0080A0
    incsrc "src/asm/bank00/subroutines.asm"

org $008373
    incbin "baserom/banks/bank00.bin":$0373..$0807

org $008807
    incsrc "src/asm/bank00/interrupts.asm"

org $0089DB
    incbin "baserom/banks/bank00.bin":$09DB..$7FC0

org $00FFC0
    incsrc "src/asm/header.asm"
