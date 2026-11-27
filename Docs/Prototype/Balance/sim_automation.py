#!/usr/bin/env python3
"""Long Pigs - automation balance check (package AUT).

Question: does full automation (conveyors + Shipping Dock + plant on "follow open orders" + pens on Auto-ship)
let a HUMANE farm survive Act 3? Design intent: no. Automation removes micromanagement, it must not remove the
ratchet. Only the cruel levers (GrowMax, density optimization, cover-ups) may keep a farm afloat.

Reuses the agent sim sim_runtime.py (same folder) and overrides the values that changed in code since it was
calibrated (ActManager x1.0/1.6/2.3, FeedStore Standard $40, PenSimulation comfort 0.8).

What automation changes in the model:
  + Shipping Dock: goods no open order wants are sold at the spot price
    (OrderManager.pricePerUnit x act pay factor x AutomationBalance.SpotPriceFactor) instead of waiting in stock.
  + Plant on Auto keeps running between orders (surplus becomes spot sales instead of the line idling).
  + Pens on Auto-ship send units at market weight (90 kg) - a "heavy harvest" (100 kg) needs manual sends.
  - Costs: Shipping Dock + belt tiles (AutomationBalance.DockCost / BeltCost), bought once cash allows.
  (Reaction time is already 3 s in the base player, so automation gains no throughput from attention here; in the
   real game it mostly saves clicks. That keeps this check conservative.)

    python3 sim_automation.py              -> table, 30 seeds per strategy
    python3 sim_automation.py -v humane_auto [seed]
"""
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import sim_runtime as rt  # noqa: E402

C = rt.C
# ---- code values that changed after sim_runtime.py was calibrated
C["tm"] = [1.0, 1.6, 2.3]          # ActManager.cs targetMultiplier
C["sack_price"] = [10, 40, 35]     # FeedStore.cs offers
C["comfort"] = 0.8                 # PenSimulation.comfortableOccupancy

# ---- automation numbers (AutomationEvents.cs: AutomationBalance)
A = dict(
    dock_cost=200,
    belt_cost=5,
    belt_tiles_first=8,        # butcher -> plant -> dock run (the pen -> butcher tile is pre-laid for free)
    belt_tiles_per_pen=4,      # each extra pen needs its own feeder run
    spot_factor=0.5,           # AutomationBalance.SpotPriceFactor
    auto_ship_kg=90.0,         # PenSimulation.marketWeightKg (Pen.AutoShipWeightKg)
    reserve=40,
)


def spot_price(sim, product):
    base, price, _, _ = C["products"][product]
    return max(1, math.floor(price * C["pay"][sim.act - 1] * A["spot_factor"]))


class AutoSim(rt.Sim):
    def __init__(self, strat, seed=1, verbose=False, starter=True):
        super().__init__(strat, seed, verbose, starter)
        self.auto = False
        self.belt_pens = 1
        self.spot_income = 0
        self.miss_acts = []

    def orders_tick(self, dt):
        before = self.missed
        super().orders_tick(dt)
        if self.missed > before:
            self.miss_acts.extend([self.act] * (self.missed - before))

    def open_demand(self, product):
        return sum(o["amount"] - o["delivered"] for o in self.orders
                   if o["product"] == product and o["state"] in ("acc", "off"))

    def sell_surplus(self):
        # Processed goods first: whatever no open order wants is sold at the spot price.
        meat_for_processed = 0.0
        for k in ("Mince", "Sausage", "Fillet"):
            want = self.open_demand(k)
            short = max(0, want - self.res[k])
            meat_for_processed += short * C["products"][k][3]
            surplus = self.res[k] - want
            if surplus > 0:
                self.res[k] -= surplus
                cash = surplus * spot_price(self, k)
                self.res["Money"] += cash
                self.income += cash
                self.spot_income += cash
        keep = self.open_demand("Meat") + math.ceil(meat_for_processed)
        surplus = self.res["Meat"] - keep
        # Meat surplus only leaves when no plant could still turn it into something an order wants.
        if surplus > 0 and not self.plants:
            self.res["Meat"] -= surplus
            cash = surplus * spot_price(self, "Meat")
            self.res["Money"] += cash
            self.income += cash
            self.spot_income += cash


