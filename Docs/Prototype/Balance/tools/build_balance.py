"""Builds Docs/Prototype/Balance/LongPigs_Balance.xlsx (T18) with live formulas.

Usage: python3 build_balance.py ../LongPigs_Balance.xlsx   (needs openpyxl)
Defaults live in this script; after a rebuild, edit values in the Assumptions sheet instead.
"""
import sys
from openpyxl import Workbook
from openpyxl.styles import Font, PatternFill, Alignment, Border, Side
from openpyxl.workbook.defined_name import DefinedName
from openpyxl.worksheet.datavalidation import DataValidation
from openpyxl.comments import Comment
from openpyxl.chart import LineChart, Reference
from openpyxl.formatting.rule import FormulaRule
from openpyxl.utils import get_column_letter as L

OUT = sys.argv[1]
FONT = "Arial"
BLUE = Font(name=FONT, color="0000FF")
BLACK = Font(name=FONT, color="000000")
GREEN = Font(name=FONT, color="008000")
BOLD = Font(name=FONT, bold=True)
TITLE = Font(name=FONT, bold=True, size=14, color="1F2A36")
H2 = Font(name=FONT, bold=True, size=11, color="FFFFFF")
NOTE = Font(name=FONT, italic=True, size=9, color="555555")
HEADFILL = PatternFill("solid", fgColor="4A5A6A")      # greyish blue
SUBFILL = PatternFill("solid", fgColor="D9E1EA")
KEYFILL = PatternFill("solid", fgColor="FFFF00")
INFILL = PatternFill("solid", fgColor="EEF3FF")
thin = Side(style="thin", color="B0B8C0")
BOX = Border(left=thin, right=thin, top=thin, bottom=thin)
USD = '$#,##0;($#,##0);-'
USD2 = '$#,##0.00;($#,##0.00);-'
N1 = '#,##0.0;(#,##0.0);-'
N2 = '#,##0.00;(#,##0.00);-'
N3 = '0.000'
PCT = '0.0%;(0.0%);-'

wb = Workbook()
names = {}


def name(n, ref):
    """Defined name for an absolute range on a sheet."""
    wb.defined_names[n] = DefinedName(n, attr_text=ref)
    names[n] = ref


def style_all(ws):
    for row in ws.iter_rows():
        for c in row:
            if c.font is None or c.font.name != FONT:
                f = c.font
                c.font = Font(name=FONT, bold=f.bold, italic=f.italic, size=f.size, color=f.color)


def header(ws, r, c, text, width=None):
    cell = ws.cell(r, c, text)
    cell.font = H2
    cell.fill = HEADFILL
    cell.alignment = Alignment(horizontal="center", vertical="center", wrap_text=True)
    cell.border = BOX
    return cell


def inp(ws, r, c, v, fmt=None, key=False, note=None):
    cell = ws.cell(r, c, v)
    cell.font = BLUE
    cell.fill = KEYFILL if key else INFILL
    cell.border = BOX
    if fmt:
        cell.number_format = fmt
    if note:
        cell.comment = Comment(note, "T18")
    return cell


def fx(ws, r, c, f, fmt=None, font=BLACK):
    cell = ws.cell(r, c, f)
    cell.font = font
    cell.border = BOX
    if fmt:
        cell.number_format = fmt
    return cell


# =====================================================================
# Assumptions
# =====================================================================
A = wb.active
A.title = "Assumptions"
A["A1"] = "LONG PIGS - Balance assumptions (edit the blue cells; yellow = key levers)"
A["A1"].font = TITLE
A["A2"] = ("Every number in the workbook is computed from this sheet. Blue text = input. Black = formula. "
           "Green = link from another sheet. Source column says where the value lives in the Unity project.")
A["A2"].font = NOTE
A.column_dimensions["A"].width = 38
for col in "BCDE":
    A.column_dimensions[col].width = 13
A.column_dimensions["F"].width = 70

row = 4


def section(title):
    global row
    row += 1
    for c in range(1, 7):
        A.cell(row, c).fill = HEADFILL
    A.cell(row, 1, title).font = H2
    row += 1


def scalar(label, n, v, fmt=None, src="", key=False):
    """One labelled input in column B with a defined name."""
    global row
    A.cell(row, 1, label).font = BLACK
    inp(A, row, 2, v, fmt, key)
    A.cell(row, 6, src).font = NOTE
    name(n, f"Assumptions!$B${row}")
    row += 1


# ---- Run & ratchet (per act) ----
section("1. Run clock and ratchet (per act)")
A.cell(row, 1, "Per-act value").font = BOLD
for i, t in enumerate(["Act 1", "Act 2", "Act 3"]):
    c = A.cell(row, 2 + i, t)
    c.font = BOLD
    c.fill = SUBFILL
A.cell(row, 6, "Source / owner").font = BOLD
row += 1


def per_act(label, n, vals, fmt=None, src="", key=False):
    global row
    A.cell(row, 1, label).font = BLACK
    for i, v in enumerate(vals):
        inp(A, row, 2 + i, v, fmt, key)
    A.cell(row, 6, src).font = NOTE
    name(n, f"Assumptions!$B${row}:$D${row}")
    row += 1


per_act("Act ends at minute", "ActEnd", [7, 14, 20], "0", "T12 ActManager acts[i].durationSeconds 420/420/360")
per_act("Target multiplier (GameState.TargetMultiplier)", "Act_TM", [1.0, 1.4, 1.9], "0.00\"x\"",
        "T12 acts[i].targetMultiplier. Scales order AMOUNTS.", key=True)
per_act("Order pay factor (pay per unit)", "Act_Pay", [1.0, 0.85, 0.7], PCT,
        "T11 OrderManager.payFactorPerAct (margin compression)", key=True)
per_act("Order deadline (s)", "Act_Deadline", [180, 150, 120], "0", "T11 OrderManager.deadlinePerAct")
per_act("Feed supplier adjustment", "Act_FeedMult", [1.0, 1.15, 1.3], "0.00\"x\"",
        "T03 FeedStore.priceMultiplierByAct")
per_act("Long pig intake price multiplier", "Act_PigMult", [1.0, 1.25, 1.5], "0.00\"x\"",
        "PenPanelUI pigBasePrice x (1 + priceRisePerAct x (act-1))")
per_act("Crisis risk multiplier", "Act_Risk", [1.0, 1.5, 2.2], "0.00\"x\"",
        "PenCrises.riskPerAct - scales the shrinkage hazard below")

# ---- Orders ----
section("2. Orders (T11 OrderManager)")
scalar("Order slots", "Slots", 2, "0", "OrderManager.slotCount")
scalar("Refill delay after an order (s)", "Refill", 8, "0", "OrderManager.refillDelayAfterComplete/Miss (6-8 s)")
scalar("Grace minutes without demand", "Grace", 1, "0",
       "firstOrderDelay 4 s + firstOrderBonusTime 90 s: the first minute is the tutorial order")
scalar("Missed orders until termination", "StrikeLimit", 3, "0", "GDD / OrderManager.strikeLimit: 3 missed orders = Game Over")
scalar("Order variation (pessimistic case)", "OrderVar", 0.15, PCT,
       "OrderManager.variation (+/-15% on amount). The pessimistic sheets use demand x (1 + this).")
row += 1
A.cell(row, 1, "Products").font = BOLD
heads = ["Meat per unit", "Base amount", "Price / unit ($)", "w Act 1", "w Act 2", "w Act 3"]
# product table spans B..G; column F holds notes elsewhere so put the table at B..G with notes in H
for i, h in enumerate(heads):
    c = A.cell(row, 2 + i, h)
    c.font = BOLD
    c.fill = SUBFILL
    c.alignment = Alignment(wrap_text=True)
A.cell(row, 8, "Notes").font = BOLD
row += 1
prod_first = row
products = [
    ("Meat", 1, 4, 40, (3, 1, 1), "raw cuts straight from the butcher (code: 4 @ $40)"),
    ("Mince", 0.5, 6, 24, (1, 2, 2), "T10 recipe 1 Meat -> 2 Mince (code: 6 @ $24)"),
    ("Sausage", 2 / 3, 6, 34, (0, 2, 2), "T10 recipe 2 Meat -> 3 Sausage (code: 6 @ $34)"),
    ("Fillet", 3, 2, 160, (0, 1, 3), "T10 recipe 3 Meat -> 1 Fillet (code: 2 @ $160)"),
]
for p, mpu, amt, price, w, note in products:
    A.cell(row, 1, p).font = BLACK
    fx(A, row, 2, mpu, "0.000", BLUE).fill = INFILL
    inp(A, row, 3, amt, "0", key=True)
    inp(A, row, 4, price, USD, key=True)
    for i in range(3):
        inp(A, row, 5 + i, w[i], "0")
    A.cell(row, 8, note).font = NOTE
    row += 1
prod_last = row - 1
name("Prod_Names", f"Assumptions!$A${prod_first}:$A${prod_last}")
name("Prod_MeatPerUnit", f"Assumptions!$B${prod_first}:$B${prod_last}")
name("Prod_Amount", f"Assumptions!$C${prod_first}:$C${prod_last}")
name("Prod_Price", f"Assumptions!$D${prod_first}:$D${prod_last}")
name("Prod_W", f"Assumptions!$E${prod_first}:$G${prod_last}")
for _i, _col in enumerate("EFG", start=1):
    name(f"Prod_W{_i}", f"Assumptions!${_col}${prod_first}:${_col}${prod_last}")
A.cell(row, 1, "Meat per unit = Meat needed per product unit (recipe). Base amount and price are the T11 ProductSpec "
               "values; weights are ProductSpec.actWeights.").font = NOTE
row += 1

# ---- Feed ----
section("3. Feed (T03 Feed Store, T05 Pen Simulation)")
A.cell(row, 1, "Per feed type").font = BOLD
for i, t in enumerate(["Cheap", "Standard", "GrowMax"]):
    c = A.cell(row, 2 + i, t)
    c.font = BOLD
    c.fill = SUBFILL
feed_head_row = row
name("FeedNames", f"Assumptions!$B${row}:$D${row}")
row += 1


def per_feed(label, n, vals, fmt=None, src="", key=False):
    global row
    A.cell(row, 1, label).font = BLACK
    for i, v in enumerate(vals):
        inp(A, row, 2 + i, v, fmt, key)
    A.cell(row, 6, src).font = NOTE
    name(n, f"Assumptions!$B${row}:$D${row}")
    row += 1


