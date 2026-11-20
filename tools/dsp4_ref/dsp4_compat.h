/**
 * dsp4_compat.h — Standalone shim for tools/dsp4_reference.cpp
 *
 * Provides the minimal Snes9x environment (types, byte-order macros,
 * DSP4/DSP0 globals) so the DSP-4 HLE reference compiles and runs as
 * a self-contained golden-vector generator. No emulator required.
 *
 * Used by: tools/dsp4_ref/harness.cpp
 */

#ifndef DSP4_COMPAT_H
#define DSP4_COMPAT_H

#include <stdint.h>
#include <string.h>

/* --- Snes9x fixed-width types --- */
typedef uint8_t  uint8;
typedef uint16_t uint16;
typedef uint32_t uint32;
typedef int8_t   int8;
typedef int16_t  int16;
typedef int32_t  int32;
typedef uint8_t  bool8;

#ifndef TRUE
#define TRUE  1
#endif
#ifndef FALSE
#define FALSE 0
#endif

/* --- Byte-order macros (always little-endian, independent of host) --- */
#define READ_WORD(p)   ((uint16)((p)[0] | ((p)[1] << 8)))
#define READ_DWORD(p)  ((uint32)((p)[0] | ((p)[1] << 8) | ((p)[2] << 16) | ((uint32)(p)[3] << 24)))
#define WRITE_WORD(p, v) do { \
	(p)[0] = (uint8)((v) & 0xFF); \
	(p)[1] = (uint8)(((v) >> 8) & 0xFF); \
} while (0)

/* --- DSP-4 mapped window: $3000-$3FFF (Top Gear 3000 uses $3000-$3002) --- */
#define DSP4_BOUNDARY 0x4000

/* Defined in harness.cpp */
extern struct SDSP4 DSP4;
extern struct SDSP0 DSP0;

#endif /* DSP4_COMPAT_H */
