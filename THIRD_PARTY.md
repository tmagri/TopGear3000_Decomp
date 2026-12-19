# Third-party material

This project is an unofficial fan reverse-engineering effort. *Top Gear 3000* is
© 1995 Gremlin Interactive / Kemco. No ROM data is distributed here.

| Component | Where | Licence |
|---|---|---|
| Snes9x DSP-4 high-level emulation (reference used to generate golden vectors) | `tools/dsp4_reference.cpp`, `tools/dsp.h`, `tools/dsp4_ref/` | Snes9x licence (see the Snes9x project's `LICENSE`; the file headers carry the notice). Check its terms before redistributing or using commercially. |
| Russo One font (Password Generator headings and icon lettering) | `tools/PasswordGenerator/Assets/` | SIL Open Font License 1.1 — full text in `tools/PasswordGenerator/Assets/OFL-RussoOne.txt` |
| Avalonia UI (Password Generator GUI) | NuGet packages (not vendored) | MIT |
| asar (assembler used by the build) | external tool, not vendored | LGPL-3.0 |

The repository has no top-level licence file yet; add one before accepting
contributions.