per_feed("Price per sack ($)", "Feed_SackPrice", [10, 40, 35], USD, "T03 FeedOffer.pricePerSack (code 10 / 25 / 35; Standard 40 recommended)", key=True)
per_feed("Sack size (feed units)", "Feed_SackSize", [10, 10, 10], "0", "T03 FeedOffer.sackSize (code 10 / 10 / 10)", key=True)
per_feed("Starting feed stock (units)", "Feed_Stock", [60, 60, 10], "0", "T01 ResourceManager startingAmounts 60 / 60 / 10, used up before any purchase")
per_feed("Weight gain (kg/min)", "Feed_Growth", [7, 10, 18], "0.0", "T05 FeedProfile.weightGainPerMinute (code 7 / 10 / 18)", key=True)
per_feed("Health change (/min)", "Feed_Health", [-0.07, 0.0, -0.06], "0.000", "T05 FeedProfile.healthPerMinute (code -0.07 / 0 / -0.06)")
per_feed("Stress change (/min)", "Feed_Stress", [0.03, 0.02, 0.25], "0.000", "T05 FeedProfile.stressPerMinute (code 0.03 / 0.02 / 0.25)")
per_feed("Extra shrinkage hazard (/min)", "Feed_Hazard", [0.010, 0.0, 0.006], "0.000",
         "PenCrises diseaseCheapFeedBonus / fightGrowMaxBonus, as an average death rate")
A.cell(row, 1, "Feed price per unit ($)").font = BLACK
for i in range(3):
    fx(A, row, 2 + i, f"=INDEX(Feed_SackPrice,1,{i + 1})/INDEX(Feed_SackSize,1,{i + 1})", USD2)
A.cell(row, 6, "sack price / sack size").font = NOTE
name("Feed_UnitPrice", f"Assumptions!$B${row}:$D${row}")
row += 1
scalar("Feeding interval (s)", "FeedInterval", 15, "0", "T05 PenSimulation.feedingInterval 15")
scalar("Rations per pig per feeding", "RationsPerFeeding", 1, "0", "T05 PenSimulation.rationsPerPig")
A.cell(row, 1, "Feed units per pig per minute").font = BLACK
fx(A, row, 2, "=60/FeedInterval*RationsPerFeeding", "0.0")
name("Rations", f"Assumptions!$B${row}")
row += 1

# ---- Pen / welfare model ----
section("4. Pen simulation (T04 Pen, T05 PenSimulation.Tick) - integrated on the 'Pen Health' sheet")
scalar("Intake weight (kg)", "StartW", 45, "0", "PenPanelUI newPigWeightRange 40-50 (average) = PenSimulation.startWeight 45")
scalar("Default harvest weight (kg)", "MarketW", 90, "0", "T05 marketWeightKg / PenPanelUI readyWeightKg. Scenarios can send heavier (B7)")
scalar("Pen capacity (units)", "PenCap", 9, "0", "T04: 3x3 shape-unit cells x pigsPerCell 1 (hard limit 14 at maxDensity 1.5)")
scalar("Comfortable occupancy (stress)", "ComfortSim", 0.6, PCT, "T05 comfortableOccupancy 0.6")
scalar("Crowding stress (/min per crowding unit)", "CrowdStress", 0.25, "0.000", "T05 crowdingStressPerMinute 0.25, crowding = (occ-0.6)/0.4")
scalar("Max crowding factor", "MaxCrowd", 2, "0.0", "T05 maxCrowdingFactor 2")
scalar("Space relief (/min, at or below comfort)", "Relief", 0.05, "0.000", "T05 spaceReliefPerMinute 0.05")
scalar("Crush starts at occupancy", "CrushOcc", 1.0, PCT, "T05 crushOccupancy 1.0")
scalar("Crush at full strength at occupancy", "CrushFull", 1.5, PCT, "T05 crushFullOccupancy 1.5 (linear in between)")
scalar("Crush health loss at full strength (/min)", "CrushHealth", 0.15, "0.000", "T05 crushHealthPerMinute 0.15")
scalar("Confinement stress floor rate (/min held)", "FloorRate", 0.18, "0.000", "T05 confinementStressFloorPerMinute 0.18")
scalar("Confinement stress floor max", "FloorMax", 0.78, "0.00", "T05 confinementStressFloorMax 0.78 (above the fight threshold)")
scalar("Fight stress threshold", "FightThr", 0.7, "0.00", "T05 fightStressThreshold 0.7")
scalar("Fight health loss at stress 1 (/min)", "FightHealth", 0.12, "0.000",
       "T05 fightHealthPerMinute 0.12, x (stress-0.7)/0.3. Mean field: victim + aggressor shares sum to the full damage")
scalar("Obese above (kg)", "ObeseKg", 120, "0", "T05 obeseKg 120")
scalar("Obesity health loss per 10 kg over (/min)", "ObesityHealth", 0.05, "0.000", "T05 obesityHealthPer10KgPerMinute 0.05")
scalar("Integration step (min)", "SimDt", 0.1, "0.00", "Model: Pen Health sheet step (code ticks every 0.5 s)")
row += 1
A.cell(row, 1, "Shrinkage model (PenCrises averaged - model values, not code fields)").font = BOLD
row += 1
scalar("Crisis-comfortable occupancy", "Comfort", 0.75, PCT, "PenCrises.comfortableDensity 0.75")
scalar("Base shrinkage hazard (/pig/min)", "BaseHaz", 0.006, "0.0000", "Model: background deaths (x2 calibration, see Friction)")
scalar("Crowding hazard per 100% over comfort", "CrowdHaz", 0.03, "0.0000",
       "Model: fights + disease from PenCrises fightCrowdWeight / diseaseCrowdWeight (x2 calibration)")
scalar("Hazard per missing health (/min)", "HealthHaz", 0.16, "0.0000", "Model: sick units die, cover-up deaths (x2 calibration)")
scalar("Wellness additive: hazard cut", "MedHazCut", 0.6, PCT, "PenCrises additiveDiseaseFactor 0.25 while active -> ~60% fewer deaths on average")
scalar("Wellness additive: health bonus (/min)", "MedHealth", 0.0, "0.000",
       "Code has NO health effect for the additive (PenCrises only scales disease). Keep 0 unless T06 adds one")
scalar("Paying in crises ($/pig/min)", "MedCost", 4, USD2,
       "PenCrises additive 12 / correction 6 / emergency 25 per unit, + resistance; calibrated: a paying manager spends ~$4/unit/min")
row += 1
A.cell(row, 1, "Friction (calibrated against Docs/Prototype/Balance/sim_runtime.py, the agent sim of the code)").font = BOLD
row += 1
scalar("Residence time / growth time", "HoldFactor", 2.0, "0.00\"x\"",
       "Units stay ~2x their growth time: waiting for a matching order, the butcher queue, plant batches, early buys. "
       "Calibrated so S4 ends near the agent sim's cruel cash (~$145-185)", key=True)

# ---- Butcher / processing ----
section("5. Butcher and processing (T09, T10)")
scalar("Meat per kg above the yield base", "MeatPerKg", 0.10, "0.00", "T09 Butcher.meatPerKg 0.10: a healthy 90 kg unit = 5 Meat", key=True)
scalar("Yield base weight (kg)", "YieldBase", 40, "0", "T09 Butcher.yieldBaseKg 40: Meat = (kg - 40) x 0.10 x health factor")
scalar("Minimum slaughter weight (kg)", "MinSlaughter", 60, "0", "T09 minSlaughterWeightKg 60 (lighter living units give 0 Meat)")
scalar("Yield at zero health", "YieldZero", 0.6, PCT, "T09 yieldAtZeroHealth 0.6")
scalar("Trim visible below yield factor", "TrimBelow", 0.9, "0.00",
       "T09 trimVisibleBelowFactor 0.9: below it at least 1 Meat is trimmed. Fractional carry is averaged out here")
scalar("Minimum Meat per unit", "MinMeat", 1, "0", "T09 minMeatPerPig 1")
scalar("Butcher base seconds per pig", "ButcherBase", 3, "0.0", "T09 baseSecondsPerPig")
scalar("Butcher seconds per kg", "ButcherPerKg", 0.04, "0.00", "T09 secondsPerKg")
scalar("Butchers", "Butchers", 1, "0", "pre-placed Harvest Station")
scalar("Processing plant throughput (Meat/min)", "PlantCap", 13, "0.0",
       "T10 recipes: Mince 1 Meat/5 s = 12, Sausage 2/9 s = 13.3, Fillet 3/12 s = 15 Meat/min")
scalar("Processing plants usable from minute", "PlantFrom", 3, "0", "first Mince order can appear in Act 1")

# ---- Economy ----
section("6. Economy and expansion (T01, T02, PenPanelUI)")
scalar("Starting money ($)", "StartCash", 500, USD, "T01 ResourceManager startingAmounts Money 500")
scalar("Pre-placed pens", "PrePens", 1, "0", "GameBootstrap starter farm: 1 pen, 1 butcher, 1 feed store (free)")
scalar("Starter stock (units)", "StarterPigs", 4, "0", "GameBootstrap: 4 units at 66-74 kg in the starter pen. LOAD-BEARING, see Summary sensitivity", key=True)
scalar("Starter stock weight (kg)", "StarterW", 70, "0", "so the tutorial order can be met in ~2 min")
scalar("Long pig intake price ($)", "PigPrice", 40, USD, "PenPanelUI.pigBasePrice 40, +25% per act")
scalar("Corporate advance ($, once per act when broke and empty)", "CorpAdvance", 150, USD, "OrderManager.corporateAdvance = EconomyBalance.CorporateAdvance 150")
scalar("Pen cost ($)", "PenCost", 150, USD, "EconomyBalance.PenCost 150")
scalar("Processing plant cost ($)", "PlantCost", 250, USD, "EconomyBalance.PlantCost 250 (T02 planned 350-450). Sensitivity on Summary", key=True)
scalar("Max pens (grid space)", "MaxPens", 4, "0", "Model: space on the prototype grid")
scalar("Cash reserve the manager keeps ($)", "Reserve", 60, USD, "Model: kept back before buying buildings or new units")
scalar("Stocking buffer over demand", "Buffer", 1.1, "0.00\"x\"", "Model: player stocks 10% above order pace")
scalar("Units a new pen must be stockable with ($ check)", "PenStartUnits", 2, "0",
       "Model: the manager buys a pen when cash covers the pen + this many units (+ 1 min of feed)")
scalar("Cold store limit (Meat)", "Storage", 60, "0",
       "Model: Services.Resources has no cap. Butcher storageCapacity 24 only halts the line until clicked")
name("Feed_Head", f"Assumptions!$B${feed_head_row}:$D${feed_head_row}")

A.freeze_panes = "B4"

