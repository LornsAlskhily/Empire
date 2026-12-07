# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Build & Run

```powershell
dotnet build
dotnet run
```

Output: `bin\Debug\net8.0-windows\Empire.exe`. No external dependencies beyond the .NET 8.0 SDK. Can also be opened and run from Visual Studio 2022 (F5). There is no automated test suite — changes are verified by building and playing.

A clean build reports roughly 300 warnings, almost all nullable-reference (CS86xx); they are pre-existing, so judge a change by errors and by new warnings in the files touched. `README.md` is out of date on the target framework and the "in progress" list — trust this file and the code. All code is in the `EmpireGame` namespace (`EmpireGame.Services` for some services), not `Empire`.

## Architecture Overview

Empire Remastered is a turn-based strategy game built with C# / .NET 8.0 and WPF. The rules engine is intentionally deterministic and separated from the display layer. Three layers:

**UI Layer** (`MainWindow.xaml.cs` ~6000 lines, `CombatWindow.xaml.cs`, `StartGameForm.xaml.cs`, etc.) — Handles input, selection state, side-panel updates, and delegates all game rules to the model layer. `MainWindow` owns the game loop: it calls `game.NextTurn()` at end-of-turn, runs each AI player through `aiController.ExecuteAITurn(...)` followed by another `NextTurn()`, then triggers a re-render. The separation is not complete: resource placement at game start (including the `ResourceAbundance` factor) and the wiring of `Difficulty` into `game.AIIncomeMultiplier` are done in `MainWindow.xaml.cs`, and automatic orders are stepped from the UI through the async `Game.ProcessAutomaticOrder` so their movement can be animated.

**Game Logic Layer** (`Models/Game.cs` ~2200 lines, `Models/Map.cs`, `Models/Player.cs`) — All game rules live here, entirely decoupled from WPF. `Game.cs` is the central orchestrator: combat resolution, production, resource income, supply lines, sieges, automatic orders, and victory/elimination checks all run through `ProcessTurnMechanics()` once per full round.

**Rendering Layer** (`Services/MapRenderer.cs`) — Converts game state to a `WriteableBitmap`, redrawing the whole map on every call through `unsafe` pointers into the back buffer (hence `AllowUnsafeBlocks` in the csproj). Three pieces work together:

- **Terrain is drawn in code, not loaded.** `Services/TerrainTextures.cs` builds, once per tile size, an atlas of a few texture variants per `TerrainType` (plus dimmed copies for explored fog and a dark block for unexplored). `RenderTile` copies a tile's block row by row. Shorelines are composed on demand from each tile's 8-neighbour mask (`MapRenderer.BuildCoastMask`, computed once because terrain never changes after generation) and cached. Do not shade terrain per pixel at render time: the bitmap can be 9600 px square and a full render must stay in single-digit milliseconds.
- **Sprites are scaled once.** `Services/SpriteCache.cs` scales each PNG to its drawn size with proportions kept; `RenderSprite` blends from that cache. The source images are static and shared across renderers, because every zoom step creates a new `MapRenderer`.
- **The map canvas has three fixed children** (`MainWindow.EnsureMapLayers`): the bitmap `Image`, `_overlayLayer` (cleared and rebuilt each render: supply lines, mine markers) and `_effectsLayer` (never cleared by a render: flashes, reticle, trails, explosions). Add transient effects to `EffectsLayer`, never straight to `MapCanvas`.

- **Markers are drawn into the bitmap by the renderer**, with the blended, clipped primitives at the bottom of `MapRenderer.cs` (`BlendPixel`, `FillDisc`, `DrawRing`, `DrawLine`, `FillRectBlend`, `FillPolygon`). `DrawMineEmblem` draws mines (they have no sprite) and, for the viewer's own, a red "supply cut" marker. `RenderUnitMarkers` adds a role badge for units that borrow another unit's picture (Tanker, Transport, ASAT), a life bar when damaged, a rest marker for the viewer's own sleeping or sentry units, and stack pips. A tile shows its first non-satellite unit, with any satellite overhead reduced to a corner icon. The selected unit's multi-turn waypoint is the one marker that is an overlay (`MainWindow.RenderWaypointOverlay`), because it changes with selection rather than with the map.

