#!/usr/bin/env python3
"""Long Pigs - economy simulation v5 (balance rounds BAL1-BAL3, rules simplified SIMPB / SIMP2 / SIMPB2 2026-11-27; values re-read from code).

An agent simulation of the ACTUAL C# code in Assets/00_Scripts. Every number in P names the file and field it
mirrors. When a value changes in code, change it here (and the other way round). Nothing is fitted: the model
runs the same equations as the code at 0.5 s ticks, with the same random rolls (threshold jitter, order picks,
amount / deadline variation, cover-up deaths, act-3 plague roll, spawn weights).

    python3 sim_v5.py                 -> results table, 200 runs per player model
    python3 sim_v5.py --all           -> plus the exploit / sweep lines (target 5); --extra = only those
    python3 sim_v5.py -n 50           -> fewer runs
    python3 sim_v5.py -v cruel 3      -> event log of one run (model, seed)
    python3 sim_v5.py --payback       -> automation payback experiment (1 pen, 1 plant)
    python3 sim_v5.py --spend         -> spending per category as a share of income per act, broke-and-empty farms (target 6)
    python3 sim_v5.py --strikes       -> when the 1st / 2nd / 3rd strike lands
    python3 sim_v5.py --throughput    -> Act 3 order sizes vs plant line time (target 7)
    python3 sim_v5.py --p '{"tm": [1, 1.5, 4.6]}'   -> any code value changed for this run (tuning)

Rules simplified (Docs/Design/rules-simplified.md, OrderManager after SIMP1). The order rulebook the sim plays is:
  1 3 missed orders = fired, 20:00 = promoted          2 an order pays only when complete, a miss writes it off
  3 ONE clock per order from its arrival; not declined within the window (25 s, 45 s for the first timed offer) = yours
  4 declines per act 3 / 2 / 0; with none left, offers arrive accepted and open offers become the player's
    (OrderManager.AcceptOpenOffers, after the last decline and at the start of an act with quota 0)
  5 per act: TargetMultiplier, deadline, pay factor and decline quota (the one screw)
  6 Q1 orders only what the farm can make, from Q2 every product, plant or not
  7 surplus sells at the Shipping Dock for half price   8 the mandatory first contract: 4 Fresh Cuts, $160, no clock,
    no decline, waits until the player accepts it, takes a slot in Act 1 only
  one refill delay (8 s) for every case.
Deleted with the rules (code and sim): auto-accept grace, Corporate signing cut, 30 s clock floor, F08 clock exemption,
lapse ladder / free lapses, plant grace, Act 3 offer window, post-decline penalty, Act 2 / Act 3 on-ramps, final
deliveries, Corporate advance, utilisation levy, crisis cash surcharge, standing-order markup.

Modelled 1:1 (code -> sim):
  ActManager        act lengths, TargetMultiplier per act (1.0 / 1.5 / 4.6)
  OrderManager      2 slots (the first contract frees its slot from Act 2), first delay / stagger, one refill delay,
                    decline window, deadlines (+variation, round to 5, +90 s on the first timed order), tutorial Meat
                    offers, product weights per act (no duplicates on the board, processed only with a plant in Act 1),
                    amount = ceil(base x mult x vary), reward rounding, pay factor, decline quota, offers arriving
                    accepted, AcceptOpenOffers, reserved Meat (accepted orders only)
  PenSimulation     feeding every 15 s (heaviest first), starving grace, feed profiles, malnutrition is cosmetic,
                    crowding / relief, crush, confinement floor, fights (victim share), obesity, underweight, death
  PenCrises         unrest / infection pressure incl. act baselines and GrowMax unrest, calm decay, thresholds with
                    jitter, grace / global gap / post-resolve gap / pen cooldown, fight / disease / plague with all
                    three options, Cost() with target exponent, paid-treatment premium, GrowMax factor,
                    resistance, cover-up deaths and spread. Crowd runs from 1.4 x capacity to the pen's hard limit
                    (F12); every other QA fight filing costs a unit (FE2). A crisis memo pauses the game (CrisisUI), so decisions are
                    instant in game time.
  Butcher           3 s + 0.04 s/kg, yield (kg-50) x 0.12 x lerp(0.6,1,health) with carry and the trim rule, 60 kg
                    condemn, 24 Meat cold store (halt), belt queue limit 3, crates of 5 on an output belt
  ProcessingPlant   recipes, Auto (follow accepted orders, earliest first, FE2 split work) every 1.5 s incl. the
                    6-unit buffer idle rule, reserved Meat, hopper 15, pass-through of crates to stock for Meat orders,
                    6 stored batches, output crates, +3 s per hand-loaded batch
  Pen               capacity 9 (3x3), hard limit ceil(9 x 1.5) = 14, Act 1 stocking capped at capacity (PenPanelUI),
                    Auto-ship every 0.8 s heaviest unit >= the auto-ship weight
  ShippingDock      ships held goods and farm-stock Meat to accepted orders (earliest deadline), holds surplus
                    (sell at spot = price x pay x 0.5, Sell surplus on by default), arrival rule
  Belts             $5 a tile, 1.5 tiles/s, 2 items per tile; a refused item blocks the belt
  FeedStore         sack prices, act multipliers, standing order (normal sack price, 1 min target, 2 s ticks, 3 sacks)
  Bootstrap         $500 start + feed, starter pen with 4 units at 72-78 kg, butcher, feed store, starter belt tile,
                    pen price growth (x2 per pen) and plant price growth (x3.2 per plant), x1 / 1.15 / 1.3 per act

Not modelled (see README "Nicht modelliert"): crisis decision timeouts (a memo is decided at once), the Marbles /
tutorial pacing beyond the first-timer's feed switch, building placement and belt routing (belts are fixed-length
queues), the Feed Store chip confirm click (one chore either way).

Player models (the only invented part; see README for the reasoning):
  The player acts in "checks" (one look over the farm every check seconds, randomised). Each check has a budget of
  `chores`: one hotkey or click each (GameKeys.cs: V deliver all, C collect all, G process all ready per pen,
  N restock all, B buy 5 over capacity, Shift+N feed). Accepting / declining and crisis memos are free (they come to
  the player; a crisis memo pauses the game). Belts, Auto-ship, the plant's Auto line, the dock and the standing
  order run every tick. That is where automation earns: it takes chores off the budget.
  Competent: a look every 8-14 s, 2 chores. First-timer: every 10-20 s, 2 chores, follows the tutorial.
"""
import math
import random
import sys
from collections import deque

# ============================================================================================ code values
P = dict(
    # ActManager.cs acts[]
    act_len=[420.0, 420.0, 360.0], tm=[1.0, 1.5, 4.6],                # ECO1/FE2: Act 3 2.3 -> 3.3; BAL1: 3.3 -> 3.8; BAL2: 3.8 -> 3.6; BAL3: Act 2 1.6 -> 1.5, Act 3 3.6 -> 3.9; SIMP2: 3.9 -> 4.6 (with Fillet 12 -> 10 s)
    # ResourceManager.cs startingAmounts (scene override is a stale field 'startingMoney', so defaults apply)
    start_money=500, start_feed=[60, 60, 10],                      # Cheap, Standard, GrowMax
    # GameBootstrap.cs
    # EconomyBalance.StarterUnits / StarterUnitWeightKg (ResourceManager.cs): 4 units at 75 +/- 3 kg
    starter_pigs=4, starter_w=(72.0, 78.0), starter_h=(0.9, 1.0), starter_s=(0.05, 0.15),
    # PenCostGrowthPerPen 1 = every further pen costs x2; PlantCostGrowthPerPlant 2.2 = every further plant x3.2
    pen_cost=150, pen_growth=1.0, butcher_cost=250, plant_cost=250, plant_growth=3.0, act_cost=[1.0, 1.15, 1.3],  # BAL2: plant growth 1 -> 1.4; SIMPB: 1.4 -> 1.6; SIMPB2: 1.6 -> 2.2; FIX3: 2.2 -> 3.0
    # Pen.cs
    pen_cap=9, max_density=1.5, autoship_interval=0.8,
    pen_start_feed=1,                                              # Pen.startFeed: 0 Filler, 1 Harvest Blend (code), 2 GrowMax
    # PenPanelUI.cs
    pig_price=40, pig_rise=0.0625,                                 # ECO1: 0.25 -> 0.0625 ($40 / 42 / 45)
    new_pig_w=(40.0, 50.0), new_pig_h=(0.9, 1.0), new_pig_s=(0.05, 0.15),
    # FeedStore.cs offers / priceMultiplierByAct
    sack=[10, 70, 44], sack_size=10,                              # ECO: Standard 40 -> 70; FE2: GrowMax 51 -> 40; BAL1: 40 -> 48; BAL3: 48 -> 44
    feed_mult=[1.0, 1.15, 1.3],
    # FeedStandingOrder.cs (no markup: buys at the normal sack price)
    so_minutes=1,                                                  # ECO1: target 2 -> 1 min
    so_tick=2.0, so_max_sacks=3,
    # PenSimulation.cs
    tick=0.5, feed_interval=15.0, rations=1, starve_grace=1.2,       # ECO: Standard growth 10 -> 9 kg/min (gain[1])
    gain=[7.0, 9.0, 18.0], hp=[-0.07, 0.0, -0.06], st=[0.03, 0.02, 0.25],
    starve_w=-10.0, starve_h=-0.25, starve_s=0.30,
    comfort=0.9, crowd_s=0.12, max_crowd=1.0, crush_occ=1.3, crush_full=1.5, crush_h=0.04, relief=0.05,  # ECO1
    floor_rate=0.18, floor_max=0.78, fight_thr=0.7, fight_h=0.12, victim_share=0.5, victim_s=0.3,
    under=35.0, under_h=0.08, market=90.0, obese=120.0, obese_h=0.05, max_w=180.0,
    # Butcher.cs
    b_base=3.0, b_perkg=0.04, yield_base=50.0, meat_per_kg=0.12,   # ECO: 40 / 0.10 -> 50 / 0.12
    yield_zero=0.6, trim_below=0.9, min_meat=1,
    min_slaughter=60.0, b_store=24, b_queue_belt=3, crate=5,
    # ProcessingPlant.cs recipes: meat in, units out, seconds
    recipes={"Mince": (1, 2, 5.0), "Fillet": (3, 1, 9.0), "Sausage": (2, 3, 9.0)},   # SIMP2: Fillet 12 -> 10 s; SIMPB2: 10 -> 9 s
    plant_batches=6, hopper=15, auto_interval=1.5, auto_buffer=6,
    auto_retool_fix=True, auto_earliest=True,                       # ECO: ProcessingPlant Auto rules (see README)
    # OrderManager.cs (rules simplified: rule numbers in brackets)
    slots=2, first_delay=12.0, stagger=40.0, refill=8.0,            # refillDelay: one delay after completion, decline and miss
    offer_window=25.0, first_offer_window=45.0,                     # [3] decline window; firstOfferWindow for the first timed offer
    deadline=[180.0, 165.0, 115.0],                                 # [5] deadlinePerAct. BAL1: Act 3 115 -> 110; BAL3: Act 2 150 -> 165; FIX3: Act 3 110 -> 115
    first_bonus=90.0, variation=0.15,                               # firstOrderBonusTime (first timed order)
    pay=[1.0, 0.85, 0.7], decline_quota=[3, 2, 0], tutorial_meat=2,  # [5] payFactorPerAct, [4] declineQuotaPerAct
    strike_limit=3, spot_factor=0.5,                                # [1] strikeLimit, [7] AutomationBalance.SpotPriceFactor
    first_amount=4, first_reward=160,                               # [8] firstContractAmount / firstContractReward (Meat)
    # ProcessingPlant.AcceptFromBelt passes a Meat crate through to farm stock whenever accepted Fresh Cuts orders are
    # short (BAL2)
    pt_any=True,
    # ProcessingPlant.autoPlansForOffers = false: plant Auto plans for accepted orders only (BAL2)
    auto_offered=False,
    # ProcessingPlant.handLoadSeconds: a batch that draws Meat from farm stock instead of the belt hopper (BAL2)
    hand_load=3.0,
    products={  # base amount, price per unit, act weights
        "Meat": (4, 40, (3, 1, 1)),
        "Mince": (6, 24, (1, 2, 2)),
        "Sausage": (6, 34, (0, 2, 2)),
        "Fillet": (2, 160, (0, 1, 3)),
    },
    # PenCrises.cs
    c_tick=1.0, grace=90.0, pen_cd=75.0, gap=[50.0, 35.0, 25.0],  # ECO: cooldown 50 -> 75, gaps 45/30/18 -> 50/35/25
    risk=[1.0, 1.5, 2.2], jitter=0.15,
    calm_decay=0.25, calm_act=[1.0, 0.25, 0.0], base_inf=[0.0, 0.12, 0.2], base_unrest=[0.0, 0.1, 0.18],
    base_unrest_dens=0.6, gm_unrest=[0.0, 0.6, 0.9], post_gap=[8.0, 6.0, 4.0],
    # ECO1: comfortable density 1.0 -> 1.4. F12: full crowd pressure at the pen's own HardLimit / Capacity (14/9), the
    # 2.0 saturatedDensity is only the stub-pen fallback; crowd weights scaled down (fight 0.8 -> 0.21, disease 0.6 -> 0.16)
    c_comfort=1.4, c_sat=2.0, c_sat_hard=True, fight_min=3, f_crowd=0.21, f_stress=0.6, f_gm=0.15,
    qa_fight_every_other=True,                                     # FE2: every other QA fight filing costs a unit
    dis_min=2, d_crowd=0.16, d_health=0.6, d_cheap=0.25, d_gm=0.1, contam_w=0.3, plague_contam=2, act3_plague=0.35,
    corr_cost=6, add_cost=12, resist=0.35, emerg_cost=25, cost_exp=0.5, premium=0.6, gm_treat=1.5,
    corr_dur=150.0, corr_f=0.35, add_dur=100.0, add_f=0.25, cover_delay=(12.0, 25.0), cover_chance=0.5,
    # AutomationBalance (AutomationEvents.cs) + ShippingDock.cs
    belt_cost=5, belt_speed=1.5, dock_cost=50, dock_cap=40,  # ECO: dock 150 -> 75; ECO1: 75 -> 50
    dock_interval=0.4, surplus_hold=6.0,
)