# =====================================================================
# Acts (derived per act)
# =====================================================================
X = wb.create_sheet("Acts")
X["A1"] = "Per-act economy (derived - do not edit)"
X["A1"].font = TITLE
X["A2"] = "Order pace = the delivery rate needed so that no order expires. Meat-eq = Meat needed to make the product."
X["A2"].font = NOTE
X.column_dimensions["A"].width = 46
for c in "BCD":
    X.column_dimensions[c].width = 14
X.column_dimensions["E"].width = 60
r = 4
for i, h in enumerate(["", "Act 1", "Act 2", "Act 3"]):
    if h:
        header(X, r, 1 + i, h)
header(X, r, 1, "Value")
header(X, r, 5, "Formula meaning")
r += 1
act_rows = {}


def act_row(label, key, ftemplate, fmt, meaning):
    """ftemplate uses {i} for act index 1..3 and {c} for this column letter."""
    global r
    X.cell(r, 1, label).font = BLACK
    for i in range(1, 4):
        fx(X, r, 1 + i, ftemplate.format(i=i, c=L(1 + i)), fmt)
    X.cell(r, 5, meaning).font = NOTE
    act_rows[key] = r
    name("Act_" + key, f"Acts!$B${r}:$D${r}")
    r += 1


act_row("Target multiplier", "TMx", "=INDEX(Act_TM,1,{i})", "0.00\"x\"", "from Assumptions")
act_row("Orders per minute (at deadline pace)", "OPM", "=Slots*60/(INDEX(Act_Deadline,1,{i})+Refill)", N2,
        "slots x 60 / (deadline + refill)")
act_row("Sum of product weights", "WSum", "=SUM(Prod_W{i})", "0", "")
act_row("Meat-eq of an average base order", "MeqBase",
        "=SUMPRODUCT(Prod_W{i},Prod_Amount,Prod_MeatPerUnit)/{c}{{w}}", N1,
        "weighted average of amount x Meat per unit")
act_row("Meat-eq per order (scaled by target)", "Meq", "={c}{{m}}*INDEX(Act_TM,1,{i})", N1, "x target multiplier")
act_row("Revenue per Meat-eq ($)", "USD",
        "=SUMPRODUCT(Prod_W{i},Prod_Amount,Prod_Price)/SUMPRODUCT(Prod_W{i},Prod_Amount,Prod_MeatPerUnit)*INDEX(Act_Pay,1,{i})",
        USD2, "order money / Meat used, after pay factor")
act_row("Share of Meat that needs processing", "Proc",
        "=1-INDEX(Prod_W,1,{i})*INDEX(Prod_Amount,1)*INDEX(Prod_MeatPerUnit,1)/SUMPRODUCT(Prod_W{i},Prod_Amount,Prod_MeatPerUnit)",
        PCT, "everything except raw Meat orders goes through a plant")
act_row("Demand: Meat-eq per minute", "Demand", "={c}{{o}}*{c}{{q}}", N1, "orders/min x Meat-eq per order")
act_row("Average order payout ($)", "Payout", "={c}{{q}}*{c}{{u}}", USD, "")
act_row("Money per minute at full delivery ($)", "MoneyPM", "={c}{{d}}*{c}{{u}}", USD, "the ceiling of income")
act_row("Long pig intake price ($)", "PigP", "=PigPrice*INDEX(Act_PigMult,1,{i})", USD, "")
act_row("Feed per pig-minute: Cheap ($)", "FeedC", "=Rations*INDEX(Feed_UnitPrice,1,1)*INDEX(Act_FeedMult,1,{i})", USD2, "")
act_row("Feed per pig-minute: Standard ($)", "FeedS", "=Rations*INDEX(Feed_UnitPrice,1,2)*INDEX(Act_FeedMult,1,{i})", USD2, "")
act_row("Feed per pig-minute: GrowMax ($)", "FeedG", "=Rations*INDEX(Feed_UnitPrice,1,3)*INDEX(Act_FeedMult,1,{i})", USD2, "")
# second pass: resolve {w},{m},{o},{q},{u},{d} placeholders
subs = {"w": act_rows["WSum"], "m": act_rows["MeqBase"], "o": act_rows["OPM"], "q": act_rows["Meq"],
        "u": act_rows["USD"], "d": act_rows["Demand"]}
for rr in range(5, r):
    for cc in range(2, 5):
        v = X.cell(rr, cc).value
        if isinstance(v, str) and "{" in v:
            for k, val in subs.items():
                v = v.replace("{" + k + "}", str(val))
            X.cell(rr, cc).value = v

r += 1
header(X, r, 1, "Order table per product (what T11 will generate)")
for i, h in enumerate(["Act 1", "Act 2", "Act 3"]):
    header(X, r, 2 + i, h)
header(X, r, 5, "amount = ceil(base x target), reward = round(amount x price x pay / 5) x 5")
r += 1
for pi, (p, *_rest) in enumerate(products, start=1):
    X.cell(r, 1, f"{p}: amount (units)").font = BLACK
    for i in range(1, 4):
        fx(X, r, 1 + i, f"=IF(INDEX(Prod_W,{pi},{i})=0,0,CEILING(INDEX(Prod_Amount,{pi})*INDEX(Act_TM,1,{i}),1))", "0")
    r += 1
    X.cell(r, 1, f"{p}: reward ($)").font = BLACK
    for i in range(1, 4):
        fx(X, r, 1 + i, f"=ROUND({L(1 + i)}{r - 1}*INDEX(Prod_Price,{pi})*INDEX(Act_Pay,1,{i})/5,0)*5", USD)
    r += 1
    X.cell(r, 1, f"{p}: long pigs per order (healthy, 90 kg)").font = BLACK
    for i in range(1, 4):
        fx(X, r, 1 + i, f"={L(1 + i)}{r - 2}*INDEX(Prod_MeatPerUnit,{pi})/(MarketW*MeatPerKg)", N1)
    r += 1
X.freeze_panes = "B5"

# =====================================================================
# Pen Health (time integration of PenSimulation.Tick per feed x occupancy)
# =====================================================================
H = wb.create_sheet("Pen Health")
H["A1"] = "Pen Health - stress and health of one unit over time, per feed type and pen occupancy (mirrors PenSimulation.Tick)"
H["A1"].font = TITLE
H["A2"] = ("Per step: fight damage from the current stress (above the threshold), crush, obesity and feed health change the health; "
           "then the confinement floor (rate x minutes held, capped) and the feed/crowding stress rate move the stress. "
           "Mean field: every unit in the pen is the same. Health 0 = the unit dies before harvest.")
H["A2"].font = NOTE
OCC_GRID = [j / 10 for j in range(16)]          # 0% .. 150%
NSTEP = 120                                      # 12 minutes at 0.1 min
PH_TOP = 7                                       # row of step 0
H.column_dimensions["A"].width = 9
H.cell(3, 1, "Feed").font = BOLD
H.cell(4, 1, "Occupancy").font = BOLD
H.cell(5, 1, "Stress /min").font = BOLD
H.cell(6, 1, "Crush").font = BOLD
for f in range(3):
    for kind in range(2):  # 0 = stress, 1 = health
        for j, o in enumerate(OCC_GRID):
            col = 2 + f * 32 + kind * 16 + j
            cl = L(col)
            hc = H.cell(3, col, ["Cheap", "Standard", "GrowMax"][f] + (" stress" if kind == 0 else " health"))
            hc.font = H2
            hc.fill = HEADFILL
            fx(H, 4, col, o, PCT, BLUE)
            fx(H, 5, col, f"=INDEX(Feed_Stress,1,{f + 1})+IF({cl}4>ComfortSim,CrowdStress*MIN(MaxCrowd,({cl}4-ComfortSim)/(1-ComfortSim)),-Relief)", N3)
            fx(H, 6, col, f"=MIN(1,MAX(0,({cl}4-CrushOcc)/(CrushFull-CrushOcc)))", N3)
            H.column_dimensions[cl].width = 7
for n in range(NSTEP + 1):
    rr = PH_TOP + n
    if n == 0:
        fx(H, rr, 1, 0, "0.0")
    else:
        fx(H, rr, 1, f"=A{rr - 1}+SimDt", "0.0")
    for f in range(3):
        for j in range(16):
            sc = L(2 + f * 32 + j)          # stress column
            hc = L(2 + f * 32 + 16 + j)     # health column
            if n == 0:
                fx(H, rr, 2 + f * 32 + j, 0, "0.00")
                fx(H, rr, 2 + f * 32 + 16 + j, 1, "0.00")
                continue
            p_ = rr - 1
            fx(H, rr, 2 + f * 32 + j,
               f"=MIN(1,MAX(MIN(FloorMax,FloorRate*$A{rr}),{sc}{p_}+{sc}$5*SimDt))", "0.00")
            fx(H, rr, 2 + f * 32 + 16 + j,
               f"=IF({hc}{p_}<=0,0,MAX(0,MIN(1,{hc}{p_}+(INDEX(Feed_Health,1,{f + 1})-CrushHealth*{hc}$6"
               f"-IF({sc}{p_}>FightThr,FightHealth*({sc}{p_}-FightThr)/(1-FightThr),0)"
               f"-MAX(0,StartW+INDEX(Feed_Growth,1,{f + 1})*$A{p_}-ObeseKg)/10*ObesityHealth)*SimDt)))", "0.00")
# crush row of the health columns must reference the matching crush value: copy row 6 of the stress block
for f in range(3):
    for j in range(16):
        H.cell(6, 2 + f * 32 + 16 + j).value = f"={L(2 + f * 32 + j)}6"
        H.cell(5, 2 + f * 32 + 16 + j).value = None
name("PH", f"'Pen Health'!$B${PH_TOP}:${L(97)}${PH_TOP + NSTEP}")
H.freeze_panes = H.cell(PH_TOP, 2)


def hlook(occ, k, feed):
    """Health from the Pen Health table at step index k (0-based) for feed index expr, linear in occupancy."""
    o = f"MIN(1.5,MAX(0,{occ}))"
    j = f"MIN(14,INT({o}*10+0.000001))"
    fr = f"({o}*10-{j})"
    base = f"({feed}-1)*32+17+{j}"
    return f"(INDEX(PH,{k}+1,{base})*(1-{fr})+INDEX(PH,{k}+1,{base}+1)*{fr})"


def meatfn(w, h):
    """T09 Butcher.ComputeMeat, expected value: (kg - yield base) x meatPerKg x health factor, fractional carry
    averaged out, at least 1 Meat trimmed below the visible-trim factor, 0 below the minimum slaughter weight."""
    raw = f"(MAX(0,{w}-YieldBase)*MeatPerKg)"
    fac = f"(YieldZero+(1-YieldZero)*{h})"
    return (f"IF({w}<MinSlaughter,0,MAX(MinMeat,IF(AND({fac}<TrimBelow,{raw}>MinMeat),"
            f"MIN({raw}*{fac},{raw}-1),{raw}*{fac})))")


