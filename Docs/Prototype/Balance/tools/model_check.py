"""Independent Python prototype of the T18 balance model (same equations as LongPigs_Balance.xlsx).

Used to tune values before the workbook is rebuilt, and to cross-check the workbook after a LibreOffice recalc.
Usage: python3 model_check.py            -> prints unit economics and scenario results at the defaults
The pen health part mirrors Assets/00_Scripts/Pen/PenSimulation.cs (Tick): feed health, crowding stress,
space relief, confinement stress floor, fights above the stress threshold, crush curve and obesity.
"""
import math

P = dict(
    # ratchet per act
    ActEnd=[7, 14, 20], TM=[1.0, 1.4, 1.9], Pay=[1.0, 0.85, 0.7], Deadline=[180, 150, 120],
    FeedMult=[1.0, 1.15, 1.3], PigMult=[1.0, 1.25, 1.5], Risk=[1.0, 1.5, 2.2],
    Slots=2, Refill=8, Grace=1, StrikeLimit=3, Variation=0.0, OrderVariation=0.15,
    # products: name, meat per unit, base amount, price, weights per act
    Products=[("Meat", 1.0, 4, 40, (3, 1, 1)), ("Mince", 0.5, 6, 24, (1, 2, 2)),
              ("Sausage", 2 / 3, 6, 34, (0, 2, 2)), ("Fillet", 3.0, 2, 160, (0, 1, 3))],
    # feed: Cheap, Standard, GrowMax
    SackPrice=[10, 40, 35], SackSize=[10, 10, 10], Growth=[7, 10, 18],
    FeedHealth=[-0.07, 0.00, -0.06], FeedStress=[0.03, 0.02, 0.25], FeedStock=[60, 60, 10], FeedHazard=[0.010, 0.0, 0.006],
    FeedInterval=15, RationsPerFeeding=1,
    # pen sim (T05)
    StartW=45, MarketW=90, PenCap=9, ComfortSim=0.6, CrowdStress=0.25, MaxCrowd=2.0, Relief=0.05,
    CrushOcc=1.0, CrushFull=1.5, CrushHealth=0.15, FloorRate=0.18, FloorMax=0.78,
    FightThr=0.7, FightHealth=0.12, ObeseKg=120, ObesityHealth=0.05, SimDt=0.1,
    # shrinkage model
    Comfort=0.75, BaseHaz=0.006, CrowdHaz=0.03, HealthHaz=0.16, MedHazCut=0.6, MedHealth=0.0, MedCost=4,
    # butcher / processing (T09, T10)
    MeatPerKg=0.10, YieldBase=40, MinSlaughter=60, YieldZero=0.6, TrimBelow=0.9, MinMeat=1, ButcherBase=3, ButcherPerKg=0.04, Butchers=1,
    PlantCap=13, PlantFrom=3, Storage=60,
    # economy
    StartCash=500, PrePens=1, StarterPigs=4, StarterW=70, PigPrice=40, PenCost=150, PlantCost=250, CorpAdvance=150,
    MaxPens=4, Reserve=60, Buffer=1.1, PenStartUnits=2, HoldFactor=2.0,
)


def clamp(x, a, b):
    return max(a, min(b, x))


def health_curve(p, f, occ, med=0):
    """Health and stress per SimDt step for feed index f at occupancy occ (list of (t, stress, health))."""
    crowd = clamp((occ - p["ComfortSim"]) / (1 - p["ComfortSim"]), 0, p["MaxCrowd"])
    crush = clamp((occ - p["CrushOcc"]) / (p["CrushFull"] - p["CrushOcc"]), 0, 1)
    dS = p["FeedStress"][f] + (p["CrowdStress"] * crowd if crowd > 0 else -p["Relief"])
    s, h, t = 0.0, 1.0, 0.0
    out = [(0.0, s, h)]
    dt = p["SimDt"]
    for _ in range(120):
        w = p["StartW"] + p["Growth"][f] * t
        fight = p["FightHealth"] * (s - p["FightThr"]) / (1 - p["FightThr"]) if s > p["FightThr"] else 0
        obese = p["ObesityHealth"] * (w - p["ObeseKg"]) / 10 if w > p["ObeseKg"] else 0
        dH = p["FeedHealth"][f] - p["CrushHealth"] * crush - fight - obese + med * p["MedHealth"]
        h = clamp(h + dH * dt, 0, 1)
        t = round(t + dt, 6)
        floor = min(p["FloorMax"], p["FloorRate"] * t)
        s = clamp(s + dS * dt, floor, 1)
        out.append((t, s, h))
    return out


