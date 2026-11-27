# T18 - Balance spreadsheet (prototype)

Owned folder: `Docs/Prototype/Balance/`
- `LongPigs_Balance.xlsx`: the model. It is a real .xlsx with live formulas and no hardcoded results. 7 main sheets, 5 scenario sheets and 15 grey helper sheets.
- `README.md`: a short guide, the results, and the recommended values. The section "Runtime values in code (P4)" at the bottom was written by the P4 balance pass, not by T18.
- `tools/build_balance.py`: rebuilds the workbook (openpyxl).
- `tools/model_check.py`: an independent Python copy of the flow model. It prints the same results as the workbook.
- Not T18: `sim_runtime.py` in the same folder is P4's agent sim of the real code. T18 uses it only for calibration and checks. It was not edited.

No C#, scene or prefab changes. No file of another task was edited.

## Rework round 1: what changed
1. **Re-synced to the code.** The code was re-read at 12:25 on 2026-11-26. Between 12:20 and 12:23 the P4 pass had changed FeedStore, PenSimulation, Butcher, OrderManager, PenPanelUI, ResourceManager, Pen and GameBootstrap again, so values first synced at 12:05 were already stale. Current values in the workbook:
   - Feed: 10 / 25 / 35 per sack of 10, 1 ration every 15 s. Growth 7 / 10 / 18. Health -0.07 / 0 / -0.06. Stress 0.03 / 0.02 / 0.25.
   - Pens: 3x3 = 9 units, hard limit 150%.
   - Butcher: (kg - 40) x 0.10 x health factor, trim rule, 60 kg minimum, storage 24.
   - Orders: Meat 4@40, Mince 6@24, Sausage 6@34, Fillet 2@160. Deadlines 180/150/120, pay 1/0.85/0.7, corporate advance $150.
   - Economy: units $40 (+25% per act), start $500 plus 60/60/10 feed, pen 150, plant 250, starter farm with 4 units at about 70 kg.