- **Movement is shown by sliding, not by the model.** The model still moves a unit a whole tile at a time. `MainWindow.SlideUnitAsync` renders the map with that unit left out (`RenderMap`'s `hiddenUnit` argument) and moves a WPF copy of its picture (`MapRenderer.GetUnitImage`) across the effects layer; `EndSlide` hands it back to the bitmap. Both manual moves (`AnimateUnitMovement`) and automatic orders use it. Anything that moves a unit visibly should go through it rather than re-rendering per step.
- **AI movement is replayed, not drawn live.** An AI turn runs in one synchronous call with nothing rendered. `AIController` records every tile-to-tile move in `MovesThisTurn` through `RecordMove` (leaving storage, ordinary movement, advancing after combat, boarding and landing), and `MainWindow.ReplayAiMovesAsync` then shows the steps the player could see: each unit involved is placed at its start, hidden from the bitmap (`_hiddenUnits`), and slid along its steps in turn; Space or Escape skips. Any new AI code that changes a unit's position must call `RecordMove`, or that move will not be shown; the self-test checks the record has no gaps. The replay shows the map as the AI left it, so a unit destroyed during the turn is already gone when the replay starts; combat replays still follow after all AI turns.
- **`Services/MapEffects.cs`** plays self-removing effects on the effects layer: `Impact`, `Blast`, `CapturePulse`, `FloatingText`. `MainWindow.ShowStructureHit` uses them for attacks on bases, cities and mines. AI hits on a human player's structure and bombing-run strikes reach it through `Game.PendingCombatReplays`: a result with no `Defender` but a `DefendingStructure` is played on the map instead of in the combat window (`CombatResult.DamageDealt` carries the amount).

**Combat window** (`CombatWindow.xaml(.cs)`) replays a fight already resolved by `Game.CalculateCombat`: life as pips, each round's scores as two opposing bars, lunge and recoil animations. Its contract with callers is fixed and is spelled out in the class comment — in particular the constructor rewinds both units' `Life`, and the callers read `Life`, `AttackerWon`, `DefenderWon` and `AttackerRetreated` afterwards. Change the presentation freely; do not change what those hold when the window closes.

**Cargo: transports and carriers.** The rules are in `Game.cs` (`CanBoard`, `BoardTransport`, `GetUnloadTiles`, `UnloadFromTransport`, `LaunchFromCarrier`), so the player's interface and the AI use the same ones. A unit aboard is off the map at (-1,-1), stays in its owner's `Units`, and has `Unit.CarriedBy` set to its vessel. Boarding and landing each end the unit's move for the turn; a unit lands only on a free neighbouring tile it can stand on (no enemy unit, no structure that is not its owner's), so an assault from the sea takes a turn ashore first. Combat removes a sunk ship in several places; each calls `Game.PurgeLostCargo()` afterwards, which is what removes its passengers. Any new code path that destroys a unit must do the same. In the interface, a land unit boards by right-clicking its own adjacent transport, and a transport puts a passenger ashore by right-clicking adjacent land or through the cargo panel buttons.

The AI ferries through `AIController.HandleFerrying`: it numbers the land masses each turn (`Game.ComputeLandmasses`), treats troops on a land mass with no enemy base or city as idle, loads them, and lands them on a land mass that has one. It builds a transport, whatever its personality, when every enemy is across water — but only a Base with a shipyard can build ships, so an AI holding only its starting City cannot.

**`Empire.exe --self-test <folder>`** (`Services/EngineSelfTest.cs`) checks engine rules on small hand-built maps and writes `selftest.txt`; the exit code is 0 only if every check passes. The project has no test framework, so this is where a rule that can be checked without playing belongs. It currently covers cargo and one AI crossing scenario.

**Start placement** (`MainWindow.PlacePlayerStartingPositions`). Each player is placed near the largest unused land-mass centre only if that keeps a minimum distance from the players already placed; otherwise on the free land tile farthest from all of them (`FindFarthestLandPosition`). Land-mass centres alone are not safe: on a 50×50 map the generator cannot space them, and starts used to land side by side or on the same tile. `Empire.exe --measure-starts <folder>` generates 12 games for every map type, two sizes and three player counts and writes the closest pair of starting cities per case to `starts.txt`; run it after touching map generation or placement.

**Icons and the message log.** Messages and labels throughout the code are still written with a leading emoji (`"💥 Enemy mine destroyed!"`). They are converted at the point of display, not at the ~80 call sites:

- `Themes/Icons.xaml` holds the icon set as `Geometry` resources keyed `Icon.<Name>` (filled shapes on a 24×24 grid). `Services/Glyphs.cs` owns the one table that maps an emoji to an icon name; `Glyphs.TrySplit` strips the emoji and returns the icon. To add an icon, add the geometry and a line in that table.
- `MessageLog.AddMessage` splits each message into `Text` + `IconKey`, turns `=== Turn N begins ===` into a divider row, and exposes `Items` (an `ObservableCollection`) that the log view binds to once. Messages from `Game.ProductionMessages` go through `MainWindow.AddEngineMessage`, which lets the log infer the type (and so the colour) from the emoji, because the engine queue carries no type.
- In the info panels, code keeps assigning emoji-prefixed strings to `TextBlock`s; `MainWindow.QueueGlyphPass` (called from `SelectUnit`, `SelectStructure`, `SelectTile`) runs `Glyphs.ApplyToTree` afterwards to swap them for inline icons. Static XAML headers and buttons are converted once in the constructor. Elements inside control templates, and emoji in the middle of a string (build-menu costs), are not converted.
- List rows in the structure panel are elements built by `MakeUnitRow` / `FillProductionQueue`, not strings. The handlers read those lists by `SelectedIndex` only; keep it that way.

**Map navigation.** All zooming goes through `MainWindow.SetZoom`, which rebuilds the renderer for the new tile size and then restores the scroll position so the map point under the anchor (the pointer for the wheel, the viewport centre otherwise) stays put; it refuses to zoom while a unit is sliding or an AI replay is running, because elements on the effects layer are placed in pixels of the current tile size. The mouse wheel zooms (it no longer scrolls), the middle button drags the map, and so does the left button once the pointer has moved `DragThreshold` (6 px) with it held, and the arrow keys scroll three tiles. Because of that drag, a left click on the map acts when the button comes *up* without a drag (`MapScrollViewer_PreviewMouseUp` → `HandleMapLeftClick`); `MapCanvas` has no `MouseLeftButtonDown` handler, and giving it one again would make every drag start by selecting, moving or attacking. The minimap (`MapRenderer.RenderMinimap`, two pixels a tile, redrawn with every `RenderMap`) shows what the player knows of the map; `UpdateMinimapViewport` keeps its white box in step with the scroll position, and clicking or dragging on it re-centres the view. The map is still one bitmap of the whole map: at 150×150 tiles and 64 px that is about 350 MB, and drawing only the visible part remains undone.