def harvest_health(p, f, occ, harvestW, med=0):
    cyc = (harvestW - p["StartW"]) / p["Growth"][f]
    k = min(120, int(round(cyc / p["SimDt"])))
    # interpolate on the 10% occupancy grid like the workbook
    occ = clamp(occ, 0, 1.5)
    lo = min(14, int(math.floor(occ * 10 + 1e-6)))
    fr = occ * 10 - lo
    a = health_curve(p, f, lo / 10, med)[k][2]
    b = health_curve(p, f, (lo + 1) / 10, med)[k][2]
    return a * (1 - fr) + b * fr, cyc


def xround(x):
    return math.floor(x + 0.5)  # Excel ROUND (half away from zero for positives)


def meat_per_pig(p, w, h):
    """Expected Meat per unit (T09 Butcher.ComputeMeat with the fractional carry averaged out)."""
    if w < p["MinSlaughter"]:
        return 0.0
    raw = max(0.0, w - p["YieldBase"]) * p["MeatPerKg"]
    factor = p["YieldZero"] + (1 - p["YieldZero"]) * h
    meat = raw * factor
    if factor < p["TrimBelow"] and raw > p["MinMeat"]:
        meat = min(meat, raw - 1)  # a visibly unwell unit always loses at least 1 Meat
    return max(p["MinMeat"], meat)


def acts(p):
    res = []
    for i in range(3):
        W = [pr[4][i] for pr in p["Products"]]
        ws = sum(W)
        meq_base = sum(w * pr[2] * pr[1] for w, pr in zip(W, p["Products"])) / ws
        usd = (sum(w * pr[2] * pr[3] for w, pr in zip(W, p["Products"])) /
               sum(w * pr[2] * pr[1] for w, pr in zip(W, p["Products"]))) * p["Pay"][i]
        proc = 1 - W[0] * p["Products"][0][2] * p["Products"][0][1] / sum(w * pr[2] * pr[1] for w, pr in zip(W, p["Products"]))
        opm = p["Slots"] * 60 / (p["Deadline"][i] + p["Refill"])
        meq = meq_base * p["TM"][i] * (1 + p["Variation"])
        res.append(dict(opm=opm, meq=meq, usd=usd, proc=proc, demand=opm * meq,
                        pig=p["PigPrice"] * p["PigMult"][i]))
    return res


def unit_econ(p, f, occ, med, harvestW=None):
    harvestW = harvestW or p["MarketW"]
    h, cyc = harvest_health(p, f, occ, harvestW, med)
    cyc *= p["HoldFactor"]
    meat = meat_per_pig(p, harvestW, h)
    if h <= 0.0001 or meat <= 0:  # every unit dies before harvest weight (or is condemned)
        return dict(h=h, cyc=cyc, meat=0, m=[float("nan")] * 3)
    A = acts(p)
    rations = 60 / p["FeedInterval"] * p["RationsPerFeeding"]
    unit = p["SackPrice"][f] / p["SackSize"][f]
    m = []
    for i in range(3):
        cost = A[i]["pig"] + cyc * (rations * unit * p["FeedMult"][i] + med * p["MedCost"])
        m.append(A[i]["usd"] - cost / meat)
    return dict(h=h, cyc=cyc, meat=meat, m=m)


