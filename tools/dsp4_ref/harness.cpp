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

/* ---------------------- trace replay mode ---------------------- */

/* Replay a recorded I/O trace (tools/trace/dsp4io.lua format) through the real
 * HLE, recording for every command: the opcode, the parameter bytes the game
 * sent, and the result bytes the HLE produced.
 *
 * This is the authoritative decoder. The HLE's own state machine handles the
 * "a write clears a pending read" rule and every per-opcode byte count, so no
 * hand-written protocol model can disagree with it. It is also how real golden
 * vectors are produced: the synthetic ones in build/dsp4_vectors/ cover 7
 * opcodes with hand-built inputs.
 *
 * Trace line:  E <frame> <W|R> <addr> <value> [state...]
 *
 * Output line (one per command):
 *   C <frame> <opcode> <param-bytes-hex> | <out-bytes-hex>
 */
static int run_trace (const char *trace_path, const char *out_path)
{
	FILE *f = fopen(trace_path, "r");
	if (!f) { fprintf(stderr, "cannot open %s\n", trace_path); return 1; }

	FILE *o = NULL;
	if (out_path && strcmp(out_path, "-") != 0)
	{
		o = fopen(out_path, "w");
		if (!o) { fprintf(stderr, "cannot open %s\n", out_path); return 1; }
	}

	dsp4_reset();

	char line[1024];
	unsigned long long writes = 0, reads = 0, cmds = 0;
	unsigned long cur_frame = 0;

	/* A command executes when its parameter count is reached. The catch: some
	 * opcode bodies (DSP4_OP0B, the projection loops) re-enter DSP4_SetByte
	 * with a different in_count, so reading DSP4.command / in_count AFTER the
	 * write reports the *next* stage, not the one that just ran. So snapshot
	 * everything BEFORE each write. */
	uint16 snap_cmd = 0;
	uint32 snap_in_count = 0;
	uint32 snap_in_index = 0;
	uint32 snap_out_count = 0;
	int    fresh = 0;            /* current command has not been recorded */
	uint8  snap_params[512];
	uint8  snap_output[512];

	while (fgets(line, sizeof(line), f))
	{
		if (line[0] != 'E') continue;

		unsigned long  frame;
		char           dir;
		unsigned int   addr, value;
		if (sscanf(line, "E %lu %c %x %x", &frame, &dir, &addr, &value) != 4)
			continue;
		if (addr != 0x308000 && addr != 0x308001) continue;

		cur_frame = frame;

		int was_waiting = DSP4.waiting4command;

		/* Snapshot pre-write state. */
		snap_cmd       = DSP4.command;
		snap_in_count  = DSP4.in_count;
		snap_in_index  = DSP4.in_index;
		snap_out_count = DSP4.out_count;
		memcpy(snap_params, DSP4.parameters, sizeof(snap_params));
		memcpy(snap_output, DSP4.output,     sizeof(snap_output));

		if (dir == 'W') { dsp4_write((uint8) value); writes++; }
		else            { dsp4_read();                 reads++;  }

		/* A new logical command begins when waiting4command falls 1 -> 0,
		 * i.e. its opcode has just been fully consumed. */
		if (was_waiting && !DSP4.waiting4command)
			fresh = 1;

		/* The write that completes a command is the one where the
		 * pre-write in_index was one short of in_count (words are 2 bytes). */
		int completed = 0;
		if (snap_in_count > 0 && snap_in_index + 1 == snap_in_count)
			completed = 1;
		/* Zero-parameter command: executes on its opcode write. */
		if (snap_in_count == 0 && snap_cmd != 0 && dir == 'W' &&
		    DSP4.out_count > 0 && DSP4.out_index == 0 && snap_in_index == 0)
			completed = 1;

		if (completed && o)
		{
			fprintf(o, "C %06lX %04X ", cur_frame, snap_cmd);
			if (snap_in_count == 0)
			{
				fprintf(o, "-");
			}
			else
			{
				for (uint32 i = 0; i < snap_in_count && i < 512; i++)
					fprintf(o, "%02X", snap_params[i]);
			}
			/* Only this command's own output. Falling back to the previous
			 * command's buffer would attribute stale bytes to commands that
			 * produce none (OP0B writes to OAM, the projection loops stream
			 * across several calls). */
			fprintf(o, " | ");
			for (uint32 i = 0; i < DSP4.out_count && i < 512; i++)
				fprintf(o, "%02X", DSP4.output[i]);
			fprintf(o, "\n");
			cmds++;
			fresh = 0;
		}
	}

	fclose(f);
	if (o) fclose(o);

	printf("trace %s: %llu writes, %llu reads, %llu commands\n",
	       trace_path, writes, reads, cmds);
	return 0;
}

