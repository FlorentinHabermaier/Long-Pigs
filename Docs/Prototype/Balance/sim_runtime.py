#!/usr/bin/env python3
"""Long Pigs - runtime balance simulation (P4).

Simulates 20 minutes of the ACTUAL code values (not the T18 spreadsheet assumptions) for scripted player
strategies, so the balance can be checked without opening Unity. Every constant in C below names the C# file
and field it mirrors; when you change a value in code, change it here too and re-run.

    python3 sim_runtime.py            -> summary table for all strategies (10 seeds each)
    python3 sim_runtime.py -v humane  -> minute-by-minute log for one strategy (seed 1)

Modelled (same equations as the code, 0.5 s ticks):
  PenSimulation  feed profiles, 10 s feedings (1 ration / pig), crowding stress, crush, confinement floor,
                 fights above stress 0.7, obesity, starvation
  PenCrises      unrest / infection pressure, thresholds, act ratchet, cooldowns, the three crisis kinds and
                 their options (cull / pay / cover-up), delayed cover-up deaths, contamination spread
  Butcher        3 s + 0.04 s/kg per unit, yield (kg - 40) * 0.10 * health factor with fractional carry,
                 60 kg minimum slaughter weight
  ProcessingPlant recipes, Meat reservation for accepted Meat orders, on/off
  OrderManager   2 slots, offer window, deadlines, amounts x TargetMultiplier, pay factor, product weights
                 (processed goods only once a plant exists), first two offers Meat, decline quotas,
                 Act-1 lapses, auto-accept from Act 2, no decline in Act 3, Corporate advance
  ActManager     420 / 420 / 360 s, x1.0 / x1.4 / x1.9
  PenPanelUI / FeedStore prices (pig 40 +25%/act, sacks 10 / 25 / 35 x 1 / 1.15 / 1.3)
Not modelled: walking/clicking latency beyond a fixed reaction delay, building placement, camera.
"""
import math
import random
import sys

# ----------------------------------------------------------------------------------------------- code values
C = dict(
    # ActManager.cs
    act_len=[420, 420, 360], tm=[1.0, 1.4, 1.9],
    # ResourceManager.cs startingAmounts
    start_money=500, start_feed=[60, 60, 10],           # Cheap, Standard, GrowMax
    # Bootstrap (P1) starter farm: 1 pen 3x3, 1 butcher, 1 feed store, starter units
    starter_pigs=4, starter_weight=70,
    pen_cells=9, pen_cost=150, plant_cost=250,
    # Pen.cs
    pigs_per_cell=1, max_density=1.5,
    # PenPanelUI.cs
    pig_price=40, pig_rise=0.25, new_pig_w=(40, 50),
    # FeedStore.cs
    sack_price=[10, 25, 35], sack_size=10, feed_mult=[1.0, 1.15, 1.3],
    # PenSimulation.cs
    feed_interval=15.0, rations=1, starve_grace=1.2,
    gain=[7.0, 10.0, 18.0], hp=[-0.07, 0.0, -0.06], st=[0.03, 0.02, 0.25],
    starve_w=-10.0, starve_h=-0.25, starve_s=0.30,
    comfort=0.6, crowd_s=0.25, max_crowd=2.0, crush_occ=1.0, crush_full=1.5, crush_h=0.15, relief=0.05,
    floor_rate=0.18, floor_max=0.78, fight_thr=0.7, fight_h=0.12, victim_share=0.5, victim_s=0.3,
    obese=120.0, obese_h=0.05, max_w=180.0, under=35.0, under_h=0.08, market=90.0,
    # Butcher.cs
    b_base=3.0, b_perkg=0.04, yield_base=40.0, meat_per_kg=0.10, yield_zero=0.6, min_slaughter=60.0, b_store=24,
    # ProcessingPlant.cs  (meat in, units out, seconds)
    recipes={"Mince": (1, 2, 5.0), "Sausage": (2, 3, 9.0), "Fillet": (3, 1, 12.0)}, plant_store=6,
    # OrderManager.cs
    slots=2, first_delay=4.0, stagger=40.0, refill_done=6.0, refill_decline=15.0, refill_miss=8.0,
    offer_window=25.0, deadline=[180.0, 150.0, 120.0], first_bonus=90.0, variation=0.15,
    pay=[1.0, 0.85, 0.7], decline_quota=[3, 2, 0], decline_penalty=0.15,
    products={  # base amount, price per unit, act weights, meat per unit
        "Meat": (4, 40, (3, 1, 1), 1.0),
        "Mince": (6, 24, (1, 2, 2), 0.5),
        "Sausage": (6, 34, (0, 2, 2), 2 / 3),
        "Fillet": (2, 160, (0, 1, 3), 3.0),
    },
    first_meat_offers=2, strike_limit=3,
    advance=150,
    # PenCrises.cs
    grace=90.0, pen_cd=50.0, gap=[45.0, 30.0, 18.0], post_gap=[8.0, 6.0, 4.0], risk=[1.0, 1.5, 2.2],
    c_comfort=0.75, c_sat=1.5, calm_decay=0.25, calm_act=[1.0, 0.25, 0.0],
    base_inf=[0.0, 0.12, 0.2], base_unrest=[0.0, 0.1, 0.18], base_unrest_dens=0.6,
    f_crowd=0.8, f_stress=0.6, f_gm=0.15, d_crowd=0.6, d_health=0.6, d_cheap=0.25, d_gm=0.1, contam_w=0.3,
    plague_contam=2, act3_plague=0.35, corr_cost=6, add_cost=12, emerg_cost=25, resist=0.35,
    corr_dur=150.0, corr_f=0.35, add_dur=100.0, add_f=0.25, cover_delay=(12, 25), cover_chance=0.5,
)

