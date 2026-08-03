# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Build & Run

```powershell
dotnet build
dotnet run
```

Output: `bin\Debug\net8.0-windows\Empire.exe`. No external dependencies beyond the .NET 8.0 SDK. Can also be opened and run from Visual Studio 2022 (F5). There is no automated test suite — changes are verified by building and playing.

## Architecture Overview

Empire Remastered is a turn-based strategy game built with C# / .NET 8.0 and WPF. The rules engine is intentionally deterministic and separated from the display layer. Three layers:

**UI Layer** (`MainWindow.xaml.cs` ~6000 lines, `CombatWindow.xaml.cs`, `StartGameForm.xaml.cs`, etc.) — Handles input, selection state, side-panel updates, and delegates all game rules to the model layer. `MainWindow` owns the game loop: it calls `game.NextTurn()` at end-of-turn, then triggers a re-render.

**Game Logic Layer** (`Models/Game.cs` ~2200 lines, `Models/Map.cs`, `Models/Player.cs`) — All game rules live here, entirely decoupled from WPF. `Game.cs` is the central orchestrator: combat resolution, production, resource income, supply lines, sieges, automatic orders, and victory/elimination checks all run through `ProcessTurnMechanics()` once per full round.

**Rendering Layer** (`Services/MapRenderer.cs`) — Converts game state to a `WriteableBitmap` using PNG sprites from `Resources/Empire_Icons/`. Writes directly to an `Image` control in `MainWindow`.

## Key Domain Models

**Unit hierarchy**: `Unit` (abstract) → `LandUnit` / `SeaUnit` / `AirUnit` / `Satellite` → concrete types (Army, Tank, Artillery, Sapper, Miner, Spy, Fighter, Bomber, Tanker, Destroyer, Submarine, Carrier, etc.). Each subclass defines movement costs, terrain restrictions, vision range, attack/defense stats, and fuel rules (air units crash at 0 fuel).

**Structure hierarchy**: `Structure` (abstract) → `Base` (has Shipyard, Barracks, Airport, MotorPool; 10 production pts/turn), `City` (no Shipyard; 8 pts/turn), and `Mine` (built by Miners on mineable resource tiles; no production queue). All structures have `Population` (populace) that grows per turn — Bases +1, Cities +2, Mines +0.5 — plus HP and healing.

**Map & Tile**: `Map` holds a `Tile[,]` grid and owns A\* pathfinding (`FindPath`). `Tile` stores terrain type, resource type, owning player, structure reference, and the list of units currently on it. Movement costs and defense bonuses are computed on `Tile`.

**Player**: Owns `List<Unit>`, `List<Structure>`, `RehomeTransitOrders`, fog-of-war (`Dictionary<TilePosition, VisibilityLevel>`), and resource totals. `Player.UpdateVision()` recalculates fog each turn using Bresenham line-of-sight (mountains block sight).

## Single Sources of Truth (edit these, not call sites)

- **Resources** — `Models/ResourceDefinition.cs` holds the registry of all resource types (Gold, Steel, Oil, Uranium): display name, mineability, mine HP, yield/turn, icon, color. Adding a resource starts here.
- **Unit build costs** — `UnitProductionOrder.Costs` (in `Models/UnitProductionOrder.cs`) is the canonical per-resource cost table read by both the player build menu and the AI. Populace consumed per unit is `UnitProductionOrder.PopulationCost` (Army/Spy 4, Miner 2, machines 0).
- **Civic upgrades** — `Services/CivicUpgrades.cs` (static class): populace-purchased structure upgrades (Industry, Fortify, Watchtower, Housing, Treasury, Military I/II, High Technology, Repair, Conscript).

## Core Game Systems

**Turn flow**: `Game.NextTurn()` advances the player index; when a full round completes, `ProcessTurnMechanics()` runs: remove destroyed mines → `UpdateSupplyLines()` → `UpdateSiegeStatus()` → per-player (sentry checks, resource income, air fuel burn, movement restore, automatic orders, sapper building, dead-unit cleanup, structure healing, production and populace growth) → rehome-transit orders → `CheckForEliminatedPlayers()`.

**Economy**: Income comes from owned structures and Mines built on resource tiles, but only if a supply line connects the mine to the owner's network. Sappers can disrupt supply lines (a disrupting sapper is immobilized). Connected mines transfer to the victor when their city/base is captured.

**Siege**: Occupying all 4 cardinal tiles around a city/base besieges it, cutting its resource flow (`UpdateSiegeStatus`).

**Combat**: Percentage-based rolls (1–100) modified by unit matchup bonuses, veteran status (+5 attack), terrain defense, structure/garrison bonuses. Artillery attacks are ranged with no counter-attack. All combat math is in `Game.cs` (`CalculateCombat`, `AttackStructure`) — touch nothing else when adjusting balance. Results are stored as `CombatResult` objects and replayed in `CombatWindow`. Structures suppress healing for 2 turns after being attacked (`ProcessStructureHealing`).

**AI**: Personalities (Balanced, Aggressive, Defensive, Buildup, Naval, Aerial) are loaded from `AIPersonalities.txt` in the app directory — the file is auto-created with defaults at first run (`AIPersonality.LoadPersonalities`). `Services/AIController.cs` drives AI turns; aggression scales with losses tracked in `GameStatistics`. Prefer editing the data file over hardcoding personality values.

**Sapper building**: Sappers construct Bases and Bridges over multiple turns via `Game.ProcessSapperBuilding()` — check here when changing construction rules.

**Movement orders**: Right-click sets a multi-turn waypoint; `Orders` (waypoints, targets) attach to `Unit`, while `AutomaticOrder` (in `Services/`) represents queued background movement (Patrol, Return-to-Base) dispatched by the engine each turn.

**Satellites**: `OrbitingSatellite` follows predefined orbital paths; `GeosynchronousSatellite` holds a fixed position; `ASATSatellite` is anti-satellite. Satellite vision is global (no fog-of-war for owning player).

## Important Patterns

- `MapRenderer` loads PNG sprites by unit class name convention — new unit types need a matching file in `Resources/Empire_Icons/`.
- Fog of war hides resources from the player — when verifying resource/economy behavior at runtime, check the message log rather than the map.