/* ---------------------- per-opcode oracle mode ---------------------- */

/* Replay every distinct command of one opcode from a decoded trace through the
 * HLE, and emit:
 *
 *     <params-hex> <output-hex>
 *
 * Output is obtained by draining the queue exactly as the game does (read until
 * DSP4.out_count is 0), so the oracle stays correct for commands whose byte
 * counts are dynamic (the projection loops emit through loop variables).
 *
 * This is what Phase 1 verifies against: exhaustive real inputs, not synthetic
 * cases. OP00 alone is 73.7% of DSP-4 traffic.
 *
 * Input: build/dsp4io/cmds.txt  (C <frame> <opcode> <params> | <outs>)
 * Usage: dsp4_harness oracle <cmds.txt> <out.txt> <opcode-hex>
 */
static int opcode_oracle (const char *cmds_path, const char *out_path,
                          unsigned int want_op)
{
	FILE *f = fopen(cmds_path, "r");
	if (!f) { fprintf(stderr, "cannot open %s\n", cmds_path); return 1; }
	FILE *o = fopen(out_path, "w");
	if (!o) { fprintf(stderr, "cannot open %s\n", out_path); return 1; }

	/* Dedupe on the full parameter block. A simple open hash is enough: the
	 * block set is thousands, not millions. */
	#define BUCKETS 65536
	static char *seen[BUCKETS];
	static size_t seen_len[BUCKETS];
	memset(seen, 0, sizeof(seen));

	char line[8192];
	unsigned long long cases = 0, skipped = 0;

	while (fgets(line, sizeof(line), f))
	{
		unsigned long frame;
		unsigned int  op;
		char          params[4096];
		char *bar = strchr(line, '|');
		if (!bar) continue;
		if (sscanf(line, "C %lx %x %4095s", &frame, &op, params) != 3) continue;
		if (op != want_op) continue;
		if (!strcmp(params, "-")) continue;

		size_t plen = strlen(params);
		if (plen & 1) { skipped++; continue; }

		unsigned int h = 5381;
		for (size_t i = 0; i < plen; i++) h = h * 33 + (unsigned char) params[i];
		h &= (BUCKETS - 1);
		if (seen[h] && seen_len[h] == plen && !memcmp(seen[h], params, plen)) {
			skipped++;
			continue;
		}
		if (!seen[h]) { seen[h] = (char *) malloc(plen + 1); seen_len[h] = plen; }
		else if (seen_len[h] < plen) {
			seen[h] = (char *) realloc(seen[h], plen + 1); seen_len[h] = plen;
		}
		memcpy(seen[h], params, plen);
		seen[h][plen] = 0;

		/* Replay: opcode bytes, then parameters, then drain the queue. */
		dsp4_reset();
		dsp4_write((uint8)(want_op & 0xFF));
		dsp4_write((uint8)((want_op >> 8) & 0xFF));
		for (size_t i = 0; i + 1 < plen; i += 2)
		{
			unsigned int b;
			char tmp[3] = { params[i], params[i+1], 0 };
			sscanf(tmp, "%x", &b);
			dsp4_write((uint8) b);
		}

		char outhex[1024];
		int  outn = 0;
		outhex[0] = '\0';
		if (DSP4.out_count)
		{
			do {
				unsigned int b = dsp4_read();
				sprintf(outhex + outn * 2, "%02X", b);
				if (++outn >= 500) break;
			} while (DSP4.out_count);
		}
		if (outn == 0) strcpy(outhex, "-");

		fprintf(o, "%s %s\n", params, outhex);
		cases++;
	}

	fclose(f);
	fclose(o);
	printf("oracle $%04X: %llu distinct cases (skipped %llu dup/invalid) -> %s\n",
	       want_op, cases, skipped, out_path);
	return 0;
}

/* ---------------------- check mode ---------------------- */

/* Replay a recorded I/O trace and compare every HLE read byte with the byte the
 * reimplementation must accommodate: peak output-buffer use and the longest
 * run of writes with no intervening read. */
