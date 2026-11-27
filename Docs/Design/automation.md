# Automation and production choice (package AUT)

**Intent.** Conveyor belts take the last human touch out of the farm. Units ride a belt into the Butcher as cargo,
Meat leaves in crates, the plant follows the order board, and the dock ships without a click. Marbles calls this
"hands-free processing". Automation saves clicks and attention. It costs money, and it never gets around the ratchet:
a humane farm still misses targets, with or without belts.

## Pieces

| Piece | Size / cost | What it does |
|---|---|---|
| Conveyor Belt | 1x1, **$5 / tile** (`AutomationBalance.BeltCost`) | Carries items at **1.5 tiles/s**. Items keep **0.5 tile** spacing (max 2 per tile), queue behind each other and wait at the exit edge when nothing takes them. A tile whose front item has waited 0.4 s **flashes red**. |
| Shipping Dock | 2x2, **$200** (`AutomationBalance.DockCost`) | Takes crates from input belts into a 40-unit loading bay. Delivers to accepted orders of the same product (earliest deadline first). Sells surplus at the spot price, or holds it. Click (or `ShipStock()`) delivers farm stock to accepted orders. |
| Pen: Auto-ship | toggle | Sends ready units (>= market weight, 90 kg, heaviest first, one every 0.8 s) onto a free output belt as sprites. You can't switch it on without an output belt (`Pen.NoBeltReason`). |
| Butcher | - | Input belts: units join the line while fewer than 3 wait (`beltQueueLimit`). Output belt: Meat leaves in crates of up to 5 (`MeatPerCrate`). Without an output belt, or while it is blocked, Meat goes to cold storage and waits for the click as before. |
| Processing Plant | - | Input belts fill a 15-Meat hopper that is used before farm stock. Output belt: one crate per finished batch. Without one, output goes to cold storage and waits for the click. **Production choice**: Mince / Fillet / Sausage / Auto. |

Catalog hotkeys: 1 Pen, 2 Butcher, 3 Plant, 4 Feed Store, **5 Conveyor Belt**, **6 Shipping Dock**.

## Laying belts (no building rotation)

* With the Conveyor Belt selected, one ghost tile follows the mouse. **R** turns it (single-click placement).
* **Left-drag** lays a straight or L-shaped run. Each tile points the way the drag goes. The axis the mouse moves
  along first becomes the first leg, and the corner tile already points along the second leg.
* Ghost colours: green = new tile, blue = existing belt (it is re-routed for free), red = occupied or over budget.
  On release you pay for as many new tiles as the budget covers, in drag order.
* The mode stays on for the next run. Esc, right click or the hotkey again leaves it.
* **Demolish works per tile** (select a tile, Demolish, 50% refund). Items on a demolished tile are never lost:
  units go to the Butcher queue (the manual send path), crates go to farm stock.

## Ports

A belt tile that sits next to a building's footprint and **points away** from it is that building's **OUTPUT**.
A tile that **points into** a footprint is that building's **INPUT**. If one tile sits between two buildings, it can
be the output of the first and the input of the second at the same time (the starter tile works this way).
A building that can't take the item (a crate at the Butcher, a unit at the dock, a full hopper or bay) leaves it
waiting on the belt, and the tile flashes. Two tiles that point at each other never hand items back and forth.

## Production choice ("follow open orders")

`ProcessingPlant.Choice` = `PlantProduct.Mince | Fillet | Sausage | Auto` (enum in GameTypes.cs; new plants
start on Auto). Auto re-checks every 1.5 s and switches products only between batches. It picks the processed product
with the largest **unmet accepted-order demand, measured in Meat**: units owed, minus farm stock, cold stores, other
plants' running batches, crates on belts and dock bays, then multiplied by the Meat per unit of that product.
If no accepted order needs anything, offered orders break the tie. With no demand at all, it keeps the last product.
Setting `Product` or calling `SetProduct` is a manual choice and turns Auto off. Q/E and right click cycle
Mince, Fillet, Sausage, Auto.

## Spot market

Surplus means goods that no accepted or offered order wants. They stay in the bay for 6 s and are then sold at
`OrderManager.SpotPricePerUnit` = base price per unit x the act's pay factor x **0.5** (`spotPriceFactor`).
For example, Act 1 Meat sells at $20 and Act 3 Fillet at $56. With "Sell surplus" off (X while the dock is selected),
goods wait in the bay until an order wants them or the bay is full. A full bay backs the belts up.