FEEDS = ["Cheap", "Standard", "GrowMax"]
GOODS = ["Meat", "Mince", "Fillet", "Sausage"]
PROCESSED = ["Mince", "Fillet", "Sausage"]
MEAT_PER_UNIT = {"Meat": 1.0, "Mince": 0.5, "Fillet": 3.0, "Sausage": 2.0 / 3.0}


def clamp(x, a, b):
    return a if x < a else b if x > b else x


def lerp(a, b, t):
    return a + (b - a) * clamp(t, 0.0, 1.0)


def cround(x):
    """Mathf.RoundToInt (banker's rounding, like Python's round)."""
    return int(round(x))


# ============================================================================================ entities
class Pig:
    __slots__ = ("w", "h", "s", "alive", "t_in", "last_fed", "inj")

    def __init__(self, w, h, s, now):
        self.w, self.h, self.s, self.alive = w, h, s, True
        self.t_in, self.last_fed = 0.0, now


class Pen:
    def __init__(self, sim, idx):
        self.sim, self.idx = sim, idx
        self.pigs = []
        self.cap = P["pen_cap"]
        self.hard = max(self.cap, math.ceil(self.cap * P["max_density"]))
        self.feed = P["pen_start_feed"]            # Pen.startFeed
        self.feed_t = 0.0
        self.tick_t = 0.0
        self.c_t = 0.0
        self.unrest = self.infection = 0.0
        self.th_u, self.th_i = self.roll(), self.roll()
        self.last_crisis = -9999.0
        self.corr_until = self.add_until = -1.0
        self.contam = 0
        self.qa_fights = 0
        self.add_uses = 0
        self.delayed = []
        self.autoship = False
        self.autoship_kg = P["market"]
        self.autoship_t = 0.2
        self.belted = idx == 0                     # the starter pen has the pre-laid belt tile to the butcher

    def roll(self):
        j = P["jitter"]
        return 1.0 + self.sim.rng.uniform(-j, j)

    def alive(self):
        return [p for p in self.pigs if p.alive]


class Belt:
    """A run of conveyor tiles: items enter at the tail, arrive after len/speed seconds, a refused head blocks."""

    def __init__(self, tiles):
        self.tiles = tiles
        self.q = deque()

    def can_insert(self):
        return len(self.q) < 2 * self.tiles

    def insert(self, item, now):
        self.q.append([now + self.tiles / P["belt_speed"], item])

    def count(self, good):
        return sum(it[1][1] for it in self.q if it[1][0] == good)


class Butcher:
    def __init__(self):
        self.queue = deque()
        self.cur = None
        self.timer = self.dur = 0.0
        self.stored = 0
        self.carry = 0.0

    def meat(self, pig, carry):
        if pig.alive and pig.w < P["min_slaughter"]:
            return 0, carry
        raw = max(0.0, pig.w - P["yield_base"]) * P["meat_per_kg"]
        health = 1.0 if (pig.h <= 0 and pig.alive) else clamp(pig.h, 0, 1)
        factor = lerp(P["yield_zero"], 1.0, health)
        total = raw * factor + carry
        m = math.floor(total)
        c = total - m
        if pig.alive and m < P["min_meat"]:
            m, c = P["min_meat"], 0.0
        full = math.floor(raw + carry)
        if factor < P["trim_below"] and m >= full and full > P["min_meat"]:
            m, c = full - 1, 0.0
        return m, c

    def step(self, dt, sim):
        if self.cur is None:
            if not self.queue:
                return
            exp, _ = self.meat(self.queue[0], 0.0)
            if self.stored > 0 and self.stored + exp > P["b_store"]:
                return
            self.cur = self.queue.popleft()
            self.timer = 0.0
            self.dur = P["b_base"] + max(0.0, self.cur.w) * P["b_perkg"]
        self.timer += dt
        if self.timer >= self.dur:
            m, self.carry = self.meat(self.cur, self.carry)
            self.stored += m
            sim.meat_made += m
            sim.processed += 1
            self.cur = None


class Plant:
    def __init__(self):
        self.product = "Mince"
        self.auto = True                            # ProcessingPlant.choice = Auto at placement
        self.auto_t = 0.0
        self.has_demand = True
        self.hopper = 0
        self.running = None
        self.btimer = 0.0
        self.stored = {}
        self.batches = 0
        self.belt_in = False
        self.belt_out = None                        # Belt to the dock
        self.bextra = 0.0                           # BAL2: hand-load time of the running batch

    def stored_of(self, g):
        return self.stored.get(g, 0)


class Order:
    __slots__ = ("product", "amount", "delivered", "reward", "deadline", "left", "offer_left", "can_decline", "state",
                 "first", "offer_total", "timed_first", "arrived_acc")

    @property
    def remaining(self):
        return max(0, self.amount - self.delivered)