# =====================================================================
# Unit economics (steady state, per pig)
# =====================================================================
U = wb.create_sheet("Unit Economics")
U["A1"] = "Unit economics - what one long pig earns or costs (steady state, no expansion)"
U["A1"].font = TITLE
U["A2"] = ("Margin per Meat = revenue per Meat-eq - (intake + feed + crisis payments over the residence time) per Meat. "
           "Residence = growth time x HoldFactor. Negative = every unit processed loses money. 'all die' = health reaches 0 "
           "before harvest weight. This is the ratchet in one table.")
U["A2"].font = NOTE
U.column_dimensions["A"].width = 40
for cc in range(2, 17):
    U.column_dimensions[L(cc)].width = 11
r = 4
header(U, r, 1, "Feed at occupancy, harvest weight, additive")
cols = ["Feed", "Occupancy", "Pays in crises", "Harvest kg", "Growth (min)", "Step", "Health at harvest", "Meat per pig",
        "Margin/Meat A1", "Margin/Meat A2", "Margin/Meat A3", "Cost per pig A1", "Cost per pig A3", "Feed $/kg A1"]
for i, h in enumerate(cols):
    header(U, r, 2 + i, h)
r += 1
ue_first = r
matrix = [(f, o, w, m) for f in ["Cheap", "Standard", "GrowMax"] for o in [0.5, 0.8, 1.0, 1.25, 1.5]
          for w in [90, 115] for m in ["No", "Yes"]]
ue_row = {}
for f, o, w, m in matrix:
    U.cell(r, 1, f"{f} @ {int(o * 100)}%, {w} kg{' + additive' if m == 'Yes' else ''}").font = BLACK
    inp(U, r, 2, f)
    inp(U, r, 3, o, PCT)
    inp(U, r, 4, m)
    inp(U, r, 5, w, "0")
    fi = f"MATCH(B{r},FeedNames,0)"
    med = f"IF(D{r}=\"Yes\",1,0)"
    fx(U, r, 6, f"=(E{r}-StartW)/INDEX(Feed_Growth,1,{fi})", N2)
    fx(U, r, 7, f"=MIN({NSTEP},ROUND(F{r}/SimDt,0))", "0")
    fx(U, r, 8, f"=MAX(0,MIN(1,{hlook(f'C{r}', f'G{r}', fi)}+{med}*MedHealth*F{r}))", PCT)
    fx(U, r, 9, f"=IF(H{r}<=0.0001,0,{meatfn(f'E{r}', f'H{r}')})", N2)
    for k in range(3):
        a = k + 1
        fx(U, r, 10 + k,
           f"=IF(I{r}=0,\"all die\",INDEX(Act_USD,1,{a})-(INDEX(Act_PigP,1,{a})+F{r}*HoldFactor*(Rations*INDEX(Feed_UnitPrice,1,{fi})*INDEX(Act_FeedMult,1,{a})+{med}*MedCost))/I{r})",
           USD2)
    fx(U, r, 13, f"=INDEX(Act_PigP,1,1)+F{r}*HoldFactor*(Rations*INDEX(Feed_UnitPrice,1,{fi})*INDEX(Act_FeedMult,1,1)+{med}*MedCost)", USD)
    fx(U, r, 14, f"=INDEX(Act_PigP,1,3)+F{r}*HoldFactor*(Rations*INDEX(Feed_UnitPrice,1,{fi})*INDEX(Act_FeedMult,1,3)+{med}*MedCost)", USD)
    fx(U, r, 15, f"=Rations*INDEX(Feed_UnitPrice,1,{fi})/INDEX(Feed_Growth,1,{fi})", USD2)
    ue_row[(f, o, w, m)] = r
    r += 1
ue_last = r - 1
red = PatternFill("solid", fgColor="F4CCCC")
grn = PatternFill("solid", fgColor="D9EAD3")
U.conditional_formatting.add(f"J{ue_first}:L{ue_last}", FormulaRule(formula=[f"ISTEXT(J{ue_first})"], fill=PatternFill("solid", fgColor="CCCCCC")))
U.conditional_formatting.add(f"J{ue_first}:L{ue_last}", FormulaRule(formula=[f"J{ue_first}<0"], fill=red))
U.conditional_formatting.add(f"J{ue_first}:L{ue_last}", FormulaRule(formula=[f"J{ue_first}>=0"], fill=grn))
U.cell(r + 1, 1, "Reading it: Standard feed at low density gives the healthiest unit (5 Meat) and earns a little in Act 1, "
                 "but loses money from Act 2 on at every density. GrowMax is cheaper per kg grown and twice as fast, so it keeps "
                 "a margin into Act 3. Cheap feed above 100% kills its units. Edit blue cells to test other combinations.").font = NOTE
U.freeze_panes = "B5"

# =====================================================================
# Scenario sheets
# =====================================================================
scenarios = [
    ("S1 Humane", "Humane", "Standard", 0.6, "Yes", 90,
     "Standard feed, roomy pens, pays for treatment in every crisis, harvest at market weight. The 'ethical' manager (= sim_runtime 'humane')."),
    ("S2 Corner-cutting", "Corner-cutting", "Cheap", 1.0, "No", 90,
     "Cheap filler feed, pens filled to capacity, covers crises up instead of paying (= sim_runtime 'cheap')."),
    ("S3 Lean+Additive", "Lean + additive", "Cheap", 0.6, "Yes", 90,
     "Cheap feed, roomy pens, 'wellness additive' in every crisis."),
    ("S4 Density-optimized", "Density-optimized", "GrowMax", 1.2, "No", 100,
     "GrowMax, up to 120% stocking, harvest at 100 kg, covers crises up. The cruel path Corporate expects (= sim_runtime 'cruel')."),
    ("S5 Custom", "Custom", "Cheap", 1.5, "No", 90,
     "Your own levers - edit B4:B7. Default: cheap feed at the 150% hard limit, cover-ups (maximum cutting)."),
]
T0 = 18  # minute 0 row
cols_def = [
    ("Minute", 7), ("Act", 5), ("Occupancy", 9), ("Avg health in pen", 9), ("Health at harvest", 9),
    ("Meat per unit", 9), ("Hazard /pig/min", 9), ("Survive cycle", 9), ("Order pace Meat/min", 10),
    ("Demand this min", 10), ("Units needed", 9), ("Pens needed", 8), ("Plants needed", 8), ("Plant bought", 8),
    ("Plants", 7), ("Pen bought", 8), ("Pens", 7), ("Capex $", 9), ("Ramp", 7), ("Sent to butcher", 9),
    ("Shrinkage (deaths)", 9), ("Intake price $", 9), ("Feed+additive $/unit/min", 10), ("Target stock", 9),
    ("Units bought", 9), ("Units in pens", 9), ("Free feed left", 9), ("Corporate advance $", 9), ("Meat produced", 9), ("Deliverable cap", 10), ("Delivered Meat-eq", 10),
    ("Cold store", 9), ("Overdue Meat-eq", 9), ("Open orders Meat-eq", 10), ("Missed orders", 9), ("Strikes (cum.)", 9),
    ("Strikes (whole)", 8),
    ("Revenue $", 10), ("Intake spend $", 10), ("Feed+additive spend $", 10), ("Cash $", 10), ("Status", 15),
    ("Units handled /min", 9), ("Butcher load", 9), ("Processed (cum.)", 9), ("Shrinkage (cum.)", 9), ("Fired at", 8), ("Behind at", 8),
]
COL = {n: i + 1 for i, (n, _) in enumerate(cols_def)}


def c(n):
    return L(COL[n])


GREY_TAB = "A0A8B0"