## Starter farm

One free tile is already laid between the starter pen and the Butcher, at cell (23, 24), pointing east (+x). It is
the pen's output and the Butcher's input. Auto-ship is off. Switching it on is the lesson, and the rest of the line
(Butcher -> plant -> dock) is the player's job.

## Balance check (`Docs/Prototype/Balance/sim_automation.py`, 30 seeds)

| Strategy | Promoted | Strikes A1/A2/A3 |
|---|---|---|
| humane (Standard, 60%, pays in crises), manual | 1/30 | 0.7 / 1.5 / 0.7 |
| humane, full automation | **0/30** | 0.7 / 2.0 / 0.3 (fired ~min 12) |
| humane at 100% density, full automation | 0/30 | 0.1 / 2.5 / 0.3 |
| cruel (GrowMax, 120%, cover-ups), attentive manual, 90 kg | 25/30 | 0.2 / 0.0 / 1.4 |
| same, slow human (looks every 10 s) | 8/30 | 0.1 / 0.9 / 1.6 |
| cruel, full automation | 27/30 | 0.2 / 0.0 / 1.1 |

What the check shows:

* Automation works like perfect attention. It does not raise throughput beyond what an attentive player gets.
* Belts plus dock never save the humane farm. Only the cruel levers (GrowMax, density, cover-ups) survive Act 3, and
  even then they still pick up about one strike in Act 3, so the ratchet bites.
* No change to the order targets was needed.
* The sim leaves out the utilisation levy and click latency. Both make the result stricter, not looser.

## API for UI / Marbles / tutorial

* `AutomationEvents` (static): `BeltPlaced(newTiles, rerouted)`, `AutoShipEnabled(Pen)`, `UnitAutoShipped(Pen, pig)`,
  `ItemShipped(product, units, moneyNow, toOrder)`, `ProductionChoiceChanged(plant, choice)`.
* `Pen`: `AutoShip` get/set (refused without a belt), `CanAutoShip(out reason)`, `AutoShipBlockedReason`,
  `HasOutputBelt`, `ReadyCount`, `AutoShipWeightKg`, events `AutoShipChanged`, `UnitAutoShipped`.
* `ProcessingPlant`: `Choice`, `Product` (get/set), `FollowOrders`, `IsRunning` (= `LineOn`), `AutoTarget`,
  `InputMeat` / `InputCapacity`, `QueueLength`, `Progress01`, `SecondsLeft`, `StoredBatches`, `StoredOf(type)`,
  `GetRecipeFor(type)`, `ChoiceLabel(choice)`, `Choices`, `HasInputBelt` / `HasOutputBelt`, event `Changed`.
* `ShippingDock`: `SellSurplus`, `ShipStock()`, `Held(type)`, `HeldTotal`, `Capacity`, `IsFull`, `HeldSummary()`,
  `StatusText`, `UnitsToOrders`, `UnitsSold`, `SpotEarnings`, `SpotPrice(type)`, events `Changed`, `Shipped`;
  static `All`, `TotalHeld(type)`.
* `Butcher`: `TryAcceptFromBelt`, `HasInputBelt`, `HasOutputBelt`.
* `ConveyorBelt`: `Cell`, `Direction`, `IsBlocked`, `Items`, `StatusText`. `ConveyorNetwork`: `Belts`, `Changed`,
  `HasOutput/HasInput(building)`, `GetOutputs/GetInputs`, `ItemCount`, `CountOnBelts(type)`, `UnitsOnBelts`.
* `BuildingSystem`: `IsBeltData`, `BeltData`, `IsPlacingBelts`, `TryPlaceBelt(cell, dir, free)`, event `BeltsPlaced`.
  Belts do **not** raise `BuildingPlaced` (no name plaque per tile).
* `OrderManager`: `EarliestOpenOrder`, `DeliverFrom(order, units, source)`, `HasOpenOrderFor`, `OpenDemand`,
  `SpotPricePerUnit`, `BasePricePerUnit`.
* `GameBootstrap`: `BeltData`, `DockData`, `StarterBelt`.