def make_auto(feed, occ_target, crisis_pref, harvest_w=None, sell=True):
    hw = A["auto_ship_kg"] if harvest_w is None else harvest_w
    base = rt.make_player(feed=feed, occ_target=occ_target, harvest_w=hw, crisis_pref=crisis_pref)

    def play(sim):
        if not sim.auto and sim.completed >= 1:
            cost = A["dock_cost"] + A["belt_cost"] * A["belt_tiles_first"]
            if sim.res["Money"] >= cost + A["reserve"] + sim.pig_price() * 2:
                sim.res["Money"] -= cost
                sim.spent_build += cost
                sim.auto = True
                sim.log("BUILD dock + belts")
        # Feeder runs for pens built later.
        if sim.auto and len(sim.pens) > sim.belt_pens:
            c = A["belt_cost"] * A["belt_tiles_per_pen"]
            if sim.res["Money"] >= c:
                sim.res["Money"] -= c
                sim.spent_build += c
                sim.belt_pens += 1
        base["play"](sim)
        if sim.auto:
            for pl in sim.plants:
                pl["on"] = True            # "follow open orders" keeps the line busy between orders
            if sell:
                sim.sell_surplus()

    return dict(feed=feed, crisis=base["crisis"], decide=base["decide"], play=play)


def slow(strat, seconds=10.0):
    """A human who looks at the farm every few seconds instead of every 3 s (what automation saves)."""
    d = dict(strat)
    d["reaction"] = seconds
    return d


STRATS = {
    "humane": rt.STRATS["humane"],
    "humane_slow": slow(rt.STRATS["humane"]),
    "humane_auto": make_auto(feed=1, occ_target=0.6, crisis_pref=rt.humane_crisis),
    "humane_auto_full": make_auto(feed=1, occ_target=1.0, crisis_pref=rt.humane_crisis),
    "cruel": rt.STRATS["cruel"],
    "cruel90": rt.make_player(feed=2, occ_target=1.2, harvest_w=90, crisis_pref=rt.cruel_crisis),
    "cruel90_slow": slow(rt.make_player(feed=2, occ_target=1.2, harvest_w=90, crisis_pref=rt.cruel_crisis)),
    "cruel_auto": make_auto(feed=2, occ_target=1.2, crisis_pref=rt.cruel_crisis),
    "cruel_auto_max": make_auto(feed=2, occ_target=1.5, crisis_pref=rt.cruel_crisis),
}


def table(seeds=30):
    print(f"{'strategy':17s} {'promoted':>9s} {'end min':>7s} {'done':>5s} {'strikes A1/A2/A3':>17s} "
          f"{'spot $':>6s} {'cash end':>8s}")
    out = {}
    for name, strat in STRATS.items():
        rows = []
        for seed in range(1, seeds + 1):
            rt.Pig._id = 0
            s = AutoSim(strat, seed=seed)
            s.run()
            rows.append(s)
        prom = sum(1 for r in rows if r.ended == "PROMOTED")
        avg = lambda f: sum(f(r) for r in rows) / len(rows)
        acts = [avg(lambda r, a=a: r.miss_acts.count(a)) for a in (1, 2, 3)]
        print(f"{name:17s} {prom:>4d}/{len(rows):<4d} {avg(lambda r: r.t) / 60:7.1f} {avg(lambda r: r.completed):5.1f} "
              f"{acts[0]:5.1f}/{acts[1]:4.1f}/{acts[2]:4.1f}    {avg(lambda r: r.spot_income):6.0f} "
              f"{avg(lambda r: r.res['Money']):8.0f}")
        out[name] = prom / len(rows)
    return out


if __name__ == "__main__":
    if len(sys.argv) > 2 and sys.argv[1] == "-v":
        AutoSim(STRATS[sys.argv[2]], seed=int(sys.argv[3]) if len(sys.argv) > 3 else 1, verbose=True).run()
    else:
        print(f"spot factor {A['spot_factor']}, dock ${A['dock_cost']}, belt ${A['belt_cost']}/tile, "
              f"targets x{C['tm']}")
        table()