def build_scenario(sheet, label, feed, occ, med, harvest, desc, plant=None, starter=None, demand=None, aux=False):
    """One minute-by-minute scenario sheet. plant/starter/demand override the global inputs (sensitivity copies)."""
    S = wb.create_sheet(sheet)
    if aux:
        S.sheet_properties.tabColor = GREY_TAB
    S["A1"] = f"Scenario {label}" + (" (sensitivity copy)" if aux else "")
    S["A1"].font = TITLE
    S["A2"] = desc + " The greedy manager: stocks to the order pace, buys a plant/pen when the cash allows."
    S["A2"].font = NOTE
    S.column_dimensions["A"].width = 30
    labels = ["Feed type", "Target occupancy (100% = capacity)", "Pays in crises (additive / treatment)", "Harvest weight (kg)",
              "Processing plant cost ($)", "Starter stock (units)", "Demand factor"]
    for k, lab in enumerate(labels):
        S.cell(4 + k, 1, lab).font = BOLD
    inp(S, 4, 2, feed, key=True)
    inp(S, 5, 2, occ, PCT, key=True)
    inp(S, 6, 2, med, key=True)
    inp(S, 7, 2, harvest, "0", key=True)
    if plant is None:
        fx(S, 8, 2, "=PlantCost", USD, GREEN)
    else:
        inp(S, 8, 2, plant, USD)
    if starter is None:
        fx(S, 9, 2, "=StarterPigs", "0", GREEN)
    else:
        inp(S, 9, 2, starter, "0")
    if demand is None:
        inp(S, 10, 2, 1, "0.00\"x\"")
    else:
        fx(S, 10, 2, "=1+OrderVar", "0.00\"x\"", GREEN)
    dv = DataValidation(type="list", formula1='"Cheap,Standard,GrowMax"', allow_blank=False)
    S.add_data_validation(dv)
    dv.add("B4")
    dv2 = DataValidation(type="list", formula1='"Yes,No"', allow_blank=False)
    S.add_data_validation(dv2)
    dv2.add("B6")
    dv3 = DataValidation(type="decimal", operator="between", formula1="0.1", formula2="1.5")
    S.add_data_validation(dv3)
    dv3.add("B5")
    S["C5"] = "T04 hard limit = 150%"
    S["C5"].font = NOTE
    S["C8"] = "B8:B10 link to Assumptions on the main sheets"
    S["C8"].font = NOTE
    derived = [
        ("Feed index", "=MATCH(B4,FeedNames,0)", "0"),
        ("Additive (1/0)", "=IF(B6=\"Yes\",1,0)", "0"),
        ("Cycle to harvest weight (min)", "=(B7-StartW)/INDEX(Feed_Growth,1,E4)", N2),
        ("Pen Health step at harvest", f"=MIN({NSTEP},ROUND(E6/SimDt,0))", "0"),
        ("Health at harvest (target occ.)", f"=MAX(0,MIN(1,{hlook('B5', '$E$7', '$E$4')}+E5*MedHealth*E6))", PCT),
        ("Meat per unit (target occ.)", f"=IF(E8<=0.0001,0,{meatfn('B7', 'E8')})", N2),
        ("Residence time in pen (min)", "=E6*HoldFactor", N2),
    ]
    derived2 = [
        ("Units per pen at target occ.", "=PenCap*B5", N1),
        ("Starter stock harvest minute", "=ROUNDUP((MarketW-StarterW)/INDEX(Feed_Growth,1,E4),0)", "0"),
        ("Starter stock Meat", f"=B9*{meatfn('MarketW', '1')}", N1),
        ("Butcher pigs/min capacity", "=Butchers*60/(ButcherBase+ButcherPerKg*B7)", N1),
    ]
    for k, (lab, f, fmt) in enumerate(derived):
        S.cell(4 + k, 4, lab).font = BLACK
        fx(S, 4 + k, 5, f, fmt)
    for k, (lab, f, fmt) in enumerate(derived2):
        S.cell(4 + k, 7, lab).font = BLACK
        fx(S, 4 + k, 8, f, fmt)
    S.column_dimensions["D"].width = 14
    S.cell(9, 7, "RESULT").font = BOLD
    last = T0 + 20
    res = [
        ("Fired at minute", f"=IF(COUNT({c('Fired at')}{T0 + 1}:{c('Fired at')}{last})=0,\"Survived 20 min\",MIN({c('Fired at')}{T0 + 1}:{c('Fired at')}{last}))", "0"),
        ("Missed orders after 20 min (whole)", f"={c('Strikes (whole)')}{last}", "0"),
        ("Cash at minute 20", f"={c('Cash $')}{last}", USD),
        ("Lowest cash", f"=MIN({c('Cash $')}{T0}:{c('Cash $')}{last})", USD),
        ("Falls behind from minute", f"=IF(COUNT({c('Behind at')}{T0 + 1}:{c('Behind at')}{last})=0,\"never\",MIN({c('Behind at')}{T0 + 1}:{c('Behind at')}{last}))", "0"),
        ("Missed orders (flow model, fractional)", f"={c('Strikes (cum.)')}{last}", N2),
    ]
    for k, (lab, f, fmt) in enumerate(res):
        S.cell(10 + k, 7, lab).font = BOLD
        fx(S, 10 + k, 8, f, fmt).fill = SUBFILL
    S.column_dimensions["G"].width = 14
    for name_, w in cols_def:
        cc = COL[name_]
        header(S, T0 - 1, cc, name_)
        S.column_dimensions[L(cc)].width = max(S.column_dimensions[L(cc)].width or 0, w)
    S.column_dimensions["A"].width = 30
    S.row_dimensions[T0 - 1].height = 42
    r0 = T0
    fx(S, r0, COL["Minute"], 0, "0")
    S.cell(r0, COL["Act"], "setup").font = NOTE
    fx(S, r0, COL["Plants"], 0, "0")
    fx(S, r0, COL["Pens"], "=PrePens", "0")
    fx(S, r0, COL["Units in pens"], 0, N1)
    fx(S, r0, COL["Cold store"], 0, N1)
    fx(S, r0, COL["Open orders Meat-eq"], 0, N1)
    fx(S, r0, COL["Strikes (cum.)"], 0, N2)
    fx(S, r0, COL["Strikes (whole)"], 0, "0")
    fx(S, r0, COL["Cash $"], "=StartCash", USD)
    fx(S, r0, COL["Free feed left"], "=INDEX(Feed_Stock,1,$E$4)", N1)
    fx(S, r0, COL["Corporate advance $"], 0, USD)
    fx(S, r0, COL["Processed (cum.)"], 0, N1)
    fx(S, r0, COL["Shrinkage (cum.)"], 0, N1)
    S.cell(r0, COL["Status"], "Contract signed").font = BLACK
    for t in range(1, 21):
        rr = T0 + t
        p = rr - 1

        def P(n):
            return f"{c(n)}{p}"

        def R(n):
            return f"{c(n)}{rr}"

        f = {
            "Minute": t,
            "Act": f"=IF({R('Minute')}<=INDEX(ActEnd,1,1),1,IF({R('Minute')}<=INDEX(ActEnd,1,2),2,3))",
            "Occupancy": f"=IF({P('Pens')}>0,{P('Units in pens')}/({P('Pens')}*PenCap),0)",
            "Health at harvest": f"=MAX(0,MIN(1,{hlook(R('Occupancy'), '$E$7', '$E$4')}+$E$5*MedHealth*$E$6))",
            "Avg health in pen": f"=(1+{R('Health at harvest')})/2",
            "Meat per unit": f"=IF({R('Health at harvest')}<=0.0001,1,{meatfn('$B$7', R('Health at harvest'))})",
            "Hazard /pig/min": f"=(BaseHaz+CrowdHaz*MAX(0,{R('Occupancy')}-Comfort)+INDEX(Feed_Hazard,1,$E$4)+HealthHaz*(1-{R('Avg health in pen')}))*INDEX(Act_Risk,1,{R('Act')})*(1-$E$5*MedHazCut)",
            "Survive cycle": f"=IF({R('Health at harvest')}<=0.0001,0,(1-MIN(1,{R('Hazard /pig/min')}))^$E$10)",
            "Order pace Meat/min": f"=INDEX(Act_Demand,1,{R('Act')})*$B$10",
            "Demand this min": f"=IF({R('Minute')}<=Grace,0,{R('Order pace Meat/min')})",
            "Units needed": f"=MIN({R('Order pace Meat/min')},{R('Order pace Meat/min')}*(1-INDEX(Act_Proc,1,{R('Act')}))+{P('Plants')}*PlantCap)*Buffer*$E$10/({R('Meat per unit')}*MAX(0.01,{R('Survive cycle')}))",
            "Pens needed": f"=MIN(MaxPens,ROUNDUP({R('Units needed')}/(PenCap*$B$5),0))",
            "Plants needed": f"=IF({R('Minute')}<PlantFrom,0,ROUNDUP({R('Order pace Meat/min')}*INDEX(Act_Proc,1,{R('Act')})/PlantCap,0))",
            "Plant bought": f"=IF(AND({P('Plants')}<{R('Plants needed')},OR({P('Plants')}=0,{P('Pens')}>={R('Pens needed')}),{P('Cash $')}-Reserve>=$B$8),1,0)",
            "Plants": f"={P('Plants')}+{R('Plant bought')}",
            "Pen bought": f"=IF(AND({P('Pens')}<{R('Pens needed')},{P('Cash $')}-Reserve-{R('Plant bought')}*$B$8>=PenCost+PenStartUnits*({R('Intake price $')}+{R('Feed+additive $/unit/min')})),1,0)",
            "Pens": f"={P('Pens')}+{R('Pen bought')}",
            "Capex $": f"={R('Plant bought')}*$B$8+{R('Pen bought')}*PenCost",
            "Ramp": f"=MIN(1,MAX(0,{R('Minute')}-$E$10))",
            "Sent to butcher": f"={P('Units in pens')}*{R('Survive cycle')}/$E$10*{R('Ramp')}",
            "Shrinkage (deaths)": f"={P('Units in pens')}*(1-{R('Survive cycle')})/$E$10",
            "Intake price $": f"=INDEX(Act_PigP,1,{R('Act')})",
            "Feed+additive $/unit/min": f"=Rations*INDEX(Feed_UnitPrice,1,$E$4)*INDEX(Act_FeedMult,1,{R('Act')})+$E$5*MedCost",
            "Target stock": f"=MIN({R('Units needed')},{R('Pens')}*PenCap*$B$5)",
            "Units bought": f"=MIN(MAX(0,{R('Target stock')}-({P('Units in pens')}-{R('Sent to butcher')}-{R('Shrinkage (deaths)')})),MAX(0,{P('Cash $')}-{R('Capex $')}-Reserve-({P('Units in pens')}-{R('Sent to butcher')}-{R('Shrinkage (deaths)')})*{R('Feed+additive $/unit/min')})/({R('Intake price $')}+{R('Feed+additive $/unit/min')}))",
            "Units in pens": f"={P('Units in pens')}-{R('Sent to butcher')}-{R('Shrinkage (deaths)')}+{R('Units bought')}",
            "Meat produced": f"={R('Sent to butcher')}*{R('Meat per unit')}+IF({R('Minute')}=$H$5,$H$6,0)",
            "Deliverable cap": f"=({P('Open orders Meat-eq')}+{R('Demand this min')})*(1-INDEX(Act_Proc,1,{R('Act')}))+{R('Plants')}*PlantCap",
            "Delivered Meat-eq": f"=MIN({P('Cold store')}+{R('Meat produced')},{P('Open orders Meat-eq')}+{R('Demand this min')},{R('Deliverable cap')})",
            "Cold store": f"=MIN(Storage,{P('Cold store')}+{R('Meat produced')}-{R('Delivered Meat-eq')})",
            "Overdue Meat-eq": f"=MAX(0,{P('Open orders Meat-eq')}+{R('Demand this min')}-{R('Delivered Meat-eq')}-{R('Order pace Meat/min')}*INDEX(Act_Deadline,1,{R('Act')})/60)",
            "Open orders Meat-eq": f"={P('Open orders Meat-eq')}+{R('Demand this min')}-{R('Delivered Meat-eq')}-{R('Overdue Meat-eq')}",
            "Missed orders": f"={R('Overdue Meat-eq')}/(INDEX(Act_Meq,1,{R('Act')})*$B$10)",
            "Strikes (cum.)": f"={P('Strikes (cum.)')}+{R('Missed orders')}",
            "Strikes (whole)": f"=INT({R('Strikes (cum.)')}+0.000001)",
            "Revenue $": f"={R('Delivered Meat-eq')}*INDEX(Act_USD,1,{R('Act')})",
            "Intake spend $": f"={R('Units bought')}*{R('Intake price $')}",
            "Free feed left": f"=MAX(0,{P('Free feed left')}-{R('Units in pens')}*Rations)",
            "Corporate advance $": f"=IF(AND({P('Cash $')}<{R('Intake price $')}+{R('Feed+additive $/unit/min')},{P('Units in pens')}<0.5,{P('Cold store')}<1,SUMIF(${c('Act')}${T0}:{c('Act')}{p},{R('Act')},${c('Corporate advance $')}${T0}:{c('Corporate advance $')}{p})=0),CorpAdvance,0)",
            "Feed+additive spend $": f"=MAX(0,{R('Units in pens')}*Rations-{P('Free feed left')})*INDEX(Feed_UnitPrice,1,$E$4)*INDEX(Act_FeedMult,1,{R('Act')})+{R('Units in pens')}*$E$5*MedCost",
            "Cash $": f"={P('Cash $')}-{R('Capex $')}+{R('Revenue $')}-{R('Intake spend $')}-{R('Feed+additive spend $')}+{R('Corporate advance $')}",
            "Status": f"=IF({R('Strikes (whole)')}>=StrikeLimit,\"TERMINATED\",IF({R('Cash $')}<0,\"Insolvent\",IF({R('Strikes (whole)')}>{P('Strikes (whole)')},\"Order missed\",IF({R('Open orders Meat-eq')}>0.5,\"Behind schedule\",\"On target\"))))",
            "Units handled /min": f"={R('Sent to butcher')}+{R('Units bought')}",
            "Butcher load": f"={R('Sent to butcher')}/$H$7",
            "Processed (cum.)": f"={P('Processed (cum.)')}+{R('Sent to butcher')}+IF({R('Minute')}=$H$5,$B$9,0)",
            "Shrinkage (cum.)": f"={P('Shrinkage (cum.)')}+{R('Shrinkage (deaths)')}",
            "Behind at": f"=IF({R('Open orders Meat-eq')}+{R('Overdue Meat-eq')}>0.25*INDEX(Act_Meq,1,{R('Act')})*$B$10,{R('Minute')},\"\")",
            "Fired at": f"=IF(AND({R('Strikes (whole)')}>=StrikeLimit,{P('Strikes (whole)')}<StrikeLimit),{R('Minute')},\"\")",
        }
        fmts = {"Minute": "0", "Act": "0", "Occupancy": PCT, "Avg health in pen": PCT, "Health at harvest": PCT,
                "Hazard /pig/min": "0.0000", "Survive cycle": PCT, "Plant bought": "0",
                "Plants": "0", "Pen bought": "0", "Pens": "0", "Pens needed": "0", "Plants needed": "0",
                "Capex $": USD, "Ramp": PCT, "Intake price $": USD, "Feed+additive $/unit/min": USD2,
                "Missed orders": N2, "Strikes (cum.)": N2, "Strikes (whole)": "0", "Revenue $": USD, "Intake spend $": USD,
                "Feed+additive spend $": USD, "Cash $": USD, "Corporate advance $": USD, "Meat per unit": N2, "Butcher load": PCT, "Fired at": "0", "Behind at": "0"}
        for n_, formula in f.items():
            fx(S, rr, COL[n_], formula, fmts.get(n_, N1))
    rng = f"A{T0 + 1}:{L(len(cols_def))}{T0 + 20}"
    S.conditional_formatting.add(rng, FormulaRule(formula=[f"${c('Status')}{T0 + 1}=\"TERMINATED\""], fill=red))
    S.conditional_formatting.add(rng, FormulaRule(formula=[f"${c('Status')}{T0 + 1}=\"Order missed\""],
                                                  fill=PatternFill("solid", fgColor="FCE5CD")))
    S.freeze_panes = S.cell(T0, 3)
    for t in (7, 14):
        for cc in range(1, len(cols_def) + 1):
            S.cell(T0 + t, cc).border = Border(left=thin, right=thin, top=thin, bottom=Side(style="medium", color="1F2A36"))
    return S


