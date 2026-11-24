# Top Gear 3000 — Bonus Credits Calculation Reference

> [!NOTE]
> This document tracks the reverse-engineered post-race credits and prize money calculation routines from the championship engine. Documented for future reference and game modifications.

---

## 1. Credit Storage & Precision

Credits (money) for Player 1 and Player 2 are stored in WRAM:
- **Player 1 Credits:** `$7E:0392` (13 bits allocated in password representation; 16-bit word in RAM)
- **Player 2 Credits:** `$7E:03C1` (16-bit word in RAM)

In the password bitfield table ([`docs/game_systems/password_system.md`](./password_system.md)), credits are packed with a 13-bit field width ($0 to $8,191 value scaled by the credit multiplier).

---

## 2. Post-Race Award Factors

At the conclusion of each Championship race, bonus credits are awarded based on:

1. **Finishing Position:**
   - 1st Place: Top purse
   - 2nd–6th Place: Scaled reward purse
   - Below 6th Place: Minimum participation stipend (insufficient to advance without qualifying)

2. **Difficulty Multiplier:**
   - The selected difficulty at `$7E:0393` scales post-race prize money:
     - Amateur
     - Professional
     - Championship

3. **In-Race Performance Bonuses:**
   - **Fastest Lap:** Bonus awarded to the driver recording the lowest frame timer across any single lap.
   - **Opponent Knockouts (Bumping):** Accumulated in collision counter registers during physics updates.
   - **Track Pickups (Bonus Orbs):** Collected on track during the race.

---

## 3. Implementation Call Sites in Disassembly

- **Display & Formatting:** `$00:E64A` (`LDA $0392,Y`) in `src/asm/bank00/engine.asm` formats credits for Mode 7 text and HUD rendering.
- **Shop Deduction:** `$00:9F23` (`LDA $0392,Y`) in `src/asm/bank00/engine.asm` checks and decrements credit balances when purchasing vehicle upgrades (engine, gearbox, tires, armor, nitro).
- **DSP-4 Coordinate Scaling:** `$02:A5E0` (`LDA $0392`) and `$02:A60E` (`LDA $03C1`) in `src/asm/bank02/bank02_code.asm` use DSP-4 `OP00` hardware multiplication to scale credit amounts during award animations.