def scenario(p, f, occ, med, harvestW=None, verbose=False):
    harvestW = harvestW or p["MarketW"]
    A = acts(p)
    h, cyc_grow = harvest_health(p, f, occ, harvestW, med)
    cyc = cyc_grow * p["HoldFactor"]  # residence time: units wait for orders / the butcher after reaching weight
    rations = 60 / p["FeedInterval"] * p["RationsPerFeeding"]
    unit = p["SackPrice"][f] / p["SackSize"][f]
    starter_min = math.ceil((p["MarketW"] - p["StarterW"]) / p["Growth"][f])
    starter_meat = p["StarterPigs"] * meat_per_pig(p, p["MarketW"], 1.0)
    prev = dict(plants=0, pens=p["PrePens"], units=0, cold=0, open=0, strikes=0, cash=p["StartCash"], proc=0, shr=0,
                stock=p["FeedStock"][f])
    adv_paid = set()
    fired = None
    behind = None
    low = prev["cash"]
    rows = []
    for t in range(1, 21):
        act = 0 if t <= p["ActEnd"][0] else 1 if t <= p["ActEnd"][1] else 2
        a = A[act]
        occ_now = prev["units"] / (prev["pens"] * p["PenCap"]) if prev["pens"] else 0
        hh, _ = harvest_health(p, f, occ_now, harvestW, med)
        avg_h = clamp((1 + hh) / 2, 0, 1)
        meat = 1 if hh <= 0.0001 else meat_per_pig(p, harvestW, hh)
        haz = (p["BaseHaz"] + p["CrowdHaz"] * max(0, occ_now - p["Comfort"]) + p["FeedHazard"][f] +
               p["HealthHaz"] * (1 - avg_h)) * p["Risk"][act] * (1 - med * p["MedHazCut"])
        surv = 0 if hh <= 0.0001 else (1 - min(1, haz)) ** cyc
        pace = a["demand"]
        dem = 0 if t <= p["Grace"] else pace
        need = min(pace, pace * (1 - a["proc"]) + prev["plants"] * p["PlantCap"]) * p["Buffer"] * cyc / (max(0.01, meat) * max(0.01, surv))
        pens_need = min(p["MaxPens"], math.ceil(need / (p["PenCap"] * occ)))
        plants_need = 0 if t < p["PlantFrom"] else math.ceil(pace * a["proc"] / p["PlantCap"])
        intake = a["pig"]
        fcost = rations * unit * p["FeedMult"][act] + med * p["MedCost"]
        plant_b = 1 if (prev["plants"] < plants_need and (prev["plants"] == 0 or prev["pens"] >= pens_need)
                        and prev["cash"] - p["Reserve"] >= p["PlantCost"]) else 0
        plants = prev["plants"] + plant_b
        pen_b = 1 if (prev["pens"] < pens_need and prev["cash"] - p["Reserve"] - plant_b * p["PlantCost"] >=
                      p["PenCost"] + p["PenStartUnits"] * (intake + fcost)) else 0
        pens = prev["pens"] + pen_b
        capex = plant_b * p["PlantCost"] + pen_b * p["PenCost"]
        ramp = min(1, max(0, t - cyc))
        sent = prev["units"] * surv / cyc * ramp
        deaths = prev["units"] * (1 - surv) / cyc
        target = min(need, pens * p["PenCap"] * occ)
        left = prev["units"] - sent - deaths
        bought = min(max(0, target - left), max(0, prev["cash"] - capex - p["Reserve"] - left * fcost) / (intake + fcost))
        units = left + bought
        need_r = units * rations
        free_r = min(prev["stock"], need_r)
        stock = prev["stock"] - free_r
        feed_spend = (need_r - free_r) * unit * p["FeedMult"][act] + units * med * p["MedCost"]
        adv = 0
        if (prev["cash"] < intake + fcost and prev["units"] < 0.5 and prev["cold"] < 1 and act not in adv_paid):
            adv = p["CorpAdvance"]
            adv_paid.add(act)
        produced = sent * meat + (starter_meat if t == starter_min else 0)
        cap = (prev["open"] + dem) * (1 - a["proc"]) + plants * p["PlantCap"]
        deliv = min(prev["cold"] + produced, prev["open"] + dem, cap)
        cold = min(p["Storage"], prev["cold"] + produced - deliv)
        overdue = max(0, prev["open"] + dem - deliv - pace * p["Deadline"][act] / 60)
        opn = prev["open"] + dem - deliv - overdue
        missed = overdue / a["meq"]
        strikes = prev["strikes"] + missed
        rev = deliv * a["usd"]
        cash = prev["cash"] - capex + rev - bought * intake - feed_spend + adv
        if fired is None and strikes >= p["StrikeLimit"]:
            fired = t
        if behind is None and opn + overdue > 0.25 * a["meq"]:
            behind = t
        low = min(low, cash)
        rows.append((t, occ_now, hh, meat, units, pens, plants, deliv, strikes, cash))
        prev = dict(plants=plants, pens=pens, units=units, cold=cold, open=opn, strikes=strikes, cash=cash,
                    proc=prev["proc"] + sent + (p["StarterPigs"] if t == starter_min else 0), shr=prev["shr"] + deaths,
                    stock=stock)
    if verbose:
        for r in rows:
            print("  m%2d occ %4.0f%% h %3.0f%% meat %.2f units %5.1f pens %d plants %d deliv %5.1f strikes %4.2f cash %6.0f" %
                  (r[0], r[1] * 100, r[2] * 100, r[3], r[4], r[5], r[6], r[7], r[8], r[9]))
    minh = min(r[2] for r in rows)
    return dict(fired=fired, strikes=prev["strikes"], cash=prev["cash"], low=low, behind=behind, minh=minh,
                proc=prev["proc"], shr=prev["shr"], h=h, cyc=cyc)