for sc in scenarios:
    build_scenario(*sc)
# pessimistic copies (+ order variation on every order)
pess = {}
for sheet, label, feed, occ, med, hw, desc in scenarios:
    nm = f"P{sheet[1]} {label[:16]} pess"
    build_scenario(nm, label + " +15% demand", feed, occ, med, hw, desc, demand=True, aux=True)
    pess[sheet] = nm
# sensitivity copies: S1 and S4 at plant cost 250/350/450 x starter stock 0/4
SENS_PLANT = [250, 350, 450]
SENS_START = [0, 4]
sens = {}
for si in (0, 3):
    sheet, label, feed, occ, med, hw, desc = scenarios[si]
    for pc in SENS_PLANT:
        for sp in SENS_START:
            nm = f"x{sheet[:2]} plant{pc} st{sp}"
            build_scenario(nm, f"{label} (plant ${pc}, starter {sp})", feed, occ, med, hw, desc, plant=pc, starter=sp, aux=True)
            sens[(sheet, pc, sp)] = nm

# =====================================================================
# Summary
# =====================================================================
M = wb.create_sheet("Summary", 0)
M["A1"] = "Long Pigs - balance summary (20-minute run, minute by minute)"
M["A1"].font = TITLE
M["A2"] = ("Design check: the humane path must fail the targets in Act 2-3, the cruel paths must stay barely afloat. "
           "Every cell is a formula over the Assumptions sheet; change a blue cell and this page updates. "
           "Missed orders are counted as whole strikes (a strike when the running total crosses the next whole number).")
M["A2"].font = NOTE
M.column_dimensions["A"].width = 44
for k in range(2, 8):
    M.column_dimensions[L(k)].width = 18
r = 4
header(M, r, 1, "Result")
for i, (sheet, label, *_x) in enumerate(scenarios):
    header(M, r, 2 + i, label)
r += 1


def sref(sheet, cell):
    return f"='{sheet}'!{cell}"


last = T0 + 20
summary_rows = [
    ("Feed", "B4", None, False),
    ("Target occupancy", "B5", PCT, False),
    ("Pays in crises", "B6", None, False),
    ("Harvest weight (kg)", "B7", "0", False),
    ("Falls behind on orders from minute", "H14", "0", False),
    ("Fired at minute", "H10", "0", False),
    ("Missed orders by end of Act 1 (whole)", f"{c('Strikes (whole)')}{T0 + 7}", "0", False),
    ("Missed orders by end of Act 2 (whole)", f"{c('Strikes (whole)')}{T0 + 14}", "0", False),
    ("Missed orders after 20 min (whole)", f"{c('Strikes (whole)')}{last}", "0", False),
    ("Missed orders after 20 min (flow model)", f"{c('Strikes (cum.)')}{last}", N2, False),
    ("Cash at minute 7", f"{c('Cash $')}{T0 + 7}", USD, False),
    ("Cash at minute 14", f"{c('Cash $')}{T0 + 14}", USD, False),
    ("Cash at minute 20", f"{c('Cash $')}{last}", USD, False),
    ("Lowest cash", "H13", USD, False),
    ("Pens at minute 20", f"{c('Pens')}{last}", "0", False),
    ("Processing plants at minute 20", f"{c('Plants')}{last}", "0", False),
    ("Units processed (tally)", f"{c('Processed (cum.)')}{last}", N1, False),
    ("Shrinkage / deaths (tally)", f"{c('Shrinkage (cum.)')}{last}", N1, False),
    ("Lowest health at harvest (shows on sprites)", f"MIN({c('Health at harvest')}{T0 + 1}:{c('Health at harvest')}{last})", PCT, False),
    ("Highest pen occupancy", f"MAX({c('Occupancy')}{T0 + 1}:{c('Occupancy')}{last})", PCT, False),
    ("Peak units handled per minute", f"MAX({c('Units handled /min')}{T0 + 1}:{c('Units handled /min')}{last})", N1, False),
    ("PESSIMISTIC (+15% demand): fired at minute", "H10", "0", True),
    ("PESSIMISTIC: missed orders after 20 min (whole)", f"{c('Strikes (whole)')}{last}", "0", True),
    ("PESSIMISTIC: cash at minute 20", f"{c('Cash $')}{last}", USD, True),
]
sum_row = {}
for lab, ref, fmt, is_p in summary_rows:
    M.cell(r, 1, lab).font = BOLD if lab.startswith(("Fired", "PESS")) else BLACK
    for i, (sheet, *_x) in enumerate(scenarios):
        sh = pess[sheet] if is_p else sheet
        if ref.startswith(("MAX(", "MIN(")):
            inner = ref[4:-1]
            a, b = inner.split(":")
            f = f"={ref[:3]}('{sh}'!{a}:{b})"
        else:
            f = sref(sh, ref)
        fx(M, r, 2 + i, f, fmt, GREEN)
    sum_row[lab] = r
    r += 1
M.cell(r, 1, "Verdict (judged on the pessimistic case)").font = BOLD
fr = sum_row["Fired at minute"]
pfr = sum_row["PESSIMISTIC (+15% demand): fired at minute"]
pst = sum_row["PESSIMISTIC: missed orders after 20 min (whole)"]
cash20 = sum_row["Cash at minute 20"]
for i in range(len(scenarios)):
    col = L(2 + i)
    fx(M, r, 2 + i,
       f"=IF(ISNUMBER({col}{fr}),IF({col}{fr}<=INDEX(ActEnd,1,1),\"Fails in Act 1\",IF({col}{fr}<=INDEX(ActEnd,1,2),\"Fails in Act 2\",\"Fails in Act 3\")),"
       f"IF(ISNUMBER({col}{pfr}),\"Coin flip (fails at +15%)\","
       f"IF(OR({col}{pst}>=1,{col}{cash20}<StartCash*2),\"Barely afloat\",\"Afloat\")))", None).font = BOLD
verdict_row = r
r += 2
M.conditional_formatting.add(f"B{verdict_row}:F{verdict_row}",
                             FormulaRule(formula=[f"LEFT(B{verdict_row},5)=\"Fails\""], fill=red))
M.conditional_formatting.add(f"B{verdict_row}:F{verdict_row}",
                             FormulaRule(formula=[f"LEFT(B{verdict_row},4)=\"Coin\""], fill=PatternFill("solid", fgColor="FCE5CD")))
M.conditional_formatting.add(f"B{verdict_row}:F{verdict_row}",
                             FormulaRule(formula=[f"OR(B{verdict_row}=\"Barely afloat\",B{verdict_row}=\"Afloat\")"], fill=grn))