**Hover strip and clickable log.** `MainWindow.UpdateTileHint` fills a strip at the bottom-left of the map with what is under the pointer (terrain, cost for the selected unit to enter, the defender's combat bonus, resource, owner, structure, units), limited to what the player can see; an enemy spy in disguise is named as the Army it appears to be. The terrain bonus shown is `Game.GetTerrainDefenseBonus`, the one combat uses; `Tile.GetDefenseBonus` returns percentages that no fight reads, so do not show it. `MessageLog` records the first `(x,y)` in a message as its `Location`, and clicking such a message in the log centres the map there.

**Keyboard shortcuts** (`MainWindow.HandleCommandKey`, table in `UnitCommandKeys`). A shortcut raises `Click` on the button it stands for, and only when that button is visible and enabled, so a key can never do what the mouse could not and each command keeps one implementation. Add a shortcut by adding a row to the table; the tooltip and the F1 list are built from it. Space (Next Unit) is taken in `Window_PreviewKeyDown`, ahead of the focused control, because a focused button would otherwise treat Space as a click on itself. Keys are ignored while focus is in a text box or combo box.

**Checking map drawing without playing:** `bin\Debug\net8.0-windows\Empire.exe --render-preview <folder>` (`Services/RenderPreview.cs`, dispatched from `App.OnStartup`) renders a hand-made sample map with every terrain, a coast, a bridge, all fog levels and a sample of units at 16, 32 and 64 px, writes PNGs plus `timing.txt` (20 full renders of a 100×100 map) a still of the combat window (`combat_window.png`), the icon sheet (`icons.png`) and two stills of the whole main window with a sample log and an info panel open (`window_structure.png`, `window_unit.png`; these start a real small game through `MainWindow`'s internal preview constructor). Stills show layout only, never animation. It exits without showing a window. Add new map features to that sample so they can be inspected the same way. The main window is opened from `App.OnStartup`, not `StartupUri`, so this switch can run without it.

**"Deterministic" means no hidden rules, not reproducible runs.** Every `Random` in the project (combat, AI, map setup) is unseeded and created at its point of use, so a game cannot be replayed from a seed. Verifying a combat or AI change means reasoning about the formula or playing several rounds, not comparing two runs.

**Save and load are not implemented** — the toolbar buttons show a "not yet implemented" dialog, and nothing in the model layer is serializable by design yet.

## Key Domain Models

**Unit hierarchy**: `Unit` (abstract) → `LandUnit` / `SeaUnit` / `AirUnit` / `Satellite` → concrete types (Army, Tank, Artillery, Sapper, Miner, Spy, Fighter, Bomber, Tanker, Destroyer, Submarine, Carrier, etc.). Each subclass defines movement costs, terrain restrictions, vision range, attack/defense stats, and fuel rules (air units crash at 0 fuel).

**Structure hierarchy**: `Structure` (abstract) → `Base` (has Shipyard, Barracks, Airport, MotorPool; 10 production pts/turn), `City` (no Shipyard; 8 pts/turn), and `Mine` (built by Miners on mineable resource tiles; no production queue). All structures have `Population` (populace) that grows per turn — Bases +1, Cities +2, Mines +0.5 — plus HP and healing.

**Map & Tile**: `Map` holds a `Tile[,]` grid and owns A\* pathfinding (`FindPath`). `Tile` stores terrain type, resource type, owning player, structure reference, and the list of units currently on it. Movement costs and defense bonuses are computed on `Tile`.

**Player**: Owns `List<Unit>`, `List<Structure>`, `RehomeTransitOrders`, fog-of-war (`Dictionary<TilePosition, VisibilityLevel>`), and resource totals. `Player.UpdateVision()` recalculates fog each turn using Bresenham line-of-sight (mountains block sight).

## Single Sources of Truth (edit these, not call sites)

- **Resources** — `Models/ResourceDefinition.cs` holds the registry of all resource types (Gold, Steel, Oil, Uranium): display name, mineability, mine HP, yield/turn, icon, color. Adding a resource starts here.
- **Unit build costs** — `UnitProductionOrder.Costs` (in `Models/UnitProductionOrder.cs`) is the canonical per-resource cost table read by both the player build menu and the AI. Populace consumed per unit is `UnitProductionOrder.PopulationCost` (Army/Spy 4, Miner 2, machines 0).
- **Civic upgrades** — `Services/CivicUpgrades.cs` (static class): populace-purchased structure upgrades (Industry, Fortify, Watchtower, Housing, Treasury, Military I/II, High Technology, Hydrogen Bomb, Market, Repair, Conscript).

## Core Game Systems

**Turn flow**: `Game.NextTurn()` advances the player index; when a full round completes, `ProcessTurnMechanics()` runs: remove destroyed mines → `UpdateSupplyLines()` → `UpdateSiegeStatus()` → per-player (sentry checks, resource income, air fuel burn, movement restore, automatic orders, sapper building, dead-unit cleanup, structure healing, production and populace growth) → rehome-transit orders → `CheckForEliminatedPlayers()`. AI players receive income scaled by `Game.AIIncomeMultiplier` (0.75–1.5 by difficulty, from `GameSettings.GetAIBonusMultiplier`); that is the only thing difficulty changes in the engine.

**Economy**: Income comes from owned structures and Mines built on resource tiles, but only if a supply line connects the mine to the owner's network. Sappers can disrupt supply lines (a disrupting sapper is immobilized). Connected mines transfer to the victor when their city/base is captured.

**Siege**: Occupying all 4 cardinal tiles around a city/base besieges it, cutting its resource flow (`UpdateSiegeStatus`).

**Combat**: Each round both sides roll 1–100 and add Attack × `Game.StatWeight` (5), minus the opponent's Defense × the same weight, plus the situational bonuses, which are not weighted: unit matchup, veteran status (+5), terrain defense, structure/garrison. An attack runs at most `Game.MaxRoundsPerAttack` (3) rounds, so a `CombatResult` can come back with both units alive and neither `AttackerWon` nor `DefenderWon` set; every caller must treat that as "the fight broke off", not as mutual destruction. Attacks on structures (`AttackStructure`) do not use the weight. The numbers that shape a fight come from one place, `Game.GetCombatTerms`; `CalculateCombat` rolls against them and `EstimateCombat` computes the exact odds from them (`EstimateStructureAttack` does the same for `AttackStructure`). Change a combat rule in `GetCombatTerms`, not in either caller, or the odds card shown on hover (`MainWindow.UpdateAttackOdds`) will stop matching the fights; the self-test compares the two. Artillery attacks are ranged with no counter-attack. All combat math is in `Game.cs` (`CalculateCombat`, `AttackStructure`) — touch nothing else when adjusting balance. Results are stored as `CombatResult` objects and replayed in `CombatWindow`. Structures suppress healing for 2 turns after being attacked (`ProcessStructureHealing`).

**AI**: Personalities (Balanced, Aggressive, Defensive, Buildup, Naval, Aerial) are loaded from `AIPersonalities.txt` in the app directory — the file is auto-created with defaults at first run (`AIPersonality.LoadPersonalities`). `Services/AIController.cs` drives AI turns; aggression scales with losses tracked in `GameStatistics`. Prefer editing the data file over hardcoding personality values.

**Production**: a structure adds its points each round (Base 10, City 8, more with Industry); when the total reaches the item's `TotalCost` the unit is created and what is left over carries to the next queued item (`Game.LeftoverProduction`). With nothing queued the leftover is dropped, and capture resets a structure's progress to zero.

**Piece rules** (all checked per unit type in `--self-test`; a new unit type fails the first movement check
until it is given a row there):
- *Who may attack whom* is `Game.CanAttack` (units) and `Game.CanAttackStructure`. The player's attack, the odds
  card, the AI's `ExecuteCombat` and a bomber's strike all ask it. Unarmed pieces (Attack 0: Transport, Tanker,
  Sapper, Miner, satellites) cannot attack; a submarine attacks ships only; only ships can attack a submerged
  submarine. Add a new restriction there, not at a call site.
- *Submarines*: `Game.Submerge` / `Game.Surface`, never the flag directly. `Submarine.AirLeft` starts at
  `MaxAir` (4 rounds); `Game.TickSubmarine` uses one each round spent under, surfaces the boat at zero, and
  refills it on a round begun on the surface or in a shipyard. Attacking surfaces it.
- *Hidden units*: `Game.IsHiddenFrom(unit, viewerId)` is true for an enemy submerged submarine the viewer has not
  detected (`IsSubmarineDetected`: any of the viewer's units or structures alongside, or a Destroyer within
  `SonarRange` 2). **Any code that looks for enemy units on a tile on a player's behalf must filter with it**:
  the renderer gets them through the `hiddenUnits` set built in `MainWindow.RenderMap`, and the hover strip,
  odds card, tile panel, sentry wake-up, AI replay and all eight AI enemy searches already do. Because anything
  alongside detects it, a unit can never step onto a tile whose submarine is still hidden from it.
- *Patrol boats* are coastal craft: on `TerrainType.Ocean` a tile costs `PatrolBoat.DeepWaterMoveCost` (1.5) and
  Toughness counts at `DeepWaterToughness` (0.6) in `Game.GetCombatTerms`.

**Routes, stacking and fuel**: a tile holds up to `Game.MaxUnitsPerTile` (3) of one player's units, satellites
not counted, for manual moves and for routes and patrols alike (`TileIsFullFor`). `Game.RouteHoldReason` says
why a routed unit has stopped with movement left; the unit panel shows it. Aircraft burn one fuel at the start
of each round in the air; the player is warned at 1 and told of a crash. A patrolling aircraft refuels by touch
and go at any of its owner's bases or cities on its route (no hangar space needed) and, when its fuel is down to
the flight home plus one round, leaves the route to refuel and then resumes (`AutomaticOrder.RefuelDetour`).

**Patrols**: a patrol's route is `Game.PatrolCircuit(start, waypoints)`: the start, then each waypoint once, up to
`Game.MaxPatrolWaypoints` (8). The engine goes round it and wraps from the last waypoint to the start. (It used
to be start, A, B, A, start with two waypoints at most, which looked like bouncing between the first two.) An
aircraft's start is its base, so it refuels once a lap. `Game.ProcessPatrolOrder(Unit)`, driven by
`unit.CurrentOrders`, is a legacy path nothing in the window sets.

**Bombing**: a Bomber's attack on a structure does not use the attack-versus-defence roll. It hits by the size of
the target (`Game.BombHitChance`: City 95%, Base 80%, Mine 70%) and a hit does `StructureDamage` (6 to 14, the
structure's defence bonus ignored); `AttackStructure` and `EstimateStructureAttack` both branch on `Bomber`, so
the bomb sight, a direct attack and the AI all follow it. Before take-off the window asks
`Game.BomberMissionFuel` and, for each chosen escort, `Game.EscortMissionFuel`, and warns of a suicide mission:
the bomber needs rounds-out plus rounds-back of the fuel actually in its tanks (checked against the engine in
`--self-test`); an escort is brought home when the bombs fall, so it needs the outward leg only. A tanker on
the mission refills the bomber and escorts every round (it used to do nothing but double the permitted range).
The **hydrogen bomb** is a civic upgrade (`CivicUpgrades.BuyHydrogenBomb`: High Technology, Industry at the
structure, 15 populace, 4 uranium) held as `Player.HydrogenBombs`, one at most. Armed in the mission panel, it
is spent at take-off (`AutomaticOrder.HydrogenBomb`; a cancelled run returns it) and at the target destroys every
enemy unit a bomb can reach on the tile and does `Game.HydrogenBombDamage` (100) without fail
(`Game.DropHydrogenBomb`). The AI neither buys nor uses it.

**Steel, oil and the market.** People are paid for in gold; machines mostly in steel and oil
(`UnitProductionOrder.Costs`: a tank 1 gold and 5 steel, a battleship 2 gold, 16 steel and 8 oil). Build *time*
is no longer read off the gold price: it is `UnitProductionOrder.Effort` (the old gold prices), so nothing builds
faster for being cheaper in gold. Add a unit to both tables. Fortify, Watchtower and Repair take steel as well as
populace, and so their `Buy` methods take the owning `Player`; repairing a unit in a hangar or shipyard takes 1
steel per point of life (`MainWindow.PaySteelForRepair`). The **Market** civic upgrade (`Player.HasMarket`,
`Services/Market.cs`, `MarketWindow`) trades steel, oil and uranium for gold, by hand or through
`Player.MarketCeiling`: whatever a player holds over a ceiling is sold at the start of their turn, after income
and before upkeep (`Market.AutoSell` in `ProcessTurnMechanics`). A price follows scarcity, `Market.SellPrice`:
what all players hold plus the market's own stock (`Game.MarketPool`), per player still in the game, against
`NormalSupply`; between a tenth of and twice `BaseValue`. Selling moves goods to the pool and so does not move
the price; using a resource up does. Buying costs `BuySpread` (2) times the sale price and only what the pool
holds can be bought. `Market.Settle` sells a tenth of the pool on each round. **That last rule was needed:**
without it, played out, the pool reached three to four thousand of each by round 400 and both prices sat on the
floor. The AI buys a market early, sets ceilings of 60 (`Market.AiCeiling`) and buys steel or oil it is short of
(`Market.AiBuyShortfalls`). ENN runs a Market Watch when a price has moved a fifth, at most every 5 turns
(`Game.GatherNews`, `NewsDesk.MarketWatch`).

**Upkeep and homes** (`Services/Upkeep.cs`, the one place for the rates and rules; the engine, the window, the
help screen and the AI read it). Every unit has a home, `Unit.HomeStructureId`: the city or base that built it
(starting units: the starting city; a conscript: where it was raised; a miner built at a mine: none). This is
not `AirUnit.HomeBaseId`, which only says which hangar an aircraft is parked in. A city keeps 3 army-type units
(Army, Spy, Sapper, Miner) and 1 machine for nothing, a base 2 army-type units, a mine none, a structure under
full siege none; the dearest machine takes the machine place. Everything else pays each turn, straight after
income (`Upkeep.Charge` in `ProcessTurnMechanics`): army-type 0.2 gold, a machine 0.4 gold, a heavy one (Bomber,
Carrier, Battleship, Submarine, satellites) 0.8; a machine also burns 0.25 oil (heavy 0.5) **only if it takes oil
to build**, so tanks, guns and patrol boats burn none and a player with no oil well can still move them.
Fractions are kept as `Player.UpkeepCredit`. A home is looked up among its owner's *current* structures, so a
captured or destroyed home simply stops supporting; nothing is cleared at the capture sites. When the bill
cannot be met the cheapest units are paid first; the rest are `UnpaidGold` / `UnpaidOil` for the turn: no gold
costs 1 life (never the last) and no repairs, no oil means 0 movement (an aircraft in the air loses a life
instead), and `Player.InDeficit` stops all production. The player is warned one turn ahead. To cut the bill:
`Game.SetHome` (on or beside a city or base; the Rehome convoy also sets it) or `Game.DisbandUnit`. The AI
does both on paper at the start of its turn (`Upkeep.AiBalanceBooks`) and will not build what it cannot keep
(`Upkeep.AiCanSustain`): it keeps `AiSavingShare` (30%) of its income back from upkeep, and builds past that
only out of a war chest of `AiReserveTurns` (20) turns of the shortfall. **These numbers were set by playing whole
games (`--playthrough`), and belong together with the city and base wall defence (`City.WallDefense` 50,
`Base.WallDefense` 35; they were 75 and 50).** At the first rates (0.5 / 1 / 2) with the AI building up to its
whole income, every player's gold sat at zero from about round 70 and no city fell in 400 rounds; lower rates
alone raised armies but changed neither. Change one of the three and replay before trusting it. A save from before homes existed gets them on load (`AssignMissingHomes`).

**Enterprise News Network** (`Services/NewsDesk.cs`). The engine records facts with `Game.Report(NewsEvent)`:
a fight that cost a unit (end of `CalculateCombat`; the combat window sets `Retracted` when the player breaks
the fight off), a hydrogen bomb, an aircraft out of fuel. Changes of state are found by `Game.GatherNews`,
which compares cities and bases, sieges, eliminations and the human's deficit with last time; structures are
captured in half a dozen places and none of them needs a line. `NewsDesk.Compose` drains the queue, drops what
the human may not know (other powers' battles; captures, eliminations and hydrogen bombs are world news),
merges a turn's fights between the same two into one headline, and brings a commentator on after about half
the headlines (always after a hydrogen bomb, never more than `MostComments`, 2, in one turn's news). The four
commentators are in `Services/NewsCommentators.cs`, each with a voice described at the top of that file and
lines keyed by `Topic`: Biff Upton (environment), Carly Feeble (humanity), Albert Sagen and Mindy Curie
(science, a double act) and Gen. George Pattoff, Ret. (fighting). Add a line under the topic it answers; a
commentator has lines only for topics they would speak on. When `QuietGap` (3) turns pass with nothing on the
ticker (`Game.LastNewsTurn`), one item of fluff runs and the count starts again: `NewsDesk.QuietItems` (36) or
a commentator's quiet-turn line, with no item repeated inside 24. A new game opens with `NewsDesk.Welcome` ("Welcome Emperor <name>, ..."), put on the ticker by
`MainWindow.Announce` once the window is laid out; a loaded game does not get it.
`MainWindow.ShowNews` logs each headline and plays it on `NewsBar`, which is shown
only while there is one to read. Each headline crawls in from the right, across and out at the left at
`NewsPixelsPerSecond` (100; 150 was too fast to read). The crawl is wanted: a headline that stood still was
tried and lost the look of a news ticker. The text is moved by a render transform over a `BitmapCache`, never by
`Canvas.Left`: moving the element re-laid the text out every frame and snapped the glyphs to whole pixels, which
made the crawl judder. `Game.News` is a field, not saved.

**Terrain rules**: a unit's own `CanMoveOn` is enforced in exactly two places, `Tile.CanUnitEnter` and
`Tile.GetMovementCost` (which returns `double.MaxValue`), through `Tile.LandUnitMayStand`. That is what keeps
Tanks, Artillery and Anti-Aircraft off mountains; foot units cross them for 3. A tile with a structure waives the
rule (there is a road in). Until a whole-game playthrough showed tanks on mountains, `CanMoveOn` was declared on
every unit and asked by nothing, and the self-test that seemed to cover it only called `CanMoveOn` itself. Path
finding, routes, the AI's steps and placement beside a structure all go through those two methods; anything new
that moves or places a unit must too. A routed unit whose saved path crosses ground it may not enter drops the
path and plans again. Attacking is priced separately, by `Tile.GetAttackCost`: a tank may attack an enemy on a
mountain for the 3 the ground costs, and stays where it was after a win. Use it, not `GetMovementCost`, for the
cost of an attack, or vehicles can no longer touch anything on a mountain.

**Attacking a structure** is one strike (`Game.StrikeStructure`): a roll to hit, then a roll for damage. For a
Bomber the chance is by the target's size (`BombHitChance`). For everything else the chance is
`Game.StructureHitChance` (0.30 + 0.07 x Power - 0.004 x the structure's defence at its present life, between
10% and 95%: a Tank on a full city 45%, Artillery 66%, a Battleship 80%, an Army 17%) and the damage,
for every unit and for bombs too, is `Game.StructureDamage` (0.6 to 1.4 times Power: a Tank 3 to 7, Artillery 5 to
11, a Battleship or a Bomber 6 to 14). This replaced a roll-off of d100 + Power against
d100 + defence, under which a tank hit a city about 15 times in 100 and then for 1 of its 60 life: a player
watching it had no reason to care. `EstimateStructureAttack` quotes the same rule. The owner of a city or base,
if human, is told as it passes half, a quarter and nothing (`WarnIfFailing`). Bombs once had a scale of their own
(1 to 7); there is one scale now, so a change to it changes every attacker.

**Aircraft paths**: `Map.FindPath` returns `Map.StraightLine` for an `AirUnit` with no search, because no tile
costs an aircraft more than 1 or refuses it. If aircraft are ever given something to avoid, that shortcut has to
go back to the search.

**Experience**: a unit that destroys an armed enemy and survives gains `Game.ExperienceFor` (1 to 3: one more
than the difference in Power + Toughness; 0 for an unarmed loser), attacker or defender alike. A fight both
survive, and any hit on a structure, earns nothing. At `Unit.VeteranAt` (3) it is a veteran (+5 on its combat
roll, as before); at `Unit.EliteAt` (6) it is elite and `Attack` and `Defense` are each raised by 1, once.
`Game.AwardExperience` is the only place that promotes. The combat window precomputes a fight, so a fight the
player breaks off calls `CombatResult.UndoPromotions`, which must undo anything a promotion changes.

**Supply lines**: a mine pays only while `IsConnected` (a land route to one of its owner's bases or cities, with
no enemy sapper *disrupting* on it; an enemy unit merely standing on the route does not cut it) and while the
structure at the far end is not under full siege. `Game.SupplyLinesThrough(tile, viewer)` lists the lines
crossing a tile that a player knows about (their own, and those of enemy mines they can see) with destination,
cause of a cut and whether it is delivering; the tile panel and the hover strip show it.

**Civic upgrades** (`Services/CivicUpgrades.cs`, the one place for costs and effects; the window, the help
screen and the AI all read it). Each is bought with a structure's populace and may not take it below 1. Balance
points that were set deliberately: Housing costs 15 so that +0.5 a round pays for itself in 30 rounds; Repair
restores `RepairAmount` (20), not everything, and is refused while the structure is under attack (`CanRepair`,
the same rule natural healing follows). The AI (`HandleCivicUpgrades`) buys one upgrade per structure per turn
from a per-playstyle list and saves for a one-time upgrade before conscripting. The effects and the AI's
purchases are checked in `--self-test`. What each upgrade does is written once, as `CivicUpgrades.Effect...`,
from the same constants the `Buy...` methods apply, and shown on its button: name and price, the effect, and
when it cannot be bought the reason in orange (`MainWindow.RefreshCivicUpgrades`, `MakeUpgradeContent`). A new
upgrade needs an `Effect` string and a row there. The buttons fill their row because the theme's button
template binds its content alignment (`HorizontalContentAlignment`) instead of centring unconditionally.

**Next Unit and planned routes**: `Game.UnitsToVisit(player)` is the one list the Next Unit button, its count
and Space step through. A unit with an automatic order (`Game.HasPlannedRoute`: waypoint, patrol, return to
base, bombing run) is left out while any other unit is still waiting for an order, and offered once none is.
End Turn's "units still have movement" warning does not count routed units. The unit panel shows the route with
a Cancel route button (X), which calls `CancelAutomaticOrders`; a bombing run keeps its own cancel because that
also returns the escorts.

**Bombing mission targeting** (`Services/BombSight.cs`, state in `MainWindow.RefreshBombSight`): while
`isSelectingBomberTarget` is set, one canvas on the effects layer shows the reach (everything outside dimmed, a
dashed edge), a sight that follows the pointer tile by tile, the flight out and home, a marker on the chosen
target, and a card built by `DescribeBombTarget` from `EstimateStructureAttack` / `EstimateCombat` - the same
estimates the strike uses, limited to what the player can see. `BombSight` only draws and takes no mouse input;
anything that changes what it should show (hover, click, tanker checkbox, zoom) calls `RefreshBombSight`.
Enter or a double-click launches, Esc cancels. `--render-preview` writes `window_bombsight.png`.

**Map seed**: `GameSettings.Seed` feeds the one `Random` that `GenerateMap` hands to every generator and to
start placement, so the same seed with the same map type, size and opponent count gives the same map. 0 means
random; `InitializeGame` replaces it with the seed it chose and logs it. Anything added to map generation must
draw from that `rand`, in a fixed order, or seeds stop reproducing. Combat and the AI use their own generators
on purpose: a seed fixes the map, not the game.

**Save and load** (`Services/SaveGame.cs`, Save/Load buttons in the top bar, files in Documents\Empire Saves as
`*.empire.json`, `"format": 1`). Every unit and structure is written once in a flat list and referred to by its
position in it. Two rules for keeping it correct:
- A public get/set property of a plain type (int, double, bool, string, enum, `TilePosition`) on a unit,
  structure, player, tile-less model object or the settings is saved by reflection with no code change.
- A new **link or collection** (a list of units, a dictionary, a reference to another object) is not. Add it to
  both the `Write…` and `Read…` halves, and to `CollectEverything` if it can hold a unit or structure that is in
  no other list.
The `Save and load` section of `--self-test` dumps every public property reachable from a game by reflection
(`GraphDump`, which knows nothing about the file layout) before saving and after loading, so a forgotten link
fails there. The turn-resolution queues (`ProductionMessages`, `PendingCombatReplays`, `PendingASATKills`,
`CompletedBases`, `CompletedBridges`) are not saved; the buttons refuse unless it is the player's turn and
nothing is animating. Private state other than the id counters (`Game.IdCounters`) is not saved either, and the
AI controller is rebuilt on load, so it must keep nothing between turns that the game does not hold.
`MainWindow.InstallLoadedGame` is the counterpart of `InitializeGame` for a loaded game. The Start Game form has a
Load Saved Game button too: it sets `StartGameForm.LoadedGame` and closes as accepted, and `MainWindow.StartFrom`
(used at start-up and by New Game) installs it instead of generating a map.

**Start-up screens.** `App.OnStartup` shows `SplashWindow` (about 2.6 s, a click or key skips it) once, at launch
only: not for New Game and not for the developer switches, which return before it. The splash is the first
window WPF sees, so the app runs with `ShutdownMode.OnExplicitShutdown` only while the splash is up, then puts the
normal mode back and clears `Application.MainWindow` (which WPF had set to the splash). Without the explicit mode
the app ends when the splash closes; holding it any longer risks a process left running with no window. The splash and the Start Game form are drawn over `TitleBoard.Picture`: a made-up 48x30 stretch of map with
cities and units, built as a throwaway `Game` and drawn by the real `MapRenderer`, once a run. It does not borrow
the map generator, which lives in `MainWindow`: a second `MainWindow` would confuse `App.OnStartup`'s check of
`Windows`. If the board cannot be drawn, `Picture` is null and both screens fall back to a plain background. The
Start form is 1180x760, cut down to the screen's work area, with the settings on a card in two columns. Its fields
are spaced by `Margin`, not a style (a style on a `TextBox` or `ComboBox` replaces the theme's dark one), and its
labels take a keyed style, not an implicit `TextBlock` one (which would also reach the opponent lists and undo
the grey of a personality already taken). The opponent rows are hidden whole, label and list.

**Start form choices** (`Services/StartChoices.cs`): the Start Game dialog opens the way it was left. Starting a
game writes every choice on it (name, map, opponents and who is in which place, difficulty, resources, starting
stock, zoom, animation speed) to `start-choices.json` in the save folder, and the form's default constructor
reads it back. The map seed is not kept, on purpose: remembered, every new game would be the same map. Reading
never throws; anything missing, damaged or no longer offered leaves the control's own default. A new control on
the form needs a line in `StartChoices`, `Show` and `CurrentChoices`. Code that must not read or write the
player's file (the previews, the self-test) uses `new StartGameForm(choices, rememberTo: null)`.

**Playthrough** (`Services/Playthrough.cs`): `Empire.exe --playthrough <folder>` plays whole games without the
window, the human seat included (by the AI's decision code, plus the hydrogen bomb), and audits the entire game
state after every player's turn: units, tiles, structures, storage, fuel, orders, stockpiles and message text.
It writes `playthrough.txt` (each anomaly once, with its first round and count) and a file per game. The last
two games repeat the first two with `Upkeep.Suspended`, to tell what upkeep changes. It runs the rules, not the
window: the move, attack and capture code in `MainWindow` is not exercised. Fights are not seeded, so two runs
differ. An anomaly is a question; check the code before treating it as a defect. Known and meant: an unrevealed
spy shares tiles with enemy units and stands in enemy cities; a city or base at 0 life stays its owner's until a
unit walks in and takes it. A mine at 0 life is different: it is destroyed, and is removed at once wherever that
happens (`Game.RemoveDestroyedMines`, called by the window, the AI's attack and the bombing run), not left for
the end of the round.

**Sapper building**: Sappers construct Bases and Bridges over multiple turns via `Game.ProcessSapperBuilding()` — check here when changing construction rules. Starting either build puts the sapper on sentry (`Sapper.StartBuildingBase` / `StartBuildingBridge`), so Next Unit passes it by and it wakes if an enemy comes into view; waking does not stop the build, and `ResetBuild` (Cancel Build) wakes it. Because Next Unit no longer reaches it, a click on the map must be able to select a building sapper — do not filter it out of the click selection again.

**Movement orders**: Right-click sets a multi-turn waypoint; `Orders` (waypoints, targets) attach to `Unit`, while `AutomaticOrder` (in `Services/`) represents queued background movement (Patrol, Return-to-Base) dispatched by the engine each turn.

**Satellites**: `OrbitingSatellite` follows predefined orbital paths; `GeosynchronousSatellite` holds a fixed position; `ASATSatellite` is anti-satellite. Satellite vision is global (no fog-of-war for owning player).

## Important Patterns

- Adding a unit sprite takes three steps, and missing any one fails silently (the unit just draws without a sprite; load results go to `Debug.WriteLine` only):
  1. Put the PNG in `Resources/Empire_Icons/Units/`, and a veteran variant of the same name in `Resources/Empire_Icons/Veteran/`.
  2. Add a `<Content ... CopyToOutputDirectory>` entry for each file in `Empire.csproj` — every icon is listed individually and sprites are read from the output folder at run time, not from embedded resources.
  3. Map the class name to the file name in `MapRenderer.IconFileNameMap`. The map is not one-to-one: `Carrier` → `AircraftCarrier.png`, and `Tanker` and `Transport` borrow the Fighter and PatrolBoat icons. Satellites bypass the map and are loaded by fixed file name.
  Sprites are drawn with their proportions kept inside the tile, so a wide image (a ship) appears shorter than a square one; that is intended, not a scaling fault.
- `Services/AIController.cs.bak` is a tracked stale copy that is not compiled. Edit `AIController.cs`; do not update the `.bak`.
- Fog of war hides resources from the player — when verifying resource/economy behavior at runtime, check the message log rather than the map.