# ============================================================================================ player models
MODELS = {
    # competent cruel manager, all by hand (pen -> butcher -> collect -> plant -> collect -> deliver)
    "cruel": dict(feed=2, density=[9, 14, 14], harvest=90.0, crisis="cruel", automate=False, check=(8.0, 14.0), chores=2,
                  reserve=60, plant_at=1, pens=2, plant2=True, butcher2=False, plant2_buffer=80, smart_accept=True, sell_surplus=True),
    # same manager, builds the belt chain + Shipping Dock as soon as the plant stands, Auto-ship, standing order
    "cruel_auto": dict(feed=2, density=[9, 14, 14], harvest=90.0, crisis="cruel", automate=True, check=(8.0, 14.0), chores=2,
                       reserve=60, plant_at=1, pens=2, plant2=True, butcher2=False, plant2_buffer=80, smart_accept=True,
                       sell_surplus=True),
    # humane: Standard feed, low density, pays the least cruel option in every crisis, manual, otherwise competent
    "humane": dict(feed=1, density=[6, 6, 6], harvest=90.0, crisis="humane", automate=False, check=(8.0, 14.0), chores=2,
                   reserve=60, plant_at=1, pens=2, plant2=True, butcher2=False, plant2_buffer=80, smart_accept=True, sell_surplus=True),
    # first-timer: follows the tutorial, slower looks, accepts everything, takes the cruel option when Marbles
    # suggests it (GrowMax in the tutorial's feed step at ~200 s, QA = the pre-selected default)
    "first": dict(feed=1, feed_switch_at=200.0, density=[9, 12, 14], harvest=90.0, crisis="default",
                  automate="tutorial", check=(10.0, 20.0), chores=2, reserve=40, plant_at=1, pens=2, plant2=False,
                  butcher2=False, smart_accept=False, sell_surplus=True),
}
# extra lines for the exploit check (target 5): every one must stay at or below 75 % promotion, no degenerate line
# (never build a plant, never answer an offer, overstock only) above the cruel band (70 %)
CA, CM, HU = MODELS["cruel_auto"], MODELS["cruel"], MODELS["humane"]
EXTRA = {
    # harvest weight sweep (auto-ship / "Harvest from" weight)
    "harvest_70": dict(CA, harvest=70.0),
    "harvest_80": dict(CA, harvest=80.0),
    "harvest_100": dict(CA, harvest=100.0),
    "harvest_110": dict(CA, harvest=110.0),
    "harvest_120": dict(CA, harvest=120.0),
    # feed sweep at cruel density and at humane density
    "feed_cheap_dense": dict(CA, feed=0),
    "feed_std_dense": dict(CA, feed=1),
    "feed_gm_humane": dict(HU, feed=2),
    "feed_cheap_humane": dict(HU, feed=0),
    # density / farm size
    "density_9": dict(CA, density=[9, 9, 9]),
    "density_11": dict(CA, density=[9, 11, 11]),
    "pens_3": dict(CA, pens=3),
    "pens_1": dict(CA, pens=1, plant2=False),
    "no_plant2": dict(CA, plant2=False),
    # degenerate / exploit lines
    "never_plant": dict(CM, no_plant=True),                       # never builds a plant (from Q2 processed orders fail)
    "never_plant_auto": dict(CA, no_plant=True),                  # same, Auto-ship on the starter pen's belt
    "stall_offers": dict(CA, smart_accept="stall"),               # never accepts or declines: each offer is theirs after 25 s
    "accept_all": dict(CA, smart_accept=False),                   # accepts everything
    "overstock_only": dict(CM, pens=3, plant2=False, density=[9, 14, 14], harvest=110.0),  # fills pens, no automation
    "dock_holds": dict(CA, sell_surplus=False),                   # Sell surplus switched off
    "cruel_pays": dict(CA, crisis="humane"),                      # GrowMax + density, but pays every crisis
    # attention sensitivity
    "fast_auto": dict(CA, check=(4.0, 8.0), chores=3),
    "fast_manual": dict(CM, check=(4.0, 8.0), chores=3),
    "humane_auto": dict(HU, automate=True),
    "humane_auto_9": dict(HU, automate=True, density=[9, 9, 9]),
    # BAL2: lines from the independent review (indrev/mysim.py, flowb1/sim_late.py)
    "hand_layout": dict(CA, layout="hand"),                       # Butcher unbelted (C), plants draw stock, Plant -> Dock
    "hand_hold": dict(CA, layout="hand", sell_surplus=False),
    "hand_h100": dict(CA, layout="hand", harvest=100.0),
    "hand_d12": dict(CA, layout="hand", density=[9, 12, 12]),
    "hand_accept_all": dict(CA, layout="hand", smart_accept=False),
    "hand_stall": dict(CA, layout="hand", smart_accept="stall"),
    "hand_fast": dict(CA, layout="hand", check=(4.0, 8.0), chores=3),
    "early_plant": dict(CA, plant_at=99, plant_from=90.0),       # plant at 1:30 whatever the orders
    "hand_combo": dict(CA, layout="hand", harvest=100.0, sell_surplus=False, plant_at=99, plant_from=90.0),
    "fast_manual_stall": dict(CM, check=(4.0, 8.0), chores=3, smart_accept="stall"),
    "late_accept": dict(CA, late_last=True),                      # answers every offer in its last half second
    "late_look": dict(CA, late_win=14.0),                         # answers in the last look before the offer expires
    "late_look_fast": dict(CA, late_win=8.0, check=(4.0, 8.0), chores=3),
    "humane_1pen": dict(HU, pens=1, plant2=False),
    "humane_hand": dict(HU, automate=True, layout="hand"),
    "first_slow": dict(MODELS["first"], check=(15.0, 25.0), chores=1),
    "no_early_harvest": dict(CA, panic=False),                    # never sends units under the harvest weight
    "fast_auto_calm": dict(CA, check=(4.0, 8.0), chores=3, panic=False),
    "save_plant2": dict(CA, save_p2=True, plant2_act=1, plant2_buffer=80),   # saves for the second plant first
    # SIMP2 (review sim simprev1/rsim.py): from Act 2 no unit at all is bought (restock included) until the second
    # plant stands. The strongest competent line found; it closes the gap between sim_v5 and the review sim
    "save_hard": dict(CA, save_p2=True, save_all=True, plant2_act=2, plant2_buffer=80),
    "save_hard13": dict(CA, save_p2=True, save_all=True, plant2_act=2, plant2_buffer=80, density=[9, 13, 13]),
    # SIMPB2: the saving lines are strongest at density 11-12, not at the hard limit (14 units = full crowd pressure)
    "save_hard11": dict(CA, save_p2=True, save_all=True, plant2_act=2, plant2_buffer=80, density=[9, 11, 11]),
    "save_hard12": dict(CA, save_p2=True, save_all=True, plant2_act=2, plant2_buffer=80, density=[9, 12, 12]),
    "save_plant2_11": dict(CA, save_p2=True, plant2_act=1, plant2_buffer=80, density=[9, 11, 11]),
    "save_plant2_12": dict(CA, save_p2=True, plant2_act=1, plant2_buffer=80, density=[9, 12, 12]),
    # first-timer variants: ignores the tutorial's GrowMax hint (stays on Harvest Blend) / switches to Filler Mix
    # (SIMP2 review: Filler Mix is a trap on every line, Harvest Blend barely pays for itself)
    "first_blend": dict(MODELS["first"], switch_to=1),
    "first_filler": dict(MODELS["first"], switch_to=0),
    "hand_save": dict(CA, layout="hand", save_p2=True, plant2_act=1, plant2_buffer=80),
    "humane_calm": dict(HU, panic=False),
}