DT = 0.5
FEEDS = ["Cheap", "Standard", "GrowMax"]


def clamp(x, a, b):
    return max(a, min(b, x))


class Pig:
    _id = 0

    def __init__(self, w, h=1.0):
        Pig._id += 1
        self.id, self.w, self.h, self.s = Pig._id, w, h, 0.0
        self.t_in, self.last_fed = 0.0, None
        self.alive = True


class Pen:
    def __init__(self, sim):
        self.sim = sim
        self.pigs = []
        self.cap = C["pen_cells"] * C["pigs_per_cell"]
        self.hard = max(self.cap, math.ceil(self.cap * C["max_density"]))
        self.feed = 1
        self.unrest = self.infection = 0.0
        self.th_u, self.th_i = self.roll(), self.roll()
        self.contam = 0
        self.add_uses = 0
        self.corr_until = self.add_until = -1
        self.last_crisis = -999
        self.delayed = []

    def roll(self):
        return 1.0 + self.sim.rng.uniform(-0.15, 0.15)

    def alive(self):
        return [p for p in self.pigs if p.alive]


class Sim:
    def __init__(self, strat, seed=1, verbose=False, starter=True):
        self.rng = random.Random(seed)
        self.strat, self.verbose = strat, verbose
        self.t = 0.0
        self.res = {"Money": C["start_money"], "Feed0": C["start_feed"][0], "Feed1": C["start_feed"][1],
                    "Feed2": C["start_feed"][2], "Meat": 0, "Mince": 0, "Sausage": 0, "Fillet": 0}
        self.pens = [Pen(self)]
        self.pens[0].feed = strat["feed"]
        if starter:
            for _ in range(C["starter_pigs"]):
                self.add_pig(self.pens[0], Pig(C["starter_weight"]))
        self.plants = []        # dict(product, on, running, timer, stored{}, batches)
        self.butcher_q, self.b_cur, self.b_timer, self.b_store, self.b_carry = [], None, 0.0, 0, 0.0
        self.orders = []
        self.refills = [C["first_delay"] + i * C["stagger"] for i in range(C["slots"])]
        self.offers_spawned = 0
        self.declines = C["decline_quota"][0]
        self.lapses = 0
        self.penalise = False
        self.missed = self.completed = 0
        self.dead = self.processed = self.covered = 0
        self.feed_timer = 0.0
        self.last_global = -999
        self.last_resolved = -999
        self.advance_act = 0
        self.advances = 0
        self.first_done_at = None
        self.ended = None
        self.cash_log = []
        self.income = self.spent_pigs = self.spent_feed = self.spent_build = self.spent_crisis = 0
        self.last_act = 1

    # ------------------------------------------------------------------ helpers
    @property
    def act(self):
        if self.t < C["act_len"][0]:
            return 1
        if self.t < C["act_len"][0] + C["act_len"][1]:
            return 2
        return 3

    @property
    def tm(self):
        return C["tm"][self.act - 1]

    def log(self, msg):
        if self.verbose:
            print(f"{int(self.t // 60):2d}:{int(self.t % 60):02d}  {msg}")

    def pig_price(self):
        return round(C["pig_price"] * (1 + (self.act - 1) * C["pig_rise"]))

    def sack_price(self, f):
        return math.ceil(C["sack_price"][f] * C["feed_mult"][self.act - 1])

    def add_pig(self, pen, pig):
        if len(pen.pigs) >= pen.hard:
            return False
        pig.last_fed = self.t
        pen.pigs.append(pig)
        return True

    def kill(self, pen, pig):
        if not pig.alive:
            return
        pig.alive = False
        pen.pigs.remove(pig)
        self.dead += 1

    def spend(self, key, n):
        if self.res[key] < n:
            return False
        self.res[key] -= n
        return True

    # ------------------------------------------------------------------ PenSimulation
    def feed_all(self):
        for pen in self.pens:
            al = sorted(pen.alive(), key=lambda p: -p.w)
            key = f"Feed{pen.feed}"
            fed = min(len(al), self.res[key] // C["rations"])
            self.res[key] -= fed * C["rations"]
            for p in al[:fed]:
                p.last_fed = self.t

    def pen_tick(self, pen, minutes):
        al = pen.alive()
        if not al:
            return
        occ = len(al) / max(1, pen.cap)
        crowd = clamp((occ - C["comfort"]) / (1 - C["comfort"]), 0, C["max_crowd"])
        crush = clamp((occ - C["crush_occ"]) / (C["crush_full"] - C["crush_occ"]), 0, 1)
        f = pen.feed
        dmg = {p: 0.0 for p in al}
        vst = {p: 0.0 for p in al}
        if len(al) > 1:
            for p in al:
                if p.s <= C["fight_thr"]:
                    continue
                d = C["fight_h"] * (p.s - C["fight_thr"]) / (1 - C["fight_thr"])
                calm = [q for q in al if q is not p and q.s <= C["fight_thr"]]
                if calm:
                    v = min(calm, key=lambda q: q.w)
                    dmg[v] += d * C["victim_share"]
                    vst[v] += C["victim_s"]
                    dmg[p] += d * (1 - C["victim_share"])
                else:
                    dmg[p] += d
        for p in al:
            p.t_in += minutes * 60
            starving = self.t - p.last_fed > C["feed_interval"] * C["starve_grace"]
            if starving:
                dw, dh, ds = C["starve_w"], C["starve_h"], C["starve_s"]
            else:
                dw, dh, ds = C["gain"][f], C["hp"][f], C["st"][f]
            ds += C["crowd_s"] * crowd if crowd > 0 else -C["relief"]
            if crush > 0:
                dh -= C["crush_h"] * crush
            dh -= dmg[p]
            ds += vst[p]
            if p.w > C["obese"]:
                dh -= C["obese_h"] * (p.w - C["obese"]) / 10
            if p.w < C["under"]:
                dh -= C["under_h"]
            p.w = clamp(p.w + dw * minutes, 1, C["max_w"])
            p.h = clamp(p.h + dh * minutes, 0, 1)
            floor = min(C["floor_max"], C["floor_rate"] * p.t_in / 60)
            p.s = clamp(p.s + ds * minutes, floor, 1)
        for p in [p for p in al if p.h <= 0]:
            self.kill(pen, p)

    # ------------------------------------------------------------------ PenCrises
    def crisis_tick(self, pen, dt):
        al = pen.alive()
        n = len(al)
        a = self.act - 1
        minutes = dt / 60
        avg_s = sum(p.s for p in al) / n if n else 0
        avg_h = sum(p.h for p in al) / n if n else 1
        dens = n / max(1, pen.cap)
        crowd = clamp((dens - C["c_comfort"]) / (C["c_sat"] - C["c_comfort"]), 0, 1)
        fr = 0.0
        if n >= 3:
            fr = C["f_crowd"] * crowd + C["f_stress"] * avg_s + (C["f_gm"] if pen.feed == 2 else 0)
            if self.t < pen.corr_until:
                fr *= C["corr_f"]
            fr *= C["risk"][a]
        dr = 0.0
        if n >= 2:
            dr = C["d_crowd"] * crowd + C["d_health"] * (1 - avg_h) + C["contam_w"] * pen.contam
            dr += C["d_cheap"] if pen.feed == 0 else C["d_gm"] if pen.feed == 2 else 0
            dr *= 1 + 0.5 * C["resist"] * pen.add_uses
            if self.t < pen.add_until:
                dr *= C["add_f"]
            dr *= C["risk"][a]
        decay = C["calm_decay"] * C["calm_act"][a] * minutes
        bu = C["base_unrest"][a] * minutes if n >= 3 and dens > C["base_unrest_dens"] else 0
        bi = C["base_inf"][a] * minutes if n >= 2 else 0
        calm = crowd <= 0 and avg_s < 0.3
        pen.unrest = max(0, pen.unrest - decay + bu) if calm else pen.unrest + fr * minutes + bu
        healthy = crowd <= 0 and avg_h > 0.7 and pen.contam == 0
        pen.infection = max(0, pen.infection - decay + bi) if healthy else pen.infection + dr * minutes + bi
        pen.unrest = min(pen.unrest, pen.th_u)
        pen.infection = min(pen.infection, pen.th_i)
        fight = n >= 3 and pen.unrest >= pen.th_u
        dis = n >= 2 and pen.infection >= pen.th_i
        if not (fight or dis):
            return
        if self.t < C["grace"] or self.t - self.last_global < C["gap"][a] or self.t - self.last_resolved < C["post_gap"][a]:
            return
        if self.t - pen.last_crisis < C["pen_cd"]:
            return
        if dis:
            plague = pen.contam >= C["plague_contam"] or (self.act >= 3 and crowd > 0.5 and self.rng.random() < C["act3_plague"])
            self.crisis(pen, "plague" if plague else "disease")
            pen.infection = 0
        else:
            self.crisis(pen, "fight")
            pen.unrest = 0
        pen.th_u, pen.th_i = pen.roll(), pen.roll()
        pen.last_crisis = self.last_global = self.last_resolved = self.t

    def cost(self, base):
        return max(1, round(base * math.pow(max(1, self.tm), 0.5)))

    def pay(self, c):
        if self.res["Money"] >= c:
            self.res["Money"] -= c
            self.spent_crisis += c
            return True
        return False

    def crisis(self, pen, kind):
        al = pen.alive()
        n = len(al)
        choice = self.strat["crisis"](self, pen, kind)
        self.log(f"CRISIS {kind} in pen ({n} units) -> {choice}")
        if kind == "fight":
            al.sort(key=lambda p: -p.s)
            inv = clamp(round(n * 0.25), min(2, n), min(4, n))
            brawl = al[:inv]
            for p in brawl:
                p.h = clamp(p.h - 0.25, 0, 1)
                p.s = clamp(p.s + 0.2, 0, 1)
            if choice == "pay" and self.pay(self.cost(C["corr_cost"] * n)):
                for p in pen.alive():
                    p.h = clamp(p.h - 0.08, 0, 1)
                    p.s = clamp(p.s + 0.05, 0, 1)
                pen.corr_until = self.t + C["corr_dur"]
            elif choice == "cull":
                inst = clamp(round(n * 0.15), 1, min(3, n))
                for p in sorted(pen.alive(), key=lambda p: -p.s)[:inst]:
                    self.kill(pen, p)
                for p in pen.alive():
                    p.s = clamp(p.s - 0.1, 0, 1)
            else:  # cover-up
                v = sorted([p for p in brawl if p.alive], key=lambda p: p.h)[:1]
                for p in v:
                    self.kill(pen, p)
                for p in pen.alive():
                    p.s = clamp(p.s + 0.15, 0, 1)
                pen.unrest = pen.th_u * 0.45
                self.covered += 1
        elif kind == "disease":
            al.sort(key=lambda p: p.h)
            sick = al[:clamp(round(n * 0.25), 1, n)]
            for p in sick:
                p.h = min(p.h, 0.35)
            c = self.cost(round(C["add_cost"] * n * (1 + C["resist"] * pen.add_uses)))
            if choice == "cull":
                for p in sick:
                    self.kill(pen, p)
                pen.contam = max(0, pen.contam - 1)
            elif choice == "pay" and self.pay(c):
                eff = 1 / (1 + C["resist"] * pen.add_uses)
                for p in pen.alive():
                    p.h = clamp(p.h + 0.3 * eff, 0, 1)
                pen.add_until = self.t + C["add_dur"] * eff
                pen.add_uses += 1
            else:
                self.cover_disease(pen, sick)
        else:
            al.sort(key=lambda p: p.h)
            aff = al[:clamp(round(n * 0.6), 1, n)]
            for p in aff:
                p.h = min(p.h, 0.25)
            c = self.cost(round(C["emerg_cost"] * n * (1 + C["resist"] * pen.add_uses)))
            if choice == "cull":
                for p in pen.alive():
                    self.kill(pen, p)
                pen.contam = 0
                pen.delayed.clear()
            elif choice == "pay" and self.pay(c):
                lost = max(1, round(len(aff) * 0.25))
                for p in aff[:lost]:
                    self.kill(pen, p)
                for p in pen.alive():
                    p.h = clamp(p.h + 0.35, 0, 1)
                pen.contam = 0
                pen.add_uses += 2
                pen.add_until = self.t + C["add_dur"]
            else:
                for p in aff[::2]:
                    self.kill(pen, p)
                pen.contam += 1
                for o in self.pens:
                    if o is not pen:
                        o.infection = min(o.th_i, o.infection + 0.5)
                        o.contam += 1
                self.covered += 1

    def cover_disease(self, pen, sick):
        pen.contam += 1
        for p in sick:
            if p.alive:
                p.h = min(p.h, 0.25)
                if self.rng.random() < C["cover_chance"]:
                    pen.delayed.append((self.t + self.rng.uniform(*C["cover_delay"]), p))
        for o in self.pens:
            if o is not pen:
                o.infection = min(o.th_i, o.infection + 0.25)
        self.covered += 1

    # ------------------------------------------------------------------ Butcher / Plant
    def butcher_tick(self, dt):
        if self.b_cur is None:
            if not self.butcher_q:
                return
            self.b_cur = self.butcher_q.pop(0)
            self.b_timer = C["b_base"] + C["b_perkg"] * self.b_cur.w
        self.b_timer -= dt
        if self.b_timer <= 0:
            p = self.b_cur
            self.b_cur = None
            raw = 0.0 if p.w < C["min_slaughter"] else max(0.0, p.w - C["yield_base"]) * C["meat_per_kg"]
            factor = C["yield_zero"] + (1 - C["yield_zero"]) * clamp(p.h, 0, 1)
            total = raw * factor + self.b_carry
            meat = int(total)
            self.b_carry = total - meat
            self.b_store += meat
            self.processed += 1

    def reserved_meat(self):
        return sum(o["amount"] - o["delivered"] for o in self.orders if o["state"] == "acc" and o["product"] == "Meat")

    def plant_tick(self, pl, dt):
        if not pl["running"]:
            if not pl["on"] or pl["batches"] >= C["plant_store"]:
                return
            mi, out, sec = C["recipes"][pl["product"]]
            if self.res["Meat"] - self.reserved_meat() < mi:
                return
            self.res["Meat"] -= mi
            pl["running"], pl["timer"] = True, sec
        pl["timer"] -= dt
        if pl["timer"] <= 0:
            mi, out, sec = C["recipes"][pl["product"]]
            pl["running"] = False
            pl["stored"][pl["product"]] = pl["stored"].get(pl["product"], 0) + out
            pl["batches"] += 1

    # ------------------------------------------------------------------ Orders
    def has_plant(self):
        return len(self.plants) > 0

    def spawn_offer(self):
        a = self.act
        first = self.offers_spawned < C["first_meat_offers"]
        names = [k for k, v in C["products"].items()]
        if first:
            name = "Meat"
        else:
            def wt(k, avoid):
                w = C["products"][k][2][a - 1]
                if k != "Meat" and not self.has_plant():
                    w = 0
                if avoid and any(o["product"] == k for o in self.orders):
                    w = 0
                return w
            name = None
            for avoid in (True, False):
                tot = sum(wt(k, avoid) for k in names)
                if tot > 0:
                    r = self.rng.random() * tot
                    for k in names:
                        r -= wt(k, avoid)
                        if r <= 0:
                            name = k
                            break
                    name = name or names[-1]
                    break
            name = name or "Meat"
        base, price, _, _ = C["products"][name]
        vary = 1 + self.rng.uniform(-C["variation"], C["variation"])
        amount = max(1, math.ceil(base * self.tm * vary))
        if self.offers_spawned == 0:
            amount = min(amount, base)
        pf = C["pay"][a - 1]
        if self.penalise and self.offers_spawned > 0:
            pf *= 1 - C["decline_penalty"]
        self.penalise = False
        reward = max(5, round(amount * price * pf / 5) * 5)
        dl = C["deadline"][a - 1] * (1 + self.rng.uniform(-C["variation"], C["variation"]) * 0.5)
        if self.offers_spawned == 0:
            dl += C["first_bonus"]
        dl = round(dl / 5) * 5
        self.offers_spawned += 1
        self.orders.append(dict(product=name, amount=amount, delivered=0, reward=reward, deadline=dl,
                                left=dl, offer=C["offer_window"], state="off", auto=a >= 2, can_decline=a < 3))

    def close(self, o, delay):
        self.orders.remove(o)
        if len(self.orders) + len(self.refills) < C["slots"]:
            self.refills.append(delay)

    def orders_tick(self, dt):
        while len(self.orders) + len(self.refills) < C["slots"]:
            self.refills.append(C["refill_done"])
        for i in range(len(self.refills) - 1, -1, -1):
            self.refills[i] -= dt
            if self.refills[i] <= 0 and len(self.orders) < C["slots"]:
                self.refills.pop(i)
                self.spawn_offer()
        for o in list(self.orders):
            if o["state"] == "off":
                self.strat["decide"](self, o)
                if o not in self.orders or o["state"] != "off":
                    continue
                o["offer"] -= dt
                if o["offer"] <= 0:
                    if o["auto"]:
                        o["state"], o["left"] = "acc", o["deadline"]
                    elif self.act == 1:
                        # Act 1: the first lapse is free, later lapses use a decline; none left -> Corporate accepts.
                        self.lapses += 1
                        if self.lapses == 1:
                            self.close(o, C["refill_decline"])
                        elif self.declines > 0:
                            self.declines -= 1
                            self.close(o, C["refill_decline"])
                        else:
                            o["state"], o["left"] = "acc", o["deadline"]
                    else:
                        self.close(o, C["refill_decline"])
            elif o["state"] == "acc":
                o["left"] -= dt
                if o["left"] <= 0:
                    self.missed += 1
                    self.log(f"MISSED {o['product']} {o['delivered']}/{o['amount']}  (strike {self.missed})")
                    self.close(o, C["refill_miss"])

    def accept(self, o):
        o["state"], o["left"] = "acc", o["deadline"]

    def decline(self, o):
        if not o["can_decline"] or self.declines == 0:
            return False
        self.declines -= 1
        self.penalise = self.act >= 2
        self.close(o, C["refill_decline"])
        return True

    def deliver(self):
        for o in list(self.orders):
            if o["state"] != "acc":
                continue
            k = o["product"]
            give = min(o["amount"] - o["delivered"], self.res[k])
            if give > 0:
                self.res[k] -= give
                o["delivered"] += give
                if o["delivered"] >= o["amount"]:
                    self.res["Money"] += o["reward"]
                    self.income += o["reward"]
                    self.completed += 1
                    if self.first_done_at is None:
                        self.first_done_at = self.t
                    self.log(f"DONE {k} x{o['amount']} +${o['reward']}")
                    self.close(o, C["refill_done"])

    # ------------------------------------------------------------------ main loop
    def run(self, minutes=20):
        end = sum(C["act_len"])
        crisis_timer = 0.0
        player_timer = 0.0
        while self.t < end and self.ended is None:
            self.t += DT
            if self.act != self.last_act:
                self.last_act = self.act
                self.declines = C["decline_quota"][self.act - 1]
                for o in self.orders:
                    if o["state"] == "off":
                        o["auto"], o["can_decline"] = self.act >= 2, self.act < 3
                self.log(f"=== ACT {self.act}  x{self.tm}")
            self.feed_timer += DT
            if self.feed_timer >= C["feed_interval"]:
                self.feed_timer -= C["feed_interval"]
                self.feed_all()
            for pen in self.pens:
                self.pen_tick(pen, DT / 60)
                for (at, p) in list(pen.delayed):
                    if self.t >= at:
                        pen.delayed.remove((at, p))
                        if p.alive and p in pen.pigs:
                            self.kill(pen, p)
            crisis_timer += DT
            if crisis_timer >= 1.0:
                for pen in self.pens:
                    self.crisis_tick(pen, crisis_timer)
                crisis_timer = 0.0
            self.butcher_tick(DT)
            for pl in self.plants:
                self.plant_tick(pl, DT)
            self.orders_tick(DT)
            player_timer += DT
            if player_timer >= self.strat.get("reaction", 3.0):
                player_timer = 0.0
                self.strat["play"](self)
                self.corporate_advance()
            if self.missed >= C["strike_limit"]:
                self.ended = "TERMINATED"
            if int(self.t) % 60 == 0 and abs(self.t - int(self.t)) < 1e-9:
                alive = sum(len(p.alive()) for p in self.pens)
                self.cash_log.append(self.res["Money"])
                self.log(f"   ${self.res['Money']:4d}  pens {len(self.pens)} units {alive:2d}  meat {self.res['Meat']:2d} "
                         f"done {self.completed} missed {self.missed} dead {self.dead}")
        if self.ended is None:
            self.ended = "PROMOTED"
        self.log(f"END {self.ended}: income ${self.income}, pigs ${self.spent_pigs}, feed ${self.spent_feed}, "
                 f"build ${self.spent_build}, crises ${self.spent_crisis}, processed {self.processed}, dead {self.dead}, "
                 f"covered {self.covered}, orders {self.completed} done / {self.missed} missed")
        return self

    def corporate_advance(self):
        if self.advance_act >= self.act:
            return
        alive = sum(len(p.alive()) for p in self.pens)
        stock = sum(self.res[k] for k in ("Meat", "Mince", "Sausage", "Fillet")) + self.b_store
        if self.res["Money"] < self.pig_price() and alive == 0 and stock == 0:
            self.advance_act = self.act
            self.res["Money"] += C["advance"]
            self.advances += 1
            self.log(f"CORPORATE ADVANCE +${C['advance']}")


# ----------------------------------------------------------------------------------------------- strategies
def make_player(feed, occ_target, harvest_w, crisis_pref, build_pens=True, max_pens=4, plant=True, reserve=20):
    def crisis(sim, pen, kind):
        return crisis_pref(sim, pen, kind)

    def decide(sim, o):
        k = o["product"]
        if k == "Meat" or sim.has_plant():
            sim.accept(o)
        elif not sim.decline(o):
            sim.accept(o)

    def play(sim):
        # collect butcher and plants
        if sim.b_store:
            sim.res["Meat"] += sim.b_store
            sim.b_store = 0
        for pl in sim.plants:
            for k, v in pl["stored"].items():
                sim.res[k] += v
            pl["stored"], pl["batches"] = {}, 0
        # retool / switch plants on demand
        need = {}
        for o in sim.orders:
            if o["state"] == "acc" and o["product"] != "Meat":
                need[o["product"]] = need.get(o["product"], 0) + o["amount"] - o["delivered"] - sim.res[o["product"]]
        for pl in sim.plants:
            want = [k for k, v in sorted(need.items(), key=lambda kv: -kv[1]) if v > 0]
            if want:
                if pl["product"] != want[0] and not pl["running"]:
                    pl["product"] = want[0]
                pl["on"] = True
            else:
                pl["on"] = False
        sim.deliver()
        price = sim.pig_price()
        # send ready pigs
        for pen in sim.pens:
            for p in list(pen.alive()):
                if p.w >= harvest_w:
                    pen.pigs.remove(p)
                    sim.butcher_q.append(p)
        # feed buffer: 60 s of rations for every pen on this feed
        need_r = sum(len(p.alive()) for p in sim.pens) * 60 / C["feed_interval"] * 1.0
        key = f"Feed{feed}"
        while sim.res[key] < need_r and sim.res["Money"] >= sim.sack_price(feed):
            sim.res["Money"] -= sim.sack_price(feed)
            sim.spent_feed += sim.sack_price(feed)
            sim.res[key] += C["sack_size"]
        # build a plant once there is spare cash after the first delivery
        if plant and not sim.plants and sim.completed >= 1 and sim.res["Money"] >= C["plant_cost"] + reserve + price * 2:
            sim.res["Money"] -= C["plant_cost"]
            sim.spent_build += C["plant_cost"]
            sim.plants.append(dict(product="Mince", on=True, running=False, timer=0, stored={}, batches=0))
            sim.log("BUILD plant")
        # buy pigs up to the target occupancy, keeping enough cash to feed every unit to harvest weight
        rp = sim.sack_price(feed) / C["sack_size"]
        def feed_to_harvest(w):
            return max(0.0, harvest_w - w) / C["gain"][feed] * 60 / C["feed_interval"] * rp
        committed = sum(feed_to_harvest(p.w) for pen in sim.pens for p in pen.alive()) - sim.res[key] * rp
        for pen in sim.pens:
            pen.feed = feed
            target = max(1, int(pen.cap * occ_target + 1e-6))
            target = min(target, pen.hard)
            while len(pen.alive()) < target:
                cost_new = price + feed_to_harvest(45)
                if sim.res["Money"] - max(0.0, committed) - reserve < cost_new:
                    break
                sim.res["Money"] -= price
                sim.spent_pigs += price
                committed += feed_to_harvest(45)
                sim.add_pig(pen, Pig(sim.rng.uniform(*C["new_pig_w"])))
        # build another pen when all pens are stocked and cash allows
        if build_pens and sim.completed >= 2 and len(sim.pens) < max_pens and sim.res["Money"] >= C["pen_cost"] + reserve + price * 3:
            if all(len(p.alive()) >= int(p.cap * occ_target) for p in sim.pens):
                sim.res["Money"] -= C["pen_cost"]
                sim.spent_build += C["pen_cost"]
                np_ = Pen(sim)
                np_.feed = feed
                sim.pens.append(np_)
                sim.log(f"BUILD pen #{len(sim.pens)}")

    return dict(feed=feed, crisis=crisis, decide=decide, play=play)


def humane_crisis(sim, pen, kind):
    return "pay"          # medicate / correction when affordable, else the code's fallback (cover-up)


def cruel_crisis(sim, pen, kind):
    # Cheapest option that does not snowball: cover up while the pen is clean, cull once it is contaminated.
    if kind == "fight":
        return "cover"
    return "cull" if pen.contam >= 1 else "cover"


STRATS = {
    # Humane: standard feed, comfortable stocking (60%), harvest at market weight, pays for treatment.
    "humane": make_player(feed=1, occ_target=0.6, harvest_w=90, crisis_pref=humane_crisis),
    # Cruel: GrowMax, density optimization (120%), harvest heavy, cover-ups (cull once a pen is contaminated).
    "cruel": make_player(feed=2, occ_target=1.2, harvest_w=100, crisis_pref=cruel_crisis),
    # Every corner cut: GrowMax at the 150% hard limit, cover-ups.
    "cruel_max": make_player(feed=2, occ_target=1.5, harvest_w=100, crisis_pref=cruel_crisis),
    # Thrifty: cheap feed at 100%.
    "cheap": make_player(feed=0, occ_target=1.0, harvest_w=90, crisis_pref=cruel_crisis),
}


def first_order_check():
    """How fast can a new player fill the first (4 Meat) order? Starter units at 70 kg, standard feed."""
    out = []
    for starter in (True, False):
        s = Sim(STRATS["humane"], seed=3, starter=starter)
        if not starter:
            for _ in range(4):
                s.add_pig(s.pens[0], Pig(45))
            s.res["Money"] -= 4 * C["pig_price"]
        # naive new player: waits for "ready" (90 kg) before sending
        s.run()
        out.append((starter, s.first_done_at))
    return out


def summary(seeds=30):
    print(f"{'strategy':10s} {'result':>10s} {'end min':>7s} {'done':>5s} {'dead':>5s} "
          f"{'cover':>5s} {'cash@7':>6s} {'cash@14':>7s} {'cash end':>8s} {'adv':>4s}")
    for name, strat in STRATS.items():
        rows = []
        for seed in range(1, seeds + 1):
            s = Sim(strat, seed=seed)
            miss_by_act = []

            def hook(sim=s):
                return sim.missed
            # run with act checkpoints
            end = sum(C["act_len"])
            checkpoints = [C["act_len"][0], C["act_len"][0] + C["act_len"][1], end]
            s.run()
            rows.append(s)
        promoted = sum(1 for r in rows if r.ended == "PROMOTED")
        end_t = sum(r.t for r in rows) / len(rows) / 60
        cash = lambda r, m: r.cash_log[m - 1] if len(r.cash_log) >= m else float("nan")
        avg = lambda f: sum(f(r) for r in rows) / len(rows)
        print(f"{name:10s} {promoted:>3d}/{len(rows)} prm {end_t:7.1f} {avg(lambda r: r.completed):5.1f} "
              f"{avg(lambda r: r.dead):5.1f} {avg(lambda r: r.covered):5.1f} {avg(lambda r: cash(r, 7)):6.0f} "
              f"{avg(lambda r: cash(r, 14)):7.0f} {avg(lambda r: r.res['Money']):8.0f} {avg(lambda r: r.advances):4.1f}")
        terms = sorted(r.t / 60 for r in rows if r.ended == "TERMINATED")
        if terms:
            print(f"{'':10s}   terminated at minutes: {', '.join(f'{x:.1f}' for x in terms)}")


if __name__ == "__main__":
    if len(sys.argv) > 2 and sys.argv[1] == "-v":
        Sim(STRATS[sys.argv[2]], seed=int(sys.argv[3]) if len(sys.argv) > 3 else 1, verbose=True).run()
    else:
        summary()
        for starter, t in first_order_check():
            label = "4 starter units @70 kg" if starter else "4 units bought @45 kg"
            print(f"first order filled ({label}, humane play): " + (f"{t / 60:.1f} min" if t else "never"))