2. **Pen model 1:1 with `PenSimulation.Tick`.** The new sheet "Pen Health" integrates stress and health in 0.1-min steps for 3 feeds x 16 occupancies. It covers feed health, the crowding stress (comfort 0.6, 0.25/min), space relief, the confinement floor (0.18/min up to 0.78), fights above 0.7 (0.12/min x (stress-0.7)/0.3), the linear crush from 100% to 150% (0.15/min) and obesity above 120 kg. Health 0 = all units die before harvest.
3. **Butcher yield = the current `ComputeMeat`.** The fractional carry is averaged out and the trim rule is kept.
4. **Recommended Values regenerated.** Column C holds the code value, D the model value, E a formula status. A row reads `Unchanged` only when C equals D.
5. **Integer strikes.** A "Strikes (whole)" column counts a strike each time the running total crosses a whole number. Termination uses whole strikes.
6. **Pessimistic case.** Grey sheets P1-P5 run every scenario with +15% demand (OrderManager.variation). The Summary verdict is based on that case.
7. **Sensitivity table** on Summary: S1 fired-at and S4 fired-at / cash at minute 20, for plant cost 250/350/450 x starter stock 0/4 (sheets xS1/xS4).
8. **Friction calibration.** On its own, the flow model is far too generous: at code values every path stays solvent and S4 snowballs to $1,441. The new Friction block on Assumptions fixes this. Units stay 2x their growth time in the pen, the shrinkage hazards are x2, and paying in crises costs $4 per unit-minute. These were set so S4 ends near the agent sim's cruel cash ($145-185).
9. **Other model additions:** starting feed stock is used before any purchase, the corporate advance (once per act), harvest weight as a scenario lever (S4 = 100 kg like sim_runtime's "cruel"), and S1 now pays in crises like sim_runtime's "humane".

## Results (recommended = code + Standard feed $40)
All 7 design checks PASS. Verdicts: S1 Humane **Fails in Act 3** (fired at minute 20, at +15% minute 18). S2 Corner-cutting, S3 Lean + additive and S5 Custom fail in Act 3 (minute 16). S4 Density-optimized is **Barely afloat**: 0 whole strikes (1 at +15%), $185 at minute 20 against $500 at the start.
Margin per Meat, Act 1 / 2 / 3: Standard @ 50% +4.6 / -1.7 / -14.3. GrowMax @ 100% +17.3 / +12.8 / +1.9. GrowMax @ 50% at 115 kg +19.7 / +15.8 / +5.6.
At the current Standard price of $25, Standard earns about as much as GrowMax per Meat. S1 then survives the base case with 2 strikes and is terminated only at +15% demand (minute 20): a coin flip.

## Unity setup
None. This is a design tool. The only recommended Inspector change is:
- **T03 FeedStore** (Feed Store model prefab / FeedStore component): `offers[1]` (Standard, "Harvest Blend") `pricePerSack` **25 -> 40**. Everything else stays as it is.
- T05, T11 and the cross-task values (T09, PenPanelUI, ResourceManager, EconomyBalance, the starter farm) stay unchanged. Their "Current" values are listed on Recommended Values.
- `sim_runtime.py` mirrors the feed price (`C["sack_price"]`). If T03 applies the change, P4 should update that line too.

## How to test in isolation
1. Open `Docs/Prototype/Balance/LongPigs_Balance.xlsx` in Excel, Numbers, LibreOffice or Google Sheets. It recalculates on open. It is large (27 sheets), so the first recalculation takes a few seconds.
2. **Summary:** 7 design checks read PASS. The verdict row reads Fails in Act 3 / Fails in Act 3 / Fails in Act 3 / Barely afloat / Fails in Act 3.
3. **Current-code test:** on Assumptions, set the Standard sack price (Feed section) from 40 to 25. S1 Humane changes to "Coin flip (fails at +15%)" (2 whole strikes in the base case, terminated at minute 20 with +15% demand). The design checks "Humane terminated" and "Standard loses money in Act 2" turn FAIL. Set it back to 40.
4. **Ratchet test:** set the Act 3 target multiplier from 1.9 to 1.4. S1 is still terminated, at minute 19 instead of 20, and still falls behind from minute 9. Its Act 3 margin (-14.3) is negative whatever the volume, so the pressure stays. Set it back.
5. **Pen model test:** on "Pen Health", the Standard health column at 50% stays at 99-100% until minute 3.9, then falls slightly (fights from the confinement floor). The Cheap columns at 110%+ reach 0 before row 6.4 min (all die).
6. **Cross-check:** `python3 Docs/Prototype/Balance/tools/model_check.py` prints the same S1-S5 results and the sensitivity table.
7. Agent-sim check of the recommendation: copy `sim_runtime.py`, set `C["sack_price"] = [10, 40, 35]` and run `summary(30)`. Expected: humane 1/30 promoted, every termination at minute 9.9-19.3; cruel 21/30 (unchanged).
8. Verified during authoring: the workbook was evaluated with the Python `formulas` engine. It reported 0 formula errors over all 27 sheets, and the Summary values match `model_check.py`.

## Tunables (Assumptions sheet)
- Key levers (yellow): target multiplier and pay factor per act, product amount and price, feed sack price, sack size, growth, `meatPerKg`, starter stock, plant cost, HoldFactor.
- Code mirrors: all T05 pen fields, the T09 yield fields, deadlines, slots, strikes, variation, the corporate advance, starting money and feed.
- Model-only values: the shrinkage hazards, $/unit-minute for paying in crises, residence factor, cash reserve, stocking buffer, units a new pen must be stockable with, cold-store limit, max pens.

## Game-flow notes
- **Challenge / ratchet:** the humane margin per Meat goes +4.6 -> -1.7 -> -14.3. The surviving cruel paths go from about +17 to about +2 (+5.6 at finishing weight). The pressure rises every act whatever the player does, and its cause can be read in the sheet: pay x0.85 / x0.7 while feed and intake prices rise.
- **Why Standard cannot be closer to GrowMax in Act 1:** a path that still earns after Act 3's pay x0.7 / feed x1.3 / intake x1.5 needs a large Act-1 margin, and the humane feed must turn negative in Act 2. So Standard can hold at most about 25% of GrowMax's Act-1 margin (4.6 against 19.7). Closer breaks one of the two checks. The Act-1 viability check now requires >= 20%.
- **Player skills / Act 1:** no scenario misses an order in Act 1. The starter farm fills the first order at about minute 2.2 (agent sim).
- **Show, don't score:** GrowMax health at harvest drops from 76% to 52% to 32% as density rises from 100% to 125% to 150%. Yield only drops from 4.5 to 3.6 Meat, so the suffering shows on the sprites (fights from about minute 3, the confinement floor) far more than in the books.
- **Control:** maximum cutting (Cheap, 150%) fails as hard as corner-cutting. Cheap feed above 100% kills its units, so the choice is HOW to be cruel.

## Known limits
- This is a flow model, not an agent sim. Units are fractional and the pen is mean-field. The manager is greedy and only stocks to the order pace, so S5's 150% target is never actually reached (S5 = S2).
- The humane failure in the real build comes partly from friction (early overbuilding, crisis payments, order mismatch). The flow model can only approximate this through the Friction block. Final values should be confirmed with `sim_runtime.py`.
- Cover-ups are modelled as a higher shrinkage hazard, and crisis payments as a flat $/unit-minute.
- Excel ROUND vs Unity rounding is no longer relevant: the butcher now floors with a carry, which the model averages out.
- The code is still moving (P4). If FeedStore / PenSimulation / Butcher / OrderManager change again, the "Current (code)" column on Recommended Values must be re-read.