static int run_check (const char *trace_path)
{
	FILE *f = fopen(trace_path, "r");
	if (!f) { fprintf(stderr, "cannot open %s\n", trace_path); return 1; }

	dsp4_reset();

	char line[1024];
	unsigned long long reads = 0, bad = 0, writes = 0;
	uint32 max_out = 0;
	unsigned long run = 0, max_run = 0, max_run_frame = 0;
	unsigned long first_bad_frame = 0;
	unsigned long bad_by_cmd[0x20] = {0};

	while (fgets(line, sizeof(line), f))
	{
		if (line[0] != 'E') continue;
		unsigned long frame;
		char dir;
		unsigned int addr, value;
		if (sscanf(line, "E %lu %c %x %x", &frame, &dir, &addr, &value) != 4)
			continue;
		if (addr != 0x308000 && addr != 0x308001) continue;

		if (dir == 'W')
		{
			dsp4_write((uint8) value);
			writes++;
			if (getenv("DUMP_FRAME") && frame == strtoul(getenv("DUMP_FRAME"),0,10))
				printf("W %02X        [cmd %X L%d in %u/%u]\n", value, DSP4.command, DSP4.Logic, DSP4.in_index, DSP4.in_count);
			if (++run > max_run) { max_run = run; max_run_frame = frame; }
		}
		else
		{
			uint32 oi = DSP4.out_index, oc = DSP4.out_count;
			uint8 got = dsp4_read();
			reads++;
			if (getenv("DUMP_FRAME") && frame == strtoul(getenv("DUMP_FRAME"),0,10))
				printf("R %02X hle=%02X  [cmd %X L%d out %u/%u]\n", value, got, DSP4.command, DSP4.Logic, oi, oc);
			run = 0;
			if (got != (uint8) value)
			{
				int cap = 10;
				if (getenv("CHECK_OP"))
				{
					const char *c = getenv("CHECK_REPORT_CAP");
					cap = c ? (int)strtol(c, 0, 10) : 12;
				}
				if (getenv("CHECK_OP") ? (int)strtol(getenv("CHECK_OP"),0,16) == DSP4.command && bad_by_cmd[DSP4.command & 0x1F] < cap : bad < cap)
					printf("  frame %lu: read %06X HLE=%02X real=%02X  (cmd %04X, out %u/%u)\n",
					       frame, addr, got, value, DSP4.command, DSP4.out_index, DSP4.out_count);
				if (!bad) first_bad_frame = frame;
				bad_by_cmd[DSP4.command & 0x1F]++;
				bad++;
			}
		}
		if (DSP4.out_count > max_out) max_out = DSP4.out_count;
	}
	fclose(f);

	printf("trace %s: %llu writes, %llu reads\n", trace_path, writes, reads);
	printf("  read bytes differing HLE vs real: %llu", bad);
	if (bad) printf(" (first at frame %lu)", first_bad_frame);
	printf("\n");
	for (int c = 0; c < 0x20; c++)
		if (bad_by_cmd[c]) printf("    OP%02X: %lu bytes\n", c, bad_by_cmd[c]);
	printf("  peak output buffer: %u bytes\n", max_out);
	printf("  longest write run without a read: %lu bytes (frame %lu)\n",
	       max_run, max_run_frame);
	return bad ? 2 : 0;
}

int main (int argc, char **argv)
{
	if (argc == 3 && !strcmp(argv[1], "check"))
		return run_check(argv[2]);

	if (argc == 3 && !strcmp(argv[1], "gen"))
		return gen_vectors(argv[2]);

	if (argc == 4 && !strcmp(argv[1], "run"))
		return run_script(argv[2], argv[3]);

	if (argc == 4 && !strcmp(argv[1], "trace"))
		return run_trace(argv[2], argv[3]);

	if (argc == 4 && !strcmp(argv[1], "op00"))
		return opcode_oracle(argv[2], argv[3], 0x0000);

	if (argc == 5 && !strcmp(argv[1], "oracle"))
		return opcode_oracle(argv[2], argv[3], (unsigned int) strtoul(argv[4], NULL, 16));

	fprintf(stderr,
		"usage: %s gen <outdir>\n"
		"       %s run <script.dsp4script> <output.bin>\n"
		"       %s trace <trace.txt> <ops.txt|->\n"
		"       %s op00 <cmds.txt> <oracle.txt>\n"
		"       %s oracle <cmds.txt> <oracle.txt> <opcode-hex>\n",
		argv[0], argv[0], argv[0], argv[0], argv[0]);
	return 1;
}