SCEN = [("S1 Humane", 1, 0.6, 1, 90), ("S2 Corner-cutting", 0, 1.0, 0, 90), ("S3 Lean+Additive", 0, 0.6, 1, 90),
        ("S4 Density-optimized", 2, 1.2, 0, 100), ("S5 Custom", 0, 1.5, 0, 90)]


def report(p, scen=SCEN):
    names = ["Cheap", "Standard", "GrowMax"]
    print("Acts:", [(round(a["usd"], 2), round(a["demand"], 2), round(a["meq"], 2)) for a in acts(p)])
    for f in range(3):
        for occ in (0.5, 1.0, 1.5):
            for med in (0, 1):
                u = unit_econ(p, f, occ, med)
                if u["meat"] == 0:
                    print("%-8s %3d%% med%d all die" % (names[f], occ * 100, med))
                    continue
                print("%-8s %3d%% med%d cyc %.2f h %3.0f%% meat %.2f  margin %6.2f %6.2f %6.2f" %
                      (names[f], occ * 100, med, u["cyc"], u["h"] * 100, u["meat"], *u["m"]))
    for var in (0.0, p["OrderVariation"]):
        print("Demand factor x%.2f" % (1 + var))
        for s in scen:
            q = dict(p, Variation=var)
            r = scenario(q, *s[1:])
            print("  %-22s fired %s strikes %.2f (whole %d) cash %5.0f low %5.0f behind %s minH %3.0f%% processed %.1f shrinkage %.1f" %
                  (s[0], r["fired"], r["strikes"], int(r["strikes"] + 1e-6), r["cash"], r["low"], r["behind"], r["minh"] * 100,
                   r["proc"], r["shr"]))
    print("Sensitivity (S1 fired at / S4 cash at minute 20):")
    for pc in (250, 350, 450):
        for sp in (0, 4):
            q = dict(p, PlantCost=pc, StarterPigs=sp)
            a = scenario(q, *scen[0][1:])
            b = scenario(q, *scen[3][1:])
            print("  plant %d starter %d: S1 fired %s | S4 cash %.0f fired %s" % (pc, sp, a["fired"], b["cash"], b["fired"]))


if __name__ == "__main__":
    report(P)
