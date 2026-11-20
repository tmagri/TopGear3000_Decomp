/**
 * harness.cpp — DSP-4 golden-vector generator / replayer
 *
 * Drives tools/dsp4_reference.cpp (Snes9x DSP-4 HLE) standalone:
 *
 *   dsp4_harness gen <outdir>          Generate golden vectors for all opcodes
 *                                      with self-contained parameter blocks
 *   dsp4_harness run <script> <out>    Replay a write/read script, capture output
 *
 * Script format (one directive per line, '#' starts a comment):
 *   W <hex bytes...>   Feed bytes to the DSP-4 write port ($3000)
 *   R <n> | R -1       Read n bytes from the read port ($3001);
 *                      -1 = read until output queue drains
 *
 * The golden vectors produced here are the math-parity oracle for the
 * reimplementation must reproduce every output byte for every input.
 */

#include "dsp4_compat.h"
#include "../dsp.h"
#include <stdio.h>
#include <stdlib.h>

/* Globals referenced by dsp4_reference.cpp */
struct SDSP4 DSP4;
struct SDSP0 DSP0;

static void dsp4_reset (void)
{
	memset(&DSP4, 0, sizeof(DSP4));
	DSP4.waiting4command = TRUE;
	DSP0.maptype  = M_DSP4_LOROM;
	DSP0.boundary = DSP4_BOUNDARY;
}

/* Write one byte to the DSP-4 write port (game-side STA $3000) */
static void dsp4_write (uint8 b)
{
	DSP4SetByte(b, 0x3000);
}

/* Read one byte from the DSP-4 read port (game-side LDA $3001) */
static uint8 dsp4_read (void)
{
	return DSP4GetByte(0x3001);
}

/* ---------------------- script replay mode ---------------------- */

static int run_script (const char *script_path, const char *out_path)
{
	FILE *f = fopen(script_path, "r");
	if (!f) { fprintf(stderr, "cannot open script %s\n", script_path); return 1; }

	uint8 out[4096];
	int   out_len = 0;
	char  line[4096];

	dsp4_reset();

	while (fgets(line, sizeof(line), f))
	{
		char *p = line;
		while (*p == ' ' || *p == '\t') p++;
		if (*p == '#' || *p == '\n' || *p == '\0') continue;

		if (p[0] == 'W')
		{
			char *q = p + 1;
			char *end;
			for (;;)
			{
				long v = strtol(q, &end, 16);
				if (end == q) break;
				dsp4_write((uint8) v);
				q = end;
			}
		}
		else if (p[0] == 'R')
		{
			long n = atol(p + 1);
			if (n >= 0)
			{
				for (long i = 0; i < n; i++)
					out[out_len++] = dsp4_read();
			}
			else /* drain */
			{
				if (DSP4.out_count)
				{
					do { out[out_len++] = dsp4_read(); } while (DSP4.out_count);
				}
			}
		}
	}
	fclose(f);

	FILE *o = fopen(out_path, "wb");
	if (!o) { fprintf(stderr, "cannot open output %s\n", out_path); return 1; }
	fwrite(out, 1, out_len, o);
	fclose(o);

	printf("%s -> %s (%d output bytes)\n", script_path, out_path, out_len);
	return 0;
}

/* ---------------------- golden vector mode ---------------------- */

struct vector_case {
	const char *name;
	const char *desc;
	const char *script;
};

static const struct vector_case cases[] = {
	/* OP00 — 16-bit multiply: 0.5 * 0.1 (1.15 fixed-point) */
	{ "op00_mult_half_tenth",
	  "16x16 signed multiply: 0.5 x 0.1 (1.15 fixed-point)",
	  "W 00 00 00 40 CC 0C\n"
	  "R -1\n" },

	/* OP00 — multiply by zero (edge) */
	{ "op00_mult_zero",
	  "multiply by zero (edge case)",
	  "W 00 00 00 00 FF 7F\n"
	  "R -1\n" },

	/* OP00 — negative multiplicand (edge) */
	{ "op00_mult_negative",
	  "negative multiplicand $8001 x $0002 (sign handling)",
	  "W 00 00 01 80 02 00\n"
	  "R -1\n" },

	/* OP03 — single-player selection screen */
	{ "op03_selection",
	  "single-player selection screen (OAM row state reset)",
	  "W 03 00\n"
	  "R -1\n" },

	/* OP05 — clear OAM buffers */
	{ "op05_clear_oam",
	  "clear OAM index/attr state",
	  "W 05 00\n"
	  "R -1\n" },

	/* OP06 — transfer OAM table */
	{ "op06_transfer_oam",
	  "transfer 16-word OAM attribute table (32 bytes out)",
	  "W 06 00\n"
	  "R -1\n" },

	/* OP0E — multi-player selection screen */
	{ "op0e_multiselection",
	  "multi-player selection screen",
	  "W 0E 00\n"
	  "R -1\n" },

	/* OP11 — horizontal mapping: d=$4000 c=$2000 b=$1000 a=$0000 */
	{ "op11_horizontal_mapping",
	  "horizontal mapping d=$4000 c=$2000 b=$1000 a=$0000",
	  "W 11 00 00 40 00 20 00 10 00 00\n"
	  "R -1\n" },

	/* OP03 -> OP05 -> OP06 — OAM state sequence: selection, clear, transfer */
	{ "seq_oam_prepare_transfer",
	  "OP03 -> OP05 -> OP06 OAM prepare/transfer sequence",
	  "W 03 00\n"
	  "W 05 00\n"
	  "W 06 00\n"
	  "R -1\n" },
};

#define NUM_CASES ((int) (sizeof(cases) / sizeof(cases[0])))

static int gen_vectors (const char *outdir)
{
	char path[512], script_path[512];

	for (int i = 0; i < NUM_CASES; i++)
	{
		snprintf(script_path, sizeof(script_path), "%s/%s.dsp4script", outdir, cases[i].name);
		FILE *f = fopen(script_path, "w");
		if (!f) { fprintf(stderr, "cannot write %s\n", script_path); return 1; }
		fputs(cases[i].script, f);
		fclose(f);

		snprintf(path, sizeof(path), "%s/%s.out", outdir, cases[i].name);
		if (run_script(script_path, path))
			return 1;
	}

	/* manifest */
	snprintf(path, sizeof(path), "%s/MANIFEST.md", outdir);
	FILE *m = fopen(path, "w");
	if (!m) { fprintf(stderr, "cannot write manifest\n"); return 1; }
	fprintf(m,
		"# DSP-4 Golden Vectors\n\n"
		"Generated by `tools/dsp4_ref/harness` (Snes9x DSP-4 HLE reference).\n"
		"Regenerate: `make dsp4-vectors`.\n\n"
		"| Vector | Description |\n|---|---|\n");
	for (int i = 0; i < NUM_CASES; i++)
		fprintf(m, "| `%s` | %s |\n", cases[i].name, cases[i].desc);
	fprintf(m, "\nEach `.dsp4script` is the W/R byte stream; each `.out` is the\n"
	           "exact byte sequence a Phase-1 65816 shim must reproduce.\n");
	fclose(m);
	return 0;
}

/* ---------------------- main ---------------------- */

int main (int argc, char **argv)
{
	if (argc == 3 && !strcmp(argv[1], "gen"))
		return gen_vectors(argv[2]);

	if (argc == 4 && !strcmp(argv[1], "run"))
		return run_script(argv[2], argv[3]);

	fprintf(stderr,
		"usage: %s gen <outdir>\n"
		"       %s run <script.dsp4script> <output.bin>\n",
		argv[0], argv[0]);
	return 1;
}
