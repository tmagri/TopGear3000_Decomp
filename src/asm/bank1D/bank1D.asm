; Bank $1D — no code found
;
; tools/bankmap.py: no entry point in the ROM reaches this bank, and nothing
; in it parses as code, so it stays ROM bytes.
org $1D8000
    incbin "baserom/banks/bank1D.bin"