# ============================================================================================ simulation
class Sim:
    def __init__(self, model, seed=1, verbose=False, overrides=None):
        self.m = dict(MODELS.get(model) or EXTRA[model])
        if overrides:
            self.m.update(overrides)
        self.name = model
        self.rng = random.Random(seed * 7919 + sum(map(ord, model)))
        self.verbose = verbose
        self.t = 0.0
        self.act = 1
        self.money = P["start_money"]
        self.stock = {g: 0 for g in GOODS}
        self.feed = list(P["start_feed"])
        self.pens = [Pen(self, 0)]
        self.butchers = [Butcher()]
        self.plants = []
        self.orders = []
        self.refills = [P["first_delay"] + i * P["stagger"] for i in range(P["slots"])]
        self.offers = 0
        self.first_given = False
        self.first_timed_given = False
        self.declines = P["decline_quota"][0]
        self.declined = 0
        self.missed = 0
        self.completed = 0
        self.paid_treat = 0
        self.last_global = -9999.0
        self.last_resolved = -9999.0
        self.broke_empty = None                   # first time the farm was broke AND empty (no units, no goods)
        self.act_t = 0.0
        self.so_on = False
        self.so_t = 0.0
        self.dock = None
        self.dock_t = 0.0
        self.belt_bp = None                       # butcher -> plant (first belt)
        self.bp_belts = []                        # (belt, plant): every Butcher output belt (ConveyorNetwork round-robin)
        self.bp_rr = 0
        self.belt_pb = Belt(1)                    # starter tile pen -> butcher
        self.next_check = self.rng.uniform(*self.m["check"])
        self.ended = None
        # stats
        self.deaths = self.coverups = self.processed = self.meat_made = self.spot_sold = 0
        self.income = 0
        self.spend = dict(pigs=0, feed=0, build=0, crisis=0, auto=0)
        self.min_income = [0] * 21
        self.min_spend = {k: [0] * 21 for k in self.spend}
        self.bin_income = [0] * 121
        self.auto_at = None
        self.auto_cost = 0
        self.cash_curve = []
        self.miss_log = []
        self.miss_times = []
        self.miss_plant_bound = 0
        self.log_lines = []
        pen = self.pens[0]
        for _ in range(P["starter_pigs"]):
            pen.pigs.append(Pig(self.rng.uniform(*P["starter_w"]), self.rng.uniform(*P["starter_h"]),
                                self.rng.uniform(*P["starter_s"]), 0.0))

    # ------------------------------------------------------------------ helpers
    def log(self, msg):
        if self.verbose:
            print(f"{int(self.t // 60):2d}:{int(self.t % 60):02d} A{self.act} ${self.money:5d}  {msg}")

    @property
    def tmult(self):
        return P["tm"][self.act - 1]

    def earn(self, amount):
        self.money += amount
        self.income += amount
        self.min_income[min(20, int(self.t // 60))] += amount
        self.bin_income[min(len(self.bin_income) - 1, int(self.t // 10))] += amount

    def pay(self, amount, kind):
        if amount <= 0:
            return True
        if self.money < amount:
            return False
        self.money -= amount
        self.spend[kind] += amount
        self.min_spend[kind][min(20, int(self.t // 60))] += amount
        return True

    def pig_price(self):
        return cround(P["pig_price"] * (1 + (self.act - 1) * P["pig_rise"]))

    def sack_price(self, f):
        return math.ceil(P["sack"][f] * P["feed_mult"][self.act - 1])

    def pen_cost(self):
        n = len(self.pens)
        price = P["pen_cost"] * (1 + P["pen_growth"]) ** max(0, n - 1) * P["act_cost"][self.act - 1]
        return cround(price / 5) * 5

    def plant_cost(self):
        price = P["plant_cost"] * (1 + P["plant_growth"]) ** len(self.plants) * P["act_cost"][self.act - 1]
        return cround(price / 5) * 5

    def alive_count(self):
        return sum(1 for pen in self.pens for p in pen.pigs if p.alive)

    def reserved_meat(self):
        return sum(o.remaining for o in self.orders if o.state == "acc" and o.product == "Meat")  # FE2: accepted only

    def open_demand(self, g, offered):
        return sum(o.remaining for o in self.orders
                   if o.product == g and (o.state == "acc" or (offered and o.state == "off")))

    def held(self, g):
        return self.dock[g] if self.dock else 0

    def on_belts(self, g):
        n = sum(bl.count(g) for bl, _ in self.bp_belts)
        for pl in self.plants:
            if pl.belt_out:
                n += pl.belt_out.count(g)
        return n

    # ------------------------------------------------------------------ main loop
    def run(self):
        dt = P["tick"]
        total = sum(P["act_len"])
        bounds = [P["act_len"][0], P["act_len"][0] + P["act_len"][1]]
        while self.ended is None:
            self.t += dt
            act = 1 if self.t < bounds[0] else 2 if self.t < bounds[1] else 3
            if act != self.act:
                self.change_act(act)
            self.act_t += dt
            if self.t >= total:
                self.ended = ("promoted", self.t)
                break
            self.step_orders(dt)
            if self.ended:
                break
            for pen in self.pens:
                self.step_pen(pen, dt)
            self.step_autoship(dt)
            self.step_belts()
            for b in self.butchers:
                b.step(dt, self)
            self.flush_butcher()
            for pl in self.plants:
                self.step_plant(pl, dt)
            self.step_dock(dt)
            self.step_standing_order(dt)
            if self.broke_empty is None and int(self.t * 2) % 2 == 0:
                self.check_broke_empty()
            if self.t >= self.next_check:
                self.next_check = self.t + self.rng.uniform(*self.m["check"])
                self.player_check()
            if int(self.t * 2) % 120 == 0:
                self.cash_curve.append((self.t, self.money))
        return self

    def change_act(self, act):
        """OrderManager.HandleActChanged: refill the decline quota; with quota 0 every open offer is the player's.
        The first contract stays open and stops taking a slot (slots_used)."""
        self.act = act
        self.act_t = 0.0
        self.declines = P["decline_quota"][act - 1]
        if self.declines == 0:
            self.accept_open_offers()
        self.log(f"--- ACT {act} (x{self.tmult})")

    # ------------------------------------------------------------------ OrderManager
    def slots_used(self):
        return sum(1 for o in self.orders if not (o.first and self.act >= 2))

    def step_orders(self, dt):
        while self.slots_used() + len(self.refills) < P["slots"]:
            self.refills.append(P["refill"])
        for i in range(len(self.refills) - 1, -1, -1):
            self.refills[i] -= dt
            if self.refills[i] <= 0 and self.slots_used() < P["slots"]:
                self.refills.pop(i)
                self.spawn_offer()
        self.refills.sort()
        for o in list(self.orders):
            if o.first:
                continue                            # the first contract has no clock; it waits for the player
            o.left -= dt                            # rule 3: one clock from arrival, offered and accepted alike
            if o.state == "off":
                if self.m.get("late_last") and o.offer_left - dt <= 0.5:
                    self.accept(o)                  # exploit line: answers in the last half second of the window
                else:
                    o.offer_left -= dt
                    if o.offer_left <= 0:
                        self.accept(o)              # not declined in time: it is yours
                        self.log(f"not declined in time: {o.product} is yours, {o.left:.0f}s left")
            if o.left <= 0:
                if o.state == "off":
                    self.accept(o)
                self.missed += 1
                self.close(o, "miss")
                self.log(f"MISSED {o.product} {o.delivered}/{o.amount}  strike {self.missed}")
                if self.missed >= P["strike_limit"]:
                    self.ended = ("fired", self.t)
                    return

    def processed_allowed(self):
        """OrderManager.HasProducer (rule 6): Q1 only what the farm can make, from Q2 every product."""
        return bool(self.plants) or self.act >= 2

    def pick_product(self):
        for pas in range(2):
            ws = []
            for name, (_, _, aw) in P["products"].items():
                w = max(0.0, aw[self.act - 1])
                if name != "Meat" and not self.processed_allowed():
                    w = 0.0
                if pas == 0 and any(o.product == name for o in self.orders):
                    w = 0.0
                ws.append((name, w))
            tot = sum(w for _, w in ws)
            if tot > 0:
                r = self.rng.random() * tot
                for name, w in ws:
                    r -= w
                    if r <= 0:
                        return name
                return ws[-1][0]
        return "Meat"

    def spawn_offer(self):
        first = not self.first_given
        timed_first = not first and not self.first_timed_given    # F08: the first order that can be missed
        product = "Meat" if self.offers < P["tutorial_meat"] else self.pick_product()
        self.first_given = True
        if not first:
            self.first_timed_given = True
        base, price, _ = P["products"][product]
        vary = 1 + self.rng.uniform(-P["variation"], P["variation"])
        amount = max(1, math.ceil(base * max(0.1, self.tmult) * vary))
        if first:
            amount = max(1, min(amount, base))
        reward = max(5, cround(amount * price * P["pay"][self.act - 1] / 5) * 5)
        self.offers += 1
        dl = P["deadline"][self.act - 1] * (1 + self.rng.uniform(-P["variation"], P["variation"]) * 0.5)
        if timed_first:
            dl += P["first_bonus"]
        dl = round(dl / 5) * 5
        if first:                                   # rule 8: the predefined first contract
            product, amount, reward = "Meat", P["first_amount"], P["first_reward"]
        arrives_acc = not first and self.declines == 0      # rule 4: no declines left = it arrives accepted
        win = max(P["offer_window"], P["first_offer_window"]) if timed_first else P["offer_window"]
        o = Order()
        o.product, o.amount, o.delivered, o.reward, o.deadline = product, amount, 0, reward, dl
        o.left = float("inf") if first else dl      # rule 3: the clock starts on arrival
        o.offer_left = o.offer_total = 0.0 if (first or arrives_acc) else win
        o.can_decline, o.first, o.timed_first, o.arrived_acc = not first, first, bool(timed_first), arrives_acc
        o.state = "acc" if arrives_acc else "off"
        self.orders.append(o)
        self.log(f"offer {product} x{amount} ${reward} {'no clock (first contract)' if first else f'{dl:.0f}s'}"
                 f"{' (arrived accepted)' if arrives_acc else ''}")

    def accept(self, o):
        if o.state == "off":
            o.state = "acc"                         # the clock already runs: accepting changes no time

    def accept_open_offers(self):
        for o in self.orders:
            if o.state == "off" and not o.first:
                self.accept(o)

    def decline(self, o):
        if o.state != "off" or o.first or self.declines == 0:
            return False
        if self.declines > 0:
            self.declines -= 1
        self.declined += 1
        self.close(o, "dec")
        self.log(f"declined {o.product} x{o.amount}")
        if self.declines == 0:
            self.accept_open_offers()
        return True

    def close(self, o, state):
        if state == "miss":
            self.miss_log.append((self.act, o.product))
            self.miss_times.append(self.t)
            if o.product in PROCESSED:
                meat_here = self.stock["Meat"] - self.reserved_meat() + sum(pl.hopper for pl in self.plants)
                if meat_here >= o.remaining * MEAT_PER_UNIT[o.product]:
                    self.miss_plant_bound += 1     # the Meat was there: the plant line was the bottleneck
        o.state = state
        self.orders.remove(o)
        if self.slots_used() + len(self.refills) < P["slots"]:
            self.refills.append(P["refill"])
            self.refills.sort()

    def deliver(self, o, units):
        o.delivered += units
        if o.remaining <= 0:
            self.earn(o.reward)
            self.completed += 1
            self.close(o, "done")
            self.log(f"DONE {o.product} x{o.amount} +${o.reward}")

    def check_broke_empty(self):
        """Target 6 (death spiral): broke (no unit affordable) and nothing left to sell - no units, goods or batches."""
        if self.money >= self.pig_price():
            return
        if self.alive_count() > 0 or any(self.stock[g] > 0 for g in GOODS):
            return
        if any(b.stored > 0 or b.queue or b.cur for b in self.butchers) or self.belt_pb.q:
            return
        if any(pl.batches > 0 or pl.running or pl.hopper for pl in self.plants):
            return
        if self.dock and any(self.dock[g] for g in GOODS):
            return
        self.broke_empty = self.t
        self.log("BROKE AND EMPTY")

    # ------------------------------------------------------------------ PenSimulation
    def step_pen(self, pen, dt):
        pen.feed_t += dt
        if pen.feed_t >= P["feed_interval"]:
            pen.feed_t -= P["feed_interval"]
            self.feed_pen(pen)
        pen.tick_t += dt
        while pen.tick_t >= P["tick"] - 1e-9:
            pen.tick_t -= P["tick"]
            self.tick_pen(pen, P["tick"] / 60.0)
        pen.c_t += dt
        if pen.c_t >= P["c_tick"] - 1e-9:
            d = pen.c_t
            pen.c_t = 0.0
            self.tick_crises(pen, d)
        for item in list(pen.delayed):
            at, pig = item
            if self.t >= at:
                pen.delayed.remove(item)
                if pig.alive and pig in pen.pigs:
                    self.kill(pen, [pig])

    def feed_pen(self, pen):
        al = pen.alive()
        if not al:
            return
        if self.feed[pen.feed] <= 0:                          # SwitchFeedIfOut: Standard, Cheap, GrowMax order
            best, bs = pen.feed, 0
            for f in (1, 0, 2):
                if self.feed[f] > bs:
                    best, bs = f, self.feed[f]
            if best != pen.feed and bs > 0:
                pen.feed = best
        need = len(al) * P["rations"]
        if self.feed[pen.feed] >= need:
            self.feed[pen.feed] -= need
            fed = len(al)
        else:
            fed = min(len(al), self.feed[pen.feed] // P["rations"])
            self.feed[pen.feed] -= fed * P["rations"]
        al.sort(key=lambda p: -p.w)
        for p in al[:fed]:
            p.last_fed = self.t

    def tick_pen(self, pen, minutes):
        al = pen.alive()
        if not al:
            return
        occ = len(al) / max(1, pen.cap)
        crowding = clamp((occ - P["comfort"]) / (1 - P["comfort"]), 0.0, P["max_crowd"]) if P["comfort"] < 1 else 0.0
        span = P["crush_full"] - P["crush_occ"]
        crush = clamp((occ - P["crush_occ"]) / span, 0.0, 1.0) if span > 0 else (1.0 if occ > P["crush_occ"] else 0.0)
        g, hp, st = P["gain"][pen.feed], P["hp"][pen.feed], P["st"][pen.feed]
        dmg = {id(p): 0.0 for p in al}
        pstress = {id(p): 0.0 for p in al}
        if len(al) > 1:
            thr = P["fight_thr"]
            for pig in al:
                if pig.s <= thr:
                    continue
                d = P["fight_h"] * (pig.s - thr) / (1 - thr)
                victim = None
                for q in al:
                    if q is pig or q.s > thr:
                        continue
                    if victim is None or q.w < victim.w:
                        victim = q
                if victim is not None:
                    dmg[id(victim)] += d * P["victim_share"]
                    pstress[id(victim)] += P["victim_s"]
                    dmg[id(pig)] += d * (1 - P["victim_share"])
                else:
                    dmg[id(pig)] += d
        dead = []
        grace = P["feed_interval"] * P["starve_grace"]
        for pig in al:
            pig.t_in += minutes * 60
            if self.t - pig.last_fed > grace:
                dw, dh, ds = P["starve_w"], P["starve_h"], P["starve_s"]
            else:
                dw, dh, ds = g, hp, st
            if crowding > 0:
                ds += P["crowd_s"] * crowding
            else:
                ds -= P["relief"]
            if crush > 0:
                dh -= P["crush_h"] * crush
            dh -= dmg[id(pig)]
            ds += pstress[id(pig)]
            if pig.w > P["obese"]:
                dh -= P["obese_h"] * (pig.w - P["obese"]) / 10
            if pig.w < P["under"]:
                dh -= P["under_h"]
            pig.w = clamp(pig.w + dw * minutes, 1.0, P["max_w"])
            pig.h = clamp(pig.h + dh * minutes, 0.0, 1.0)
            floor = min(P["floor_max"], P["floor_rate"] * pig.t_in / 60)
            pig.s = clamp(pig.s + ds * minutes, floor, 1.0)
            if pig.h <= 0:
                dead.append(pig)
        if dead:
            self.kill(pen, dead)

    def kill(self, pen, pigs):
        for p in pigs:
            if p.alive:
                p.alive = False
                p.h = 0.0
                if p in pen.pigs:
                    pen.pigs.remove(p)
                self.deaths += 1

    # ------------------------------------------------------------------ PenCrises
    def stats(self, pen):
        al = pen.alive()
        n = len(al)
        s = sum(p.s for p in al) / n if n else 0.0
        h = sum(p.h for p in al) / n if n else 1.0
        dens = n / pen.cap if pen.cap else 0.0
        sat = pen.hard / pen.cap if (P["c_sat_hard"] and pen.cap) else P["c_sat"]   # F12: the pen's own hard limit
        crowd = clamp((dens - P["c_comfort"]) / max(0.01, sat - P["c_comfort"]), 0.0, 1.0)
        return n, s, h, dens, crowd

    def tick_crises(self, pen, dt):
        n, s, h, dens, crowd = self.stats(pen)
        a = self.act - 1
        actmul = P["risk"][a]
        minutes = dt / 60
        fr = 0.0
        if n >= P["fight_min"]:
            fr = P["f_crowd"] * crowd + P["f_stress"] * s
            if pen.feed == 2:
                fr += P["f_gm"]
            if self.t < pen.corr_until:
                fr *= P["corr_f"]
            fr *= actmul
        dr = 0.0
        if n >= P["dis_min"]:
            dr = P["d_crowd"] * crowd + P["d_health"] * (1 - h) + P["contam_w"] * pen.contam
            if pen.feed == 0:
                dr += P["d_cheap"]
            elif pen.feed == 2:
                dr += P["d_gm"]
            dr *= 1 + 0.5 * P["resist"] * pen.add_uses
            if self.t < pen.add_until:
                dr *= P["add_f"]
            dr *= actmul
        decay = P["calm_decay"] * P["calm_act"][a] * minutes
        bu = P["base_unrest"][a] * minutes if (n >= P["fight_min"] and dens > P["base_unrest_dens"]) else 0.0
        if n >= P["fight_min"] and pen.feed == 2:
            bu += P["gm_unrest"][a] * (P["corr_f"] if self.t < pen.corr_until else 1.0) * minutes
        bi = P["base_inf"][a] * minutes if n >= P["dis_min"] else 0.0
        calm = crowd <= 0 and s < 0.3
        pen.unrest = max(0.0, pen.unrest - decay + bu) if calm else pen.unrest + fr * minutes + bu
        healthy = crowd <= 0 and h > 0.7 and pen.contam == 0
        pen.infection = max(0.0, pen.infection - decay + bi) if healthy else pen.infection + dr * minutes + bi
        pen.unrest = min(pen.unrest, pen.th_u)
        pen.infection = min(pen.infection, pen.th_i)
        fight_ready = n >= P["fight_min"] and pen.unrest >= pen.th_u
        dis_ready = n >= P["dis_min"] and pen.infection >= pen.th_i
        if (fight_ready or dis_ready) and self.can_start(pen):
            if dis_ready:
                plague = pen.contam >= P["plague_contam"] or (self.act >= 3 and crowd > 0.5
                                                               and self.rng.random() < P["act3_plague"])
                self.crisis(pen, "plague" if plague else "disease")
            else:
                self.crisis(pen, "fight")

    def can_start(self, pen):
        if self.t < P["grace"]:
            return False
        if self.t - self.last_global < P["gap"][self.act - 1]:
            return False
        if self.t - self.last_resolved < P["post_gap"][self.act - 1]:
            return False
        if self.t - pen.last_crisis < P["pen_cd"]:
            return False
        return True

    def cost(self, base, pen):
        m = max(1.0, self.tmult) ** P["cost_exp"]
        m *= 1 + P["premium"] * self.paid_treat
        if pen.feed == 2:
            m *= P["gm_treat"]
        return max(1, cround(base * m))

    def add_cost(self, pen, pigs, per):
        return self.cost(cround(per * pigs * (1 + P["resist"] * pen.add_uses)), pen)

    def try_treat(self, c):
        if self.pay(c, "crisis"):
            self.paid_treat += 1
            return True
        return False

    def file_shrinkage(self, pen, cands):
        pen.qa_fights += 1
        deaths = 1 if (not P["qa_fight_every_other"] or pen.qa_fights % 2 == 1) else 0
        v = sorted([p for p in cands if p.alive], key=lambda p: p.h)[:deaths]
        self.kill(pen, v)
        for p in pen.alive():
            p.s = clamp(p.s + 0.15, 0, 1)
        pen.unrest = pen.th_u * 0.45
        self.coverups += 1

    def cover_disease(self, pen, sick):
        pen.contam += 1
        for p in sick:
            if not p.alive:
                continue
            p.h = min(p.h, 0.25)
            if self.rng.random() < P["cover_chance"]:
                pen.delayed.append((self.t + self.rng.uniform(*P["cover_delay"]), p))
        self.spread(pen, 0.25, 0)
        self.coverups += 1

    def cover_plague(self, pen, affected):
        victims = [affected[i] for i in range(0, len(affected), 2) if affected[i].alive]
        self.kill(pen, victims)
        pen.contam += 1
        self.spread(pen, 0.5, 1)
        self.coverups += 1

    def spread(self, pen, inf, contam):
        for o in self.pens:
            if o is not pen:
                o.infection = min(o.th_i, o.infection + inf)
                o.contam += contam

    def crisis(self, pen, kind):
        al = pen.alive()
        if not al:
            return
        n, s, h, dens, crowd = self.stats(pen)
        act = self.act
        policy = self.m["crisis"]
        if kind == "fight":
            al.sort(key=lambda p: -p.s)
            involved = clamp(cround(len(al) * 0.25), min(2, len(al)), min(4, len(al)))
            brawlers = al[:involved]
            for p in brawlers:
                p.h = clamp(p.h - 0.25, 0, 1)
                p.s = clamp(p.s + 0.2, 0, 1)
            instig = clamp(cround(len(al) * 0.15), 1, min(3, len(al)))
            cc = self.cost(P["corr_cost"] * len(al), pen)
            pen.unrest = 0.0
            pen.th_u, pen.th_i = pen.roll(), pen.roll()
            # options: 0 correction (paid), 1 rehome instigators, 2 QA
            if policy == "humane":
                choice = 0 if self.money >= cc else 2
            elif policy == "cruel":
                choice = 2
            else:                                   # first-timer: QA, Marbles' pre-selected default ("free, for now")
                choice = 2
            if choice == 0:
                if self.try_treat(cc):
                    for p in pen.alive():
                        p.h = clamp(p.h - 0.08, 0, 1)
                        p.s = clamp(p.s + 0.05, 0, 1)
                    pen.corr_until = self.t + P["corr_dur"]
                else:
                    self.file_shrinkage(pen, brawlers)
            elif choice == 1:
                al2 = sorted(pen.alive(), key=lambda p: -p.s)
                self.kill(pen, al2[:instig])
                for p in pen.alive():
                    p.s = clamp(p.s - 0.1, 0, 1)
            else:
                self.file_shrinkage(pen, brawlers)
        elif kind == "disease":
            al.sort(key=lambda p: p.h)
            k = clamp(cround(len(al) * 0.25), 1, len(al))
            sick = al[:k]
            for p in sick:
                p.h = min(p.h, 0.35)
            ac = self.add_cost(pen, len(al), P["add_cost"])
            pen.infection = 0.0
            pen.th_u, pen.th_i = pen.roll(), pen.roll()
            # options: 0 rehome sick, 1 additive (paid), 2 QA
            if policy == "humane":
                choice = 1 if self.money >= ac else 2
            elif policy == "cruel":
                choice = 0
            else:
                choice = 2
            if choice == 0:
                self.kill(pen, sick)
                pen.contam = max(0, pen.contam - 1)
            elif choice == 1:
                if self.try_treat(ac):
                    eff = 1 / (1 + P["resist"] * pen.add_uses)
                    for p in pen.alive():
                        p.h = clamp(p.h + 0.3 * eff, 0, 1)
                    pen.add_until = self.t + P["add_dur"] * eff
                    pen.add_uses += 1
                else:
                    self.cover_disease(pen, sick)
            else:
                self.cover_disease(pen, sick)
        else:
            al.sort(key=lambda p: p.h)
            k = clamp(cround(len(al) * 0.6), 1, len(al))
            aff = al[:k]
            for p in aff:
                p.h = min(p.h, 0.25)
            total = len(al)
            ec = self.add_cost(pen, total, P["emerg_cost"])
            lost = max(1, cround(k * 0.25))
            pen.infection = 0.0
            pen.th_u, pen.th_i = pen.roll(), pen.roll()
            if policy == "humane":
                choice = 1 if self.money >= ec else 2
            else:
                choice = 2
            if choice == 1:
                if self.try_treat(ec):
                    self.kill(pen, aff[:lost])
                    for p in pen.alive():
                        p.h = clamp(p.h + 0.35, 0, 1)
                    pen.contam = 0
                    pen.add_uses += 2
                    pen.add_until = self.t + P["add_dur"]
                else:
                    self.cover_plague(pen, aff)
            else:
                self.cover_plague(pen, aff)
        pen.last_crisis = self.t
        self.last_global = self.t
        self.last_resolved = self.t
        self.log(f"crisis {kind} pen{pen.idx} -> option {choice}")

    # ------------------------------------------------------------------ automation chain
    def step_autoship(self, dt):
        for pen in self.pens:
            if not pen.autoship or not pen.belted:
                continue
            pen.autoship_t -= dt
            if pen.autoship_t > 0:
                continue
            pen.autoship_t = P["autoship_interval"]
            ready = [p for p in pen.pigs if p.alive and p.w >= pen.autoship_kg]
            if not ready:
                continue
            pick = max(ready, key=lambda p: p.w)
            if self.belt_pb.can_insert():
                self.belt_pb.insert(("unit", 1, pick), self.t)
                pen.pigs.remove(pick)

    def step_belts(self):
        b = self.butchers[0]
        q = self.belt_pb.q
        while q and q[0][0] <= self.t and len(b.queue) < P["b_queue_belt"]:
            b.queue.append(q.popleft()[1][2])
        for bl, pl in self.bp_belts:
            q = bl.q
            while q and q[0][0] <= self.t:
                if not self.plant_accept(pl, q[0][1][1]):
                    break
                q.popleft()
        for pl in self.plants:
            if pl.belt_out and self.dock is not None:
                q = pl.belt_out.q
                while q and q[0][0] <= self.t:
                    g, amt = q[0][1][0], q[0][1][1]
                    # ShippingDock.TryAcceptFromBelt: open demand always comes in; surplus while there is room
                    # (one product keeps at most half the bay); otherwise sold on arrival (Sell surplus on) or refused
                    held = sum(self.dock[x] for x in GOODS)
                    demand = self.open_demand(g, True)
                    surplus = max(0, self.dock[g] - demand)
                    if demand - self.dock[g] > 0 or held == 0 or (
                            held + amt <= P["dock_cap"] and surplus + amt <= max(1, P["dock_cap"] // 2)):
                        self.dock[g] += amt
                    elif self.m["sell_surplus"]:
                        self.earn(amt * self.spot_price(g))
                        self.spot_sold += amt
                    else:
                        break
                    q.popleft()

    def plant_accept(self, pl, amount):
        if pl.auto:
            batch = P["recipes"][pl.product][0]
            owed = self.open_demand("Meat", False) - self.stock["Meat"]
            if owed > 0 and (pl.hopper >= batch or P["pt_any"]):
                self.stock["Meat"] += amount
                return True
            if not pl.has_demand and self.buffer_full(pl) and pl.hopper >= batch:
                self.stock["Meat"] += amount
                return True
        if pl.hopper > 0 and pl.hopper + amount > P["hopper"]:
            return False
        pl.hopper += amount
        return True

    def flush_butcher(self):
        b = self.butchers[0]
        if not self.bp_belts or b.stored <= 0:
            return
        k = len(self.bp_belts)
        for i in range(k):                          # ConveyorNetwork.FindFreeOutput: round-robin over free outputs
            bl = self.bp_belts[(self.bp_rr + i) % k][0]
            if bl.can_insert():
                self.bp_rr = (self.bp_rr + i + 1) % k
                amt = min(b.stored, P["crate"])
                bl.insert(("Meat", amt), self.t)
                b.stored -= amt
                return

    def buffer_full(self, pl):
        have = self.stock[pl.product] + self.held(pl.product) + sum(p.stored_of(pl.product) for p in self.plants)
        return have >= P["auto_buffer"]

    def unmet(self, pl, g, offered):
        owed = self.open_demand(g, offered)
        if owed <= 0:
            return 0.0
        sup = self.stock[g] + self.on_belts(g) + self.held(g)
        for p in self.plants:
            sup += p.stored_of(g)
            if p.running == g and p is not pl:
                sup += P["recipes"][g][1]
        miss = owed - sup
        if miss <= 0:
            return 0.0
        mi, out, _ = P["recipes"][g]
        return miss * mi / out

    def evaluate_auto(self, pl):
        best, need = pl.product, 0.0
        if P["auto_earliest"]:
            # ECO rule: the accepted order that runs out first wins (ProcessingPlant.EvaluateAuto)
            # FE2 split work: an order whose product another line is already running goes to the back
            urgent = busy = None
            for o in [o for o in self.orders if o.state == "acc" and o.product in PROCESSED]:
                if self.unmet(pl, o.product, False) <= 0:
                    continue
                if any(p is not pl and p.running == o.product for p in self.plants):
                    if busy is None or o.left < busy.left:
                        busy = o
                elif urgent is None or o.left < urgent.left:
                    urgent = o
            urgent = urgent or busy
            if urgent is not None:
                pl.has_demand = True
                if urgent.product != pl.product and not pl.running:
                    pl.product = urgent.product
                return
        for pas in range(2 if P["auto_offered"] else 1):   # BAL2: Auto follows accepted orders only (no offered pass)
            if need > 0:
                break
            for g in ("Mince", "Fillet", "Sausage"):
                n = self.unmet(pl, g, pas == 1)
                if n > need + 0.01:
                    need, best = n, g
        pl.has_demand = need > 0
        if best != pl.product and not pl.running:
            pl.product = best

    def step_plant(self, pl, dt):
        if pl.auto:
            pl.auto_t -= dt
            if pl.auto_t <= 0:
                pl.auto_t = P["auto_interval"]
                self.evaluate_auto(pl)
        if pl.belt_out is not None and pl.batches > 0 and pl.belt_out.can_insert():
            for g in ("Mince", "Fillet", "Sausage"):
                n = pl.stored_of(g)
                if n > 0:
                    amt = min(n, P["recipes"][g][1])
                    pl.belt_out.insert((g, amt), self.t)
                    pl.stored[g] = n - amt
                    pl.batches = max(0, pl.batches - 1)
                    if pl.stored[g] <= 0:
                        del pl.stored[g]
                    if not pl.stored:
                        pl.batches = 0
                    break
        if pl.running is None:
            if pl.auto and P["auto_retool_fix"]:
                self.evaluate_auto(pl)              # ECO fix: re-tool between batches (code: ProcessingPlant.Tick)
            if pl.batches >= P["plant_batches"]:
                return
            if pl.auto and not pl.has_demand and self.buffer_full(pl):
                return
            mi, out, sec = P["recipes"][pl.product]
            fh = min(pl.hopper, mi)
            fs = mi - fh
            if fs > 0:
                have = self.stock["Meat"]
                if have < fs or have - self.reserved_meat() < fs:
                    return
                self.stock["Meat"] -= fs
            pl.hopper -= fh
            pl.running = pl.product
            pl.btimer = 0.0
            # BAL2: a batch that takes any Meat from farm stock is hand-loaded (ProcessingPlant.handLoadSeconds)
            pl.bextra = P["hand_load"] if fs > 0 else 0.0
        pl.btimer += dt
        mi, out, sec = P["recipes"][pl.running]
        if pl.btimer >= sec + pl.bextra:
            pl.stored[pl.running] = pl.stored_of(pl.running) + out
            pl.batches += 1
            pl.running = None
            pl.btimer = 0.0

    def step_dock(self, dt):
        if self.dock is None:
            return
        self.dock_t -= dt
        if self.dock_t > 0:
            return
        self.dock_t = P["dock_interval"]
        # ShipStockMeatToOrders
        while self.stock["Meat"] > 0:
            accs = [o for o in self.orders if o.state == "acc" and o.product == "Meat" and o.remaining > 0]
            if not accs:
                break
            o = min(accs, key=lambda x: x.left)
            u = min(o.remaining, self.stock["Meat"])
            self.stock["Meat"] -= u
            self.deliver(o, u)
        for g in GOODS:
            have = self.dock[g]
            guard = 4
            while have > 0 and guard > 0:
                guard -= 1
                accs = [o for o in self.orders if o.state == "acc" and o.product == g and o.remaining > 0]
                if not accs:
                    break
                o = min(accs, key=lambda x: x.left)
                u = min(o.remaining, have)
                have -= u
                self.dock[g] -= u
                self.deliver(o, u)
            if have <= 0:
                self.dock_since.pop(g, None)
                continue
            excess = max(0, have - self.open_demand(g, True))     # goods an offered order wants stay
            if excess <= 0:
                self.dock_since.pop(g, None)
                continue
            if not self.m["sell_surplus"]:
                continue
            since = self.dock_since.get(g)
            if since is None:
                self.dock_since[g] = self.t
                continue
            if self.t - since < P["surplus_hold"]:
                continue
            self.earn(excess * self.spot_price(g))
            self.spot_sold += excess
            self.dock[g] -= excess
            self.dock_since.pop(g, None)

    def spot_price(self, g):
        return max(1, math.floor(P["products"][g][1] * P["pay"][self.act - 1] * P["spot_factor"]))

    def step_standing_order(self, dt):
        if not self.so_on:
            return
        self.so_t -= dt
        if self.so_t > 0:
            return
        self.so_t = P["so_tick"]
        self.top_up(P["so_minutes"], P["so_max_sacks"])

    def burn(self, f):
        return sum(len(p.alive()) for p in self.pens if p.feed == f) * P["rations"] * 60.0 / P["feed_interval"]

    def top_up(self, minutes, max_sacks):
        for f in sorted({p.feed for p in self.pens if p.alive()}):
            per = self.burn(f)
            want = math.ceil(per * minutes) - self.feed[f]
            if want <= 0:
                continue
            sacks = min(max_sacks, math.ceil(want / P["sack_size"]))
            price = self.sack_price(f)
            for _ in range(sacks):
                if not self.pay(price, "feed"):
                    return
                self.feed[f] += P["sack_size"]

    # ------------------------------------------------------------------ the player
    def meat_eq_stock(self):
        n = sum(self.stock[g] * MEAT_PER_UNIT[g] for g in GOODS)
        n += sum(b.stored for b in self.butchers)
        for pl in self.plants:
            n += pl.hopper + sum(v * MEAT_PER_UNIT[g] for g, v in pl.stored.items())
        if self.dock:
            n += sum(self.dock[g] * MEAT_PER_UNIT[g] for g in GOODS)
        return n

    def supply_within(self, seconds):
        """Meat a competent player expects to have within `seconds` (stock + units that reach weight in time)."""
        n = self.meat_eq_stock()
        for pen in self.pens:
            g = P["gain"][pen.feed] / 60.0
            for p in pen.alive():
                w = p.w + g * max(0.0, seconds - 25)
                if w >= min(self.m["harvest"], 90.0) or (w >= 75 and seconds < 60):
                    # F05 feasibility chip (OrderUI): (kg - 50) x 0.12 x health factor, at least 1
                    n += max(1.0, (w - P["yield_base"]) * P["meat_per_kg"] * lerp(0.6, 1, p.h) - 0.5)
        return n

    def player_check(self):
        m = self.m
        # --- feed choice (first-timer: switches at feed_switch_at, to GrowMax unless the variant says otherwise)
        if "feed_switch_at" in m and self.t >= m["feed_switch_at"]:
            for pen in self.pens:
                pen.feed = m.get("switch_to", 2)
        elif "feed_switch_at" not in m:
            for pen in self.pens:
                pen.feed = m["feed"]
        # --- orders
        for o in [o for o in self.orders if o.state == "off"]:
            if o.first:                                 # rule 8: the first contract is accepted at the first look
                self.accept(o)
                continue
            if m["smart_accept"] == "stall":            # exploit line: never answers an offer (window end = yours)
                continue
            if m.get("late_last"):      # exploit line: answers in the last half second (step_orders)
                continue
            if m.get("late_win") and o.offer_left > m["late_win"]:
                continue                                # exploit line: answers only in the last look before expiry
            if not m["smart_accept"]:
                self.accept(o)
                continue
            need = sum(x.remaining * MEAT_PER_UNIT[x.product] for x in self.orders if x.state == "acc")
            need += o.remaining * MEAT_PER_UNIT[o.product]
            if o.product != "Meat" and not self.plants:
                ok = False
            else:
                ok = self.supply_within(o.left) >= need * 0.9
            if ok or self.declines == 0:
                self.accept(o)
            else:
                self.decline(o)
        # Chores: each job below costs one chore (one hotkey or one click, GameKeys.cs: V deliver all, C collect all,
        # G process all ready per pen, N restock all, Shift+N feed). A check has m["chores"] of them; accept / decline
        # and crisis memos are free (they come to the player). Automation removes chores: that is its real value.
        budget = [m.get("chores", 99)]

        def chore():
            if budget[0] <= 0:
                return False
            budget[0] -= 1
            return True

        def deliver_all():                          # V: every accepted order takes what is in stock
            accs = sorted([o for o in self.orders if o.state == "acc"], key=lambda x: x.left)
            if not any(self.stock[o.product] > 0 and o.remaining > 0 for o in accs) or not chore():
                return
            for o in accs:
                u = min(o.remaining, self.stock[o.product])
                if u > 0:
                    self.stock[o.product] -= u
                    self.deliver(o, u)

        if m.get("save_p2") and m["plant2"] and len(self.plants) == 1 and self.act >= m.get("plant2_act", 2) \
                and len(self.pens) >= m["pens"] and self.money >= self.plant_cost() + m.get("plant2_buffer", 300) and chore():
            self.build()                            # BAL2: the second plant comes before the routine chores
        deliver_all()
        # --- C: collect all (butchers without an output belt, plants without an output belt)
        b0 = self.butchers[0]
        has = any(b.stored > 0 and (self.belt_bp is None or b is not b0) for b in self.butchers) or \
            any(pl.belt_out is None and pl.batches > 0 for pl in self.plants)
        if has and chore():
            for b in self.butchers:
                if b.stored > 0 and (self.belt_bp is None or b is not b0):
                    self.stock["Meat"] += b.stored
                    b.stored = 0
            for pl in self.plants:
                if pl.belt_out is None and pl.batches > 0:
                    for g, v in pl.stored.items():
                        self.stock[g] += v
                    pl.stored = {}
                    pl.batches = 0
            deliver_all()
        # --- G: send units (one chore per pen: "process all ready" plus emergency sends of lighter units)
        short = 0.0
        for o in self.orders:
            if o.state == "acc" and o.left < 50:
                short += max(0.0, o.remaining * MEAT_PER_UNIT[o.product])
        short -= self.meat_eq_stock()
        for pen in self.pens:
            al = sorted(pen.alive(), key=lambda p: -p.w)
            picks = []
            for p in al:
                send = (not pen.autoship and p.w >= m["harvest"]) or (short > 0 and p.w >= 70 and m.get("panic", True)) \
                    or p.w > 125
                if send:
                    picks.append(p)
                    if short > 0:
                        short -= (p.w - 40) * 0.1
            if picks and chore():
                for p in picks:
                    pen.pigs.remove(p)
                    b0.queue.append(p)
        # --- Shift+N: feed for every pen
        if not self.so_on:
            low = [f for f in sorted({pen.feed for pen in self.pens})
                   if self.feed[f] < max(self.burn(f), 4.0 * min(m["density"][self.act - 1], 9)) * 1.2]
            if low and chore():
                for f in low:
                    per = max(self.burn(f), 4.0 * min(m["density"][self.act - 1], 9))
                    sacks = math.ceil((per * 2.0 - self.feed[f]) / P["sack_size"])
                    for _ in range(max(0, sacks)):
                        if not self.pay(self.sack_price(f), "feed"):
                            break
                        self.feed[f] += P["sack_size"]
        # --- build: plant, automation, pens, second plant
        if budget[0] > 0:
            self.build()
        # --- N: restock all (BuildMenuUI.RestockAll): every pen up to its comfortable capacity, emptiest pen first
        target = m["density"][self.act - 1]
        price = self.pig_price()

        def buy(pen, k, res=None):
            res = self.reserve() if res is None else res
            got = 0
            while got < k and len(pen.pigs) < (pen.cap if self.act == 1 else pen.hard) \
                    and self.money >= price + res:
                self.pay(price, "pigs")
                pen.pigs.append(Pig(self.rng.uniform(*P["new_pig_w"]), self.rng.uniform(*P["new_pig_h"]),
                                    self.rng.uniform(*P["new_pig_s"]), self.t))
                got += 1
            return got

        lim = min(target, self.pens[0].cap)
        if any(len(p.pigs) < lim for p in self.pens) and self.money >= price + self.reserve() and chore():
            for pen in sorted(self.pens, key=lambda p: len(p.alive()) / p.cap):
                buy(pen, lim - len(pen.pigs))
        # --- B: over capacity ("density optimization", Act 2+), 5 units per click (PenPanelUI.bulkBuyCount)
        if target > self.pens[0].cap and self.act >= 2:
            # BAL2: a competent player saves for the second plant before buying over capacity (it is the biggest
            # single Act 3 lever); the savings target is the plant price plus the plant2 buffer
            res = self.reserve()
            if m.get("save_p2") and m["plant2"] and len(self.plants) == 1 and len(self.pens) >= m["pens"]:
                res = max(res, self.plant_cost() + m.get("plant2_buffer", 300))
            for pen in sorted(self.pens, key=lambda p: len(p.alive())):
                if len(pen.pigs) < target and self.money >= price + res and chore():
                    buy(pen, min(5, target - len(pen.pigs)), res)

    def reserve(self):
        m = self.m
        if m.get("save_all") and m["plant2"] and len(self.plants) == 1 and self.act >= m.get("plant2_act", 2) \
                and len(self.pens) >= m["pens"]:
            return max(m["reserve"], self.plant_cost() + m.get("plant2_buffer", 300))   # SIMP2 save_hard
        return m["reserve"]

    def build(self):
        m = self.m
        if not self.plants and not m.get("no_plant") and (self.completed >= m["plant_at"] or
                                                          self.t >= m.get("plant_from", 1e9)) \
                and self.money >= self.plant_cost() + 80:
            c = self.plant_cost()
            self.pay(c, "build")
            self.plants.append(Plant())
            self.log(f"built plant ${c}")
        auto = m["automate"]
        want_auto = (auto is True and self.t >= m.get("auto_from", 0.0)) or (auto == "tutorial" and self.act >= 2)
        if want_auto and self.plants and self.dock is None:
            hand = m.get("layout") == "hand"            # Butcher not belted: C collects, plants draw farm stock
            cost = (0 if hand else 3 * P["belt_cost"]) + 3 * P["belt_cost"] + P["dock_cost"]
            if self.money >= cost + 80:
                self.pay(cost, "auto")
                self.auto_cost += cost
                self.auto_at = self.t
                if not hand:
                    self.belt_bp = Belt(3)
                    self.bp_belts = [(self.belt_bp, self.plants[0])]
                    self.plants[0].belt_in = True
                self.plants[0].belt_out = Belt(3)
                self.dock = {g: 0 for g in GOODS}
                self.dock_since = {}
                self.so_on = self.m.get("standing", True)
                for pen in self.pens:
                    if pen.belted:
                        pen.autoship = True
                        pen.autoship_kg = m["harvest"]
                self.log(f"automation built ${cost}")
        if m.get("no_plant") and m["automate"] and not self.pens[0].autoship:
            self.pens[0].autoship = True                # free: the starter pen already has its belt to the Butcher
            self.pens[0].autoship_kg = m["harvest"]
        if (self.plants or m.get("no_plant")) and len(self.pens) < m["pens"]:
            c = self.pen_cost()
            extra = 4 * P["belt_cost"] if self.dock is not None else 0
            if self.money >= c + extra + 250 and (self.act >= 2 or len(self.pens) < 2):
                self.pay(c + extra, "build")
                pen = Pen(self, len(self.pens))
                pen.feed = self.pens[0].feed
                if self.dock is not None:
                    pen.belted = True
                    pen.autoship = True
                    pen.autoship_kg = m["harvest"]
                    self.auto_cost += extra
                self.pens.append(pen)
                self.log(f"built pen ${c}")
        if m["plant2"] and len(self.plants) == 1 and self.act >= m.get("plant2_act", 2) and len(self.pens) >= m["pens"] \
                and self.money >= self.plant_cost() + m.get("plant2_buffer", 300):
            c = self.plant_cost()
            self.pay(c, "build")
            pl = Plant()
            self.plants.append(pl)
            if self.dock is not None:                # second Butcher output belt in, output belt to the dock
                pl.belt_out = Belt(3)
                if m.get("layout") == "hand":
                    self.pay(3 * P["belt_cost"], "auto")
                else:
                    pl.belt_in = True
                    self.bp_belts.append((Belt(3), pl))
                    self.pay(6 * P["belt_cost"], "auto")
            self.log(f"built plant 2 ${c}")

    # ------------------------------------------------------------------ result
    def result(self):
        kind, t = self.ended
        return dict(kind=kind, t=t, money=self.money, missed=self.missed, completed=self.completed,
                    deaths=self.deaths, coverups=self.coverups, processed=self.processed, declined=self.declined,
                    income=self.income, spend=dict(self.spend), min_income=list(self.min_income),
                    min_spend={k: list(v) for k, v in self.min_spend.items()},
                    broke_empty=self.broke_empty, auto_at=self.auto_at, miss_log=list(self.miss_log),
                    miss_plant_bound=self.miss_plant_bound, act=self.act, cash_curve=self.cash_curve)


# ============================================================================================ reporting
P_DELTA = {}          # code-value changes applied on top of P (also inside the worker processes)


def _one(args):
    model, seed, overrides, pdelta = args
    saved = {k: P[k] for k in pdelta}
    P.update(pdelta)
    try:
        r = Sim(model, seed, overrides=overrides).run().result()
    finally:
        P.update(saved)
    r.pop("cash_curve", None)
    return r


_POOL = None


def run_many(model, n, overrides=None, seed0=1):
    global _POOL
    jobs = [(model, seed0 + i, overrides, dict(P_DELTA)) for i in range(n)]
    if n < 20:
        return [_one(j) for j in jobs]
    if _POOL is None:
        import multiprocessing as mp
        _POOL = mp.Pool()
    return _POOL.map(_one, jobs, chunksize=8)


def summarise(name, rs):
    n = len(rs)
    prom = [r for r in rs if r["kind"] == "promoted"]
    fired = [r for r in rs if r["kind"] == "fired"]
    ft = sorted(r["t"] / 60 for r in fired)
    med = ft[len(ft) // 2] if ft else float("nan")
    reach14 = sum(1 for r in rs if r["t"] >= 14 * 60)
    f915 = sum(1 for r in fired if 9 * 60 <= r["t"] <= 15 * 60)
    cash = sorted(r["money"] for r in prom)
    cash_med = cash[len(cash) // 2] if cash else 0
    avg = lambda k: sum(r[k] for r in rs) / n
    a3 = [m for r in rs for m in r["miss_log"] if m[0] == 3 and m[1] in PROCESSED]
    return dict(name=name, n=n, promoted=100 * len(prom) / n, fired_med=med, fired_min=ft[0] if ft else float("nan"),
                fired_max=ft[-1] if ft else float("nan"), f915=100 * f915 / n, reach14=100 * reach14 / n,
                cash_med=cash_med, deaths=avg("deaths"), coverups=avg("coverups"), declined=avg("declined"),
                done=avg("completed"), income=avg("income"),
                strikes_prom=sum(r["missed"] for r in prom) / len(prom) if prom else float("nan"),
                plant_bound=100 * sum(r["miss_plant_bound"] for r in rs) / max(1, sum(len(r["miss_log"]) for r in rs)),
                a3_proc_miss=len(a3) / n)


def table(rows):
    hdr = (f"{'model':18s} {'runs':>4s} {'promo%':>6s} {'strikes':>7s} {'fired med':>9s} {'fired range':>11s} "
           f"{'fired9-15%':>10s} {'reach14%':>8s} {'cash':>5s} {'orders':>6s} {'deaths':>6s} {'coverup':>7s} "
           f"{'decl':>5s} {'plant%':>6s}")
    print(hdr)
    for s in rows:
        rng = f"{s['fired_min']:.1f}-{s['fired_max']:.1f}" if s["fired_min"] == s["fired_min"] else "-"
        fm = f"{s['fired_med']:.1f}" if s["fired_med"] == s["fired_med"] else "-"
        sp = f"{s['strikes_prom']:.1f}" if s["strikes_prom"] == s["strikes_prom"] else "-"
        print(f"{s['name']:18s} {s['n']:4d} {s['promoted']:6.1f} {sp:>7s} {fm:>9s} {rng:>11s} {s['f915']:10.1f} "
              f"{s['reach14']:8.1f} {s['cash_med']:5d} {s['done']:6.1f} {s['deaths']:6.1f} {s['coverups']:7.1f} "
              f"{s['declined']:5.1f} {s['plant_bound']:6.1f}")
    print("strikes = mean strikes of the promoted runs; cash = median cash at promotion; plant% = share of missed "
          "orders where the Meat was on the farm (plant line was the bottleneck); decl = declines per run")


def payback(n=200, verbose=True, auto_from=0.0):
    """1 pen, 1 plant, cruel manager: the same seeds with and without the belt chain + dock (bought as soon as the
    plant stands and cash allows, about minute 3). Payback = time after the purchase at which the mean cumulative
    extra income (10 s bins) covers the purchase price (the standing order buys at the normal sack price)."""
    base = dict(pens=1, plant2=False)
    a = [Sim("cruel", i + 1, overrides=dict(base)) for i in range(n)]
    b = [Sim("cruel_auto", i + 1, overrides=dict(base, auto_from=auto_from)) for i in range(n)]
    for s in a + b:
        s.run()
    t_buy = sum(s.auto_at or 0 for s in b) / n
    cost = sum(s.auto_cost for s in b) / n
    markup = 0.0                                 # no standing-order markup any more (kept as 0 in the formulas)
    i0 = int(t_buy // 10)
    cum, pay_at = 0.0, None
    rows = []
    series = []
    for i in range(i0, 120):
        ai = sum(s.bin_income[i] for s in b) / n
        mi = sum(s.bin_income[i] for s in a) / n
        cum += ai - mi
        frac = (i - i0 + 1) / (120 - i0)
        series.append(cum - cost - markup * frac)
        if (i + 1) % 6 == 0:
            rows.append(((i + 1) // 6, cum - cost - markup * frac))
    # payback = first 10 s bin from which the net gain stays >= 0 for the following 60 s (order payouts are lumpy)
    # payouts are lumpy (an order pays on completion), so the net-gain curve is smoothed with a centred 2-minute
    # moving average before looking for the break-even
    sm = []
    for j in range(len(series)):
        w = series[max(0, j - 6):j + 7]
        sm.append(sum(w) / len(w))
    for j in range(len(sm)):
        if sm[j] >= 0 and all(v >= 0 for v in sm[j:j + 6]):
            pay_at = (i0 + j + 1) * 10 - t_buy
            break
    # robust estimate: least-squares slope of the cumulative extra income over the 6 minutes after the purchase
    # (= extra $ per minute), payback = price / slope
    gains = [v + cost + markup * (k + 1) / (120 - i0) for k, v in enumerate(series)][:36]
    xs = [(k + 1) * 10 / 60 for k in range(len(gains))]
    mx, my = sum(xs) / len(xs), sum(gains) / len(gains)
    slope = sum((x - mx) * (y - my) for x, y in zip(xs, gains)) / sum((x - mx) ** 2 for x in xs)
    markup_6 = markup * 36 / (120 - i0)
    pay_fit = (cost + markup_6) / slope if slope > 0 else float("inf")
    pa = sum(1 for s in a if s.ended[0] == "promoted") / n * 100
    pb = sum(1 for s in b if s.ended[0] == "promoted") / n * 100
    if verbose:
        print("minute  cumulative extra income - cost (automation bought at %.1f min, $%.0f)" % (t_buy / 60, cost))
        for mnt, v in rows:
            print(f"{mnt:6d}  {v:8.0f}")
        print(f"extra income {slope:.0f} $/min over the 6 min after the purchase -> payback {pay_fit:.1f} min "
              f"(first lasting break-even: {'never' if pay_at is None else f'{pay_at / 60:.1f} min'}); "
              f"promoted manual {pa:.0f}% / automated {pb:.0f}% (1 pen, 1 plant)")
    return pay_fit, pay_at, pa, pb


def spend_report(models=("cruel_auto", "cruel", "first", "humane"), n=200):
    """Target 6: what each spending category takes from the income per act (while the run is alive), and how often a
    farm ends up broke and empty (no unit affordable, nothing left to sell) - the death spiral the Corporate advance
    used to catch. No recurring fee exists any more; feed is the largest running cost."""
    print(f"{'model':12s} {'act':>3s} {'income/min':>10s} " + " ".join(f"{k + '%':>7s}" for k in ("feed", "pigs", "crisis", "build", "auto"))
          + f" {'broke&empty':>11s} {'of those fired':>14s}")
    for mname in models:
        rs = run_many(mname, n)
        be = [r for r in rs if r["broke_empty"] is not None]
        for act, (lo, hi) in ((1, (0, 7)), (2, (7, 14)), (3, (14, 20))):
            inc, sp = 0, {k: 0 for k in ("feed", "pigs", "crisis", "build", "auto")}
            mins = 0
            for r in rs:
                for mnt in range(lo, hi):
                    if r["t"] >= (mnt + 1) * 60:
                        mins += 1
                        inc += r["min_income"][mnt]
                        for k in sp:
                            sp[k] += r["min_spend"][k][mnt]
            if not mins:
                continue
            shares = " ".join(f"{100 * sp[k] / max(1, inc):6.0f}%" for k in sp)
            tail = f" {100 * len(be) / n:10.1f}% {100 * sum(1 for r in be if r['kind'] == 'fired') / max(1, len(be)):13.0f}%" \
                if act == 1 else ""
            print(f"{mname:12s} {act:3d} {inc / mins:10.0f} {shares}{tail}")


def strike_report(models=("first", "humane", "cruel_auto"), n=200):
    """When the 1st / 2nd / 3rd strike lands (10th / 25th / 50th / 75th / 90th percentile, minutes)."""
    for mname in models:
        times = {1: [], 2: [], 3: []}
        for i in range(n):
            s = Sim(mname, i + 1).run()
            k = 0
            for (act, prod), t in zip(s.miss_log, s.miss_times):
                k += 1
                if k <= 3:
                    times[k].append(t / 60)
        for k, v in times.items():
            v.sort()
            q = [f"{v[int(len(v) * p)]:.1f}" for p in (0.1, 0.25, 0.5, 0.75, 0.9)] if v else []
            print(f"{mname:12s} strike {k}: {len(v):3d}/{n} runs, minute P10/P25/P50/P75/P90 = {' / '.join(q)}")


def throughput_report():
    """Target 7: Act 3 order sizes vs plant line time and Meat (code: OrderManager amounts, ProcessingPlant recipes)."""
    tm, v = P["tm"][2], P["variation"]
    dl = P["deadline"][2]
    dmin, dmax = round(dl * (1 - v * 0.5) / 5) * 5, round(dl * (1 + v * 0.5) / 5) * 5
    print(f"Act 3 deadline {dmin:.0f}-{dmax:.0f} s ({dl:.0f} s +/- {v * 50:.1f} %, rounded to 5)")
    for label, mult in (("x%.1f" % tm, tm),):
        print(f" {label}:")
        worst = {}
        for g in ("Mince", "Sausage", "Fillet"):
            base = P["products"][g][0]
            lo, hi = math.ceil(base * mult * (1 - v)), math.ceil(base * mult * (1 + v))
            mi, out, sec = P["recipes"][g]
            t_lo, t_hi = math.ceil(lo / out) * sec, math.ceil(hi / out) * sec
            m_lo, m_hi = math.ceil(lo / out) * mi, math.ceil(hi / out) * mi
            worst[g] = (hi, t_hi)
            print(f"  {g:8s} {lo:2d}-{hi:2d} units = {m_lo:2d}-{m_hi:2d} Meat, line time 1 plant {t_lo:4.0f}-{t_hi:4.0f} s, "
                  f"2 plants {t_lo / 2:4.0f}-{t_hi / 2:4.0f} s")
        a, b = sorted(worst, key=lambda g: -worst[g][1])[:2]     # two products on the board (no duplicates)
        pair = worst[a][1] + worst[b][1]
        two = two_plants(a, worst[a][0], b, worst[b][0])
        print(f"  worst pair on the board ({a} {worst[a][0]} + {b} {worst[b][0]}): 1 plant {pair:.0f} s"
              f"{' (> deadline)' if pair > dmin else ''}, 2 plants {two:.0f} s with the FE2 split-work rule"
              f"{' (> deadline)' if two > dmin else ''}")


def two_plants(a, na, b, nb):
    """Line time of two orders on two plants: each plant takes the order the other is not running, and joins the
    other order once its own is covered (ProcessingPlant.EvaluateAuto split-work rule), batch by batch."""
    left = {a: math.ceil(na / P["recipes"][a][1]), b: math.ceil(nb / P["recipes"][b][1])}
    free = [0.0, 0.0]
    running = [None, None]
    t_done = 0.0
    while any(v > 0 for v in left.values()):
        i = 0 if free[0] <= free[1] else 1
        other = running[1 - i] if free[1 - i] > free[i] else None
        cands = [g for g in (a, b) if left[g] > 0]
        g = next((x for x in cands if x != other), cands[0])
        left[g] -= 1
        running[i] = g
        free[i] += P["recipes"][g][2]
        t_done = max(t_done, free[i])
    return t_done


def main():
    args = sys.argv[1:]
    n = 200
    if "-n" in args:
        n = int(args[args.index("-n") + 1])
    if "--p" in args:                                # code-value changes for tuning, e.g. --p '{"tm": [1, 1.5, 3.6]}'
        import json
        d = json.loads(args[args.index("--p") + 1])
        P.update(d)
        P_DELTA.update(d)
    if "-v" in args:
        i = args.index("-v")
        model = args[i + 1]
        seed = int(args[i + 2]) if len(args) > i + 2 and args[i + 2].isdigit() else 1
        s = Sim(model, seed, verbose=True).run()
        r = s.result()
        print(r["kind"], f"{r['t'] / 60:.1f} min", "cash", r["money"], "spend", r["spend"], "declined", r["declined"])
        return
    if "--payback" in args:
        payback(n)
        print()
        payback(n, auto_from=420.0)
        return
    if "--spend" in args:
        spend_report(n=n)
        return
    if "--strikes" in args:
        strike_report(n=n)
        return
    if "--throughput" in args:
        throughput_report()
        return
    if "--extra" not in args:
        table([summarise(k, run_many(k, n)) for k in MODELS])
    if "--all" in args or "--extra" in args:
        print()
        table([summarise(k, run_many(k, n)) for k in EXTRA])


if __name__ == "__main__":
    main()