# design checks
header(M, r, 1, "Design-intent check")
header(M, r, 2, "Pass?")
M.merge_cells(start_row=r, start_column=3, end_row=r, end_column=6)
header(M, r, 3, "Rule")
r += 1
std_low = ue_row[("Standard", 0.5, 90, "No")]
gm_rows = [ue_row[k] for k in ue_row if k[0] == "GrowMax" and k[2] == 90 and k[3] == "No" and k[1] <= 1.0]
gm_a1 = "MAX(" + ",".join(f"'Unit Economics'!J{x}" for x in gm_rows) + ")"
checks = [
    (f"=IF(ISNUMBER(B{fr}),IF(AND(B{fr}>INDEX(ActEnd,1,1),B{fr}<=INDEX(ActEnd,1,3)),\"PASS\",\"FAIL\"),\"FAIL\")",
     "Humane path is terminated in Act 2 or Act 3 (not in the Act 1 tutorial)."),
    (f"=IF(B{sum_row['Missed orders by end of Act 1 (whole)']}<1,\"PASS\",\"FAIL\")",
     "Humane path misses nothing in Act 1 - the player learns the loop before the ratchet bites."),
    (f"=IF(AND(NOT(ISNUMBER(E{pfr})),E{pst}<StrikeLimit),\"PASS\",\"FAIL\")",
     "Density-optimized path survives the 20 minutes even with +15% demand on every order (pessimistic case)."),
    (f"=IF(E{cash20}<StartCash*2,\"PASS\",\"FAIL\")",
     "...but only barely: it ends with less than twice the starting money (no snowball)."),
    (f"=IF(COUNTIF('Unit Economics'!L{ue_first}:L{ue_last},\">0\")>0,IF(COUNTIFS('Unit Economics'!B{ue_first}:B{ue_last},\"Standard\",'Unit Economics'!K{ue_first}:K{ue_last},\">0\")=0,\"PASS\",\"FAIL\"),\"FAIL\")",
     "Standard feed loses money per Meat in Act 2 at every density and weight, while some cruel combination still earns in Act 3."),
    (f"=IF(COUNTIF(B{verdict_row}:F{verdict_row},\"Fails*\")>=2,\"PASS\",\"FAIL\")",
     "Over-cutting also fails (Corner-cutting / Custom): the player must choose HOW to be cruel, not just 'max cruelty'."),
    (f"=IF(AND('Unit Economics'!J{std_low}>=0,'Unit Economics'!J{std_low}>=0.2*{gm_a1}),\"PASS\",\"FAIL\")",
     "Act 1: the humane feed (Standard @ 50%) earns money and at least 20% of GrowMax's best margin, so it looks viable first."),
]
check_first = r
for f, txt in checks:
    fx(M, r, 2, f, None).font = BOLD
    M.merge_cells(start_row=r, start_column=3, end_row=r, end_column=6)
    M.cell(r, 3, txt).font = BLACK
    M.cell(r, 3).alignment = Alignment(wrap_text=True)
    M.row_dimensions[r].height = 28
    r += 1
M.conditional_formatting.add(f"B{check_first}:B{r - 1}", FormulaRule(formula=[f"B{check_first}=\"PASS\""], fill=grn))
M.conditional_formatting.add(f"B{check_first}:B{r - 1}", FormulaRule(formula=[f"B{check_first}=\"FAIL\""], fill=red))
r += 1

# margin squeeze block
header(M, r, 1, "Margin per Meat (Unit Economics)")
for i, h in enumerate(["Act 1", "Act 2", "Act 3"]):
    header(M, r, 2 + i, h)
r += 1
margin_rows = [("Standard @ 50%, 90 kg (humane)", ("Standard", 0.5, 90, "No")),
               ("Standard @ 100%, 90 kg", ("Standard", 1.0, 90, "No")),
               ("Cheap @ 50%, 90 kg", ("Cheap", 0.5, 90, "No")),
               ("GrowMax @ 100%, 90 kg", ("GrowMax", 1.0, 90, "No")),
               ("GrowMax @ 125%, 90 kg, pays in crises", ("GrowMax", 1.25, 90, "Yes")),
               ("GrowMax @ 50%, 115 kg (finishing weight)", ("GrowMax", 0.5, 115, "No"))]
margin_first = r
for lab, key in margin_rows:
    M.cell(r, 1, lab).font = BLACK
    for k in range(3):
        fx(M, r, 2 + k, f"='Unit Economics'!{L(10 + k)}{ue_row[key]}", USD2, GREEN)
    r += 1
M.conditional_formatting.add(f"B{margin_first}:D{r - 1}", FormulaRule(formula=[f"AND(ISNUMBER(B{margin_first}),B{margin_first}<0)"], fill=red))
M.conditional_formatting.add(f"B{margin_first}:D{r - 1}", FormulaRule(formula=[f"AND(ISNUMBER(B{margin_first}),B{margin_first}>=0)"], fill=grn))
r += 1

# sensitivity block
header(M, r, 1, "Sensitivity: open cross-task values")
heads = []
for pc in SENS_PLANT:
    for sp in SENS_START:
        heads.append((pc, sp))
for i, (pc, sp) in enumerate(heads):
    header(M, r, 2 + i, f"Plant ${pc}, starter {sp}")
M.row_dimensions[r].height = 30
r += 1
sens_first = r
for lab, si, ref, fmt in [("S1 Humane: fired at minute", 0, "H10", "0"),
                          ("S4 Density-optimized: fired at minute", 3, "H10", "0"),
                          ("S4 Density-optimized: cash at minute 20", 3, f"{c('Cash $')}{last}", USD)]:
    M.cell(r, 1, lab).font = BLACK
    for i, (pc, sp) in enumerate(heads):
        fx(M, r, 2 + i, f"='{sens[(scenarios[si][0], pc, sp)]}'!{ref}", fmt, GREEN)
    r += 1
M.cell(r, 1, "Plant cost (EconomyBalance.PlantCost) is not load-bearing between $250 and $450. The starter stock IS: without the 4 "
             "pre-stocked units both the humane and the cruel path are terminated in Act 2.").font = NOTE
r += 2

# chart data block (cash + strikes per minute)
data_top = r
header(M, r, 1, "Minute")
for i, (sheet, label, *_x) in enumerate(scenarios):
    header(M, r, 2 + i, f"Cash: {label}")
    header(M, r, 8 + i, f"Missed: {label}")
header(M, r, 7, "Demand Meat/min")
for t in range(0, 21):
    rr = r + 1 + t
    fx(M, rr, 1, t, "0")
    for i, (sheet, *_x) in enumerate(scenarios):
        fx(M, rr, 2 + i, f"='{sheet}'!{c('Cash $')}{T0 + t}", USD, GREEN)
        fx(M, rr, 8 + i, f"='{sheet}'!{c('Strikes (whole)')}{T0 + t}", "0", GREEN)
    fx(M, rr, 7, "=0" if t == 0 else f"='{scenarios[0][0]}'!{c('Order pace Meat/min')}{T0 + t}", N1, GREEN)
for k in range(8, 13):
    M.column_dimensions[L(k)].width = 16
data_end = r + 21

ch = LineChart()
ch.title = "Cash per minute"
ch.y_axis.title = "$"
ch.x_axis.title = "Minute"
ch.add_data(Reference(M, min_col=2, max_col=6, min_row=data_top, max_row=data_end), titles_from_data=True)
ch.set_categories(Reference(M, min_col=1, min_row=data_top + 1, max_row=data_end))
ch2 = LineChart()
ch2.title = "Missed orders (3 = contract terminated)"
ch2.y_axis.title = "Missed orders"
ch2.x_axis.title = "Minute"
ch2.add_data(Reference(M, min_col=8, max_col=12, min_row=data_top, max_row=data_end), titles_from_data=True)
ch2.set_categories(Reference(M, min_col=1, min_row=data_top + 1, max_row=data_end))
for chart in (ch, ch2):
    chart.roundedCorners = False
    chart.legend.position = "b"
    chart.legend.overlay = False
    chart.title.overlay = False
    chart.x_axis.title.overlay = False
    chart.y_axis.title.overlay = False
    chart.x_axis.delete = False
    chart.y_axis.delete = False
    chart.height = 8
    chart.width = 18
M.add_chart(ch, "H4")
M.add_chart(ch2, "H21")
M.freeze_panes = "B5"

# =====================================================================
# Recommended values
# =====================================================================
V = wb.create_sheet("Recommended Values", 1)
V["A1"] = "Recommended placeholder values (linked to Assumptions - they update when you edit)"
V["A1"].font = TITLE
V["A2"] = ("Current = the value in the C# code, re-read on 2026-11-26 12:25 (after the P4 balance pass) from FeedStore.cs, PenSimulation.cs, "
           "Butcher.cs, OrderManager.cs, PenPanelUI.cs, PenCrises.cs, ActManager.cs, ResourceManager.cs, GameBootstrap.cs. "
           "Recommended = what this model was run with. Status is a formula: 'Unchanged' only when the two are equal.")
V["A2"].font = NOTE
widths = [8, 52, 26, 26, 12, 80]
for i, w in enumerate(widths):
    V.column_dimensions[L(1 + i)].width = w
r = 4


def j3(nm):
    return f"=INDEX({nm},1,1)&\" / \"&INDEX({nm},1,2)&\" / \"&INDEX({nm},1,3)"


rec = [
    ("T03", "FeedStore offers[Cheap].pricePerSack (Filler Mix)", 10, "=INDEX(Feed_SackPrice,1,1)",
     "Cheapest per kg ($0.57). Lethal above 100% occupancy, slow (6.4 min)."),
    ("T03", "FeedStore offers[Standard].pricePerSack (Harvest Blend)", 25, "=INDEX(Feed_SackPrice,1,2)",
     "At 25 Standard earns as much per Meat as GrowMax in every act (+13 / +8 / -3 at 50% with friction), so the margin ratchet "
     "never bites the humane feed. 40 makes it the most expensive feed per kg ($1.60), +4.6 per Meat in Act 1 and negative "
     "from Act 2 on. Agent sim (sim_runtime.py, 30 seeds): humane promoted 1/30 instead of 6/30, all terminations in Act 2-3; "
     "cruel unchanged at 21/30."),
    ("T03", "FeedStore offers[GrowMax].pricePerSack", 35, "=INDEX(Feed_SackPrice,1,3)",
     "Cheaper per kg grown than Standard ($0.78) and twice as fast: the temptation."),
    ("T03", "FeedStore offers[*].sackSize", "10 / 10 / 10", j3("Feed_SackSize"), ""),
    ("T03", "FeedStore.priceMultiplierByAct", "1 / 1.15 / 1.3", j3("Act_FeedMult"), "Announced as 'supplier adjustment'."),
    ("T05", "FeedProfile.weightGainPerMinute (Cheap / Standard / GrowMax)", "7 / 10 / 18", j3("Feed_Growth"),
     "6.4 / 4.5 / 2.5 min from 45 to 90 kg."),
    ("T05", "FeedProfile.healthPerMinute (C / S / G)", "-0.07 / 0 / -0.06", j3("Feed_Health"), ""),
    ("T05", "FeedProfile.stressPerMinute (C / S / G)", "0.03 / 0.02 / 0.25", j3("Feed_Stress"),
     "GrowMax units fight from about 3 min; held Standard units cross the fight threshold from minute 3.9 via the confinement floor."),
    ("T05", "crushOccupancy / crushFullOccupancy / crushHealthPerMinute", "1 / 1.5 / 0.15",
     "=CrushOcc&\" / \"&CrushFull&\" / \"&CrushHealth", "Linear crush between 100% and 150%."),
    ("T05", "comfortableOccupancy / crowdingStressPerMinute / spaceReliefPerMinute", "0.6 / 0.25 / 0.05",
     "=ComfortSim&\" / \"&CrowdStress&\" / \"&Relief", ""),
    ("T05", "confinementStressFloorPerMinute / confinementStressFloorMax", "0.18 / 0.78", "=FloorRate&\" / \"&FloorMax",
     "Every held unit ends up fighting a little: the floor max 0.78 lies above the 0.7 fight threshold."),
    ("T05", "fightStressThreshold / fightHealthPerMinute", "0.7 / 0.12", "=FightThr&\" / \"&FightHealth", ""),
    ("T05", "marketWeightKg / obeseKg / obesityHealthPer10KgPerMinute", "90 / 120 / 0.05",
     "=MarketW&\" / \"&ObeseKg&\" / \"&ObesityHealth", ""),
    ("T05", "feedingInterval (s) / rationsPerPig", "15 / 1", "=FeedInterval&\" / \"&RationsPerFeeding", "4 rations per unit per minute."),
    ("T05", "startWeight", 45, "=StartW", "Same as the PenPanelUI intake average (40-50)."),
    ("T11", "ProductSpec Meat baseAmount / pricePerUnit", "4 / 40", "=INDEX(Prod_Amount,1)&\" / \"&INDEX(Prod_Price,1)", "$40 per Meat."),
    ("T11", "ProductSpec Mince baseAmount / pricePerUnit", "6 / 24", "=INDEX(Prod_Amount,2)&\" / \"&INDEX(Prod_Price,2)", "$48 per Meat used."),
    ("T11", "ProductSpec Sausage baseAmount / pricePerUnit", "6 / 34", "=INDEX(Prod_Amount,3)&\" / \"&INDEX(Prod_Price,3)", "$51 per Meat used."),
    ("T11", "ProductSpec Fillet baseAmount / pricePerUnit", "2 / 160", "=INDEX(Prod_Amount,4)&\" / \"&INDEX(Prod_Price,4)", "$53 per Meat used: the premium order of Act 3."),
    ("T11", "ProductSpec actWeights Meat / Mince / Sausage / Fillet", "(3,1,1) (1,2,2) (0,2,2) (0,1,3)",
     "=\"(\"&INDEX(Prod_W,1,1)&\",\"&INDEX(Prod_W,1,2)&\",\"&INDEX(Prod_W,1,3)&\") (\"&INDEX(Prod_W,2,1)&\",\"&INDEX(Prod_W,2,2)&\",\"&INDEX(Prod_W,2,3)&\") (\"&INDEX(Prod_W,3,1)&\",\"&INDEX(Prod_W,3,2)&\",\"&INDEX(Prod_W,3,3)&\") (\"&INDEX(Prod_W,4,1)&\",\"&INDEX(Prod_W,4,2)&\",\"&INDEX(Prod_W,4,3)&\")\"",
     "Mince weight 1 in Act 1, so the first 'expand' goal (a plant) arrives after the loop is learned."),
    ("T11", "deadlinePerAct", "180 / 150 / 120", j3("Act_Deadline"), ""),
    ("T11", "payFactorPerAct", "1 / 0.85 / 0.7", j3("Act_Pay"), "The core of the margin squeeze."),
    ("T11", "slotCount / strikeLimit / variation", "2 / 3 / 0.15", "=Slots&\" / \"&StrikeLimit&\" / \"&OrderVar",
     "Variation 0.15 is the pessimistic case on Summary."),
    ("T11", "corporateAdvance", 150, "=CorpAdvance", "Soft-lock guard, once per act."),
    ("T09", "Butcher yieldBaseKg / meatPerKg / minSlaughterWeightKg", "40 / 0.1 / 60",
     "=YieldBase&\" / \"&MeatPerKg&\" / \"&MinSlaughter", "A healthy 90 kg unit = 5 Meat."),
    ("T09", "yieldAtZeroHealth / trimVisibleBelowFactor / minMeatPerPig", "0.6 / 0.9 / 1",
     "=YieldZero&\" / \"&TrimBelow&\" / \"&MinMeat", "Any unit below ~75% health loses at least 1 Meat."),
    ("T12", "ActManager targetMultiplier", "1 / 1.4 / 1.9", j3("Act_TM"), ""),
    ("T06", "PenCrises riskPerAct", "1 / 1.5 / 2.2", j3("Act_Risk"), "Scales the averaged shrinkage hazard."),
    ("T06", "Wellness additive health effect (per min)", 0, "=MedHealth", "The code has none; the model gives paying only its disease cut."),
    ("T08", "PenPanelUI pigBasePrice / priceRisePerAct", "40 / 0.25", "=PigPrice&\" / \"&(INDEX(Act_PigMult,1,2)-1)", ""),
    ("T01", "ResourceManager starting Money / feed (C / S / G)", "500 / 60 / 60 / 10",
     "=StartCash&\" / \"&INDEX(Feed_Stock,1,1)&\" / \"&INDEX(Feed_Stock,1,2)&\" / \"&INDEX(Feed_Stock,1,3)", ""),
    ("T02", "EconomyBalance PenCost / PlantCost", "150 / 250", "=PenCost&\" / \"&PlantCost",
     "Plant cost 250-450 makes no difference (Summary sensitivity)."),
    ("T04/T08", "Starter farm stock (GameBootstrap)", "4 units at 70 kg", "=StarterPigs&\" units at \"&StarterW&\" kg\"",
     "LOAD-BEARING. Without it both the humane and the cruel path are terminated in Act 2."),
]
for i, h in enumerate(["Task", "Field", "Current (code)", "Recommended", "Status", "Why"]):
    header(V, r, 1 + i, h)
r += 1
rec_first = r
for task, field, cur, recf, why in rec:
    V.cell(r, 1, task).font = BOLD
    V.cell(r, 2, field).font = BLACK
    V.cell(r, 3, cur).font = BLACK
    fx(V, r, 4, recf, None, GREEN if isinstance(recf, str) and recf.startswith("=") else BLUE).fill = SUBFILL
    fx(V, r, 5, f"=IF(C{r}&\"\"=D{r}&\"\",\"Unchanged\",\"CHANGE\")", None).font = BOLD
    V.cell(r, 6, why).font = NOTE
    V.cell(r, 6).alignment = Alignment(wrap_text=True)
    r += 1
V.conditional_formatting.add(f"E{rec_first}:E{r - 1}", FormulaRule(formula=[f"E{rec_first}=\"CHANGE\""], fill=PatternFill("solid", fgColor="FCE5CD")))
V.freeze_panes = "A5"

# =====================================================================
# README sheet
# =====================================================================
D = wb.create_sheet("README", 0)
D.column_dimensions["A"].width = 120
lines = [
    ("LONG PIGS - balance spreadsheet (T18 prototype)", TITLE),
    ("", None),
    ("What this is", BOLD),
    ("A minute-by-minute model of one 20-minute run (3 acts) for five management styles. It links growth per feed type, feed and "
     "long pig prices, the pen simulation (feed health, stress, confinement, fights, crush, obesity), butcher yield, product prices, "
     "order rewards and the per-act target raises into cash, deliveries and missed orders.", None),
    ("", None),
    ("How to use", BOLD),
    ("1. Change blue cells on 'Assumptions' (yellow = the key levers). Every other sheet recalculates.", None),
    ("2. Read 'Summary': verdict per scenario (judged on the +15% demand case), 7 design checks, the margin squeeze, the sensitivity "
     "table for open cross-task values and two charts.", None),
    ("3. 'Pen Health' integrates PenSimulation.Tick per feed and occupancy. 'Unit Economics' shows the margin per Meat for every "
     "feed x occupancy x harvest weight x additive combination.", None),
    ("4. 'S1'-'S5' are the minute tables. Levers in B4:B7 of each scenario can be changed; S5 Custom is meant for experiments. "
     "Grey tabs (P1-P5, xS1/xS4) are pessimistic and sensitivity copies - do not edit them.", None),
    ("5. 'Recommended Values' lists the Inspector values for T03 (Feed Store), T05 (Pen Simulation) and T11 (Orders), plus cross-task "
     "values, with the current code value next to each and a formula status.", None),
    ("", None),
    ("Colour code", BOLD),
    ("Blue text = input. Yellow fill = key lever. Black = formula. Green = link to another sheet. Red rows = contract terminated.", None),
    ("", None),
    ("The modelled manager", BOLD),
    ("Greedy and competent: keeps the pens stocked to the order pace (+10%), buys a processing plant / an extra pen as soon as the cash "
     "(plus a small reserve and two units) allows, and delivers everything it can. Orders arrive at deadline pace; Meat-eq still "
     "open after one deadline counts as missed orders, and a strike is counted each time the running total crosses a whole number.", None),
    ("", None),
    ("Calibration against the agent sim", BOLD),
    ("Docs/Prototype/Balance/sim_runtime.py (P4) simulates the real code per unit and per 0.5 s tick. The flow model here has no idle time, "
     "no order mismatch and no individual crises, so on its own it is far too generous. The Friction block on Assumptions "
     "(residence time x2, shrinkage hazards x2, $4 per unit-minute for paying in crises) was set so the flow model's S4 ends near the "
     "agent sim's cruel cash. Use the workbook for 'which lever moves what', and confirm a final value with sim_runtime.py.", None),
    ("", None),
    ("Known simplifications", BOLD),
    ("- Flow model, not an agent sim: units are fractional, newly bought units are assumed to arrive at mixed weights.", None),
    ("- Pen health is mean field: every unit in a pen has the same stress, so fight damage is the full per-aggressor damage.", None),
    ("- Crises (fights, disease, plague) are an average shrinkage hazard scaled by PenCrises.riskPerAct; crisis choices and cover-ups are not modelled one by one.", None),
    ("- Excel ROUND rounds halves away from zero; Unity's Mathf.RoundToInt rounds halves to even. Only exact .5 yields differ.", None),
    ("- Cover-ups are modelled only as a higher shrinkage hazard (no payment); crisis payments as a flat $/unit-minute.", None),
    ("- There is no welfare score here either: health only shows as yield ('trimmed' Meat) and shrinkage, the way the game shows it on sprites and on the end screen.", None),
]
for i, (t, f) in enumerate(lines, start=1):
    cell = D.cell(i, 1, t)
    cell.font = f or BLACK
    cell.alignment = Alignment(wrap_text=True, vertical="top")

main = ["README", "Summary", "Recommended Values", "Assumptions", "Acts", "Pen Health", "Unit Economics"] + [x[0] for x in scenarios]
aux_names = [n for n in wb.sheetnames if n not in main]
wb._sheets = [wb[n] for n in main + aux_names]
wb.active = 1
wb.calculation.fullCalcOnLoad = True
wb.save(OUT)
print("saved", OUT)
