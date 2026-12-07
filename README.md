# Empire 2026

![Empire 2026 splash screen](docs/screenshots/splash.png)

A modern reimagining of Walter Bright's 1970s strategy classic *Empire*, written in C# and WPF. You start with
one city on a large, unexplored map and build armies, navies and air forces to take the world from up to seven
AI rivals. The pace is slow and thoughtful, every unit matters, and the rules are on show: odds are shown
before you attack, and every outcome can be explained.

**Contributors are welcome.** See [CONTRIBUTING.md](CONTRIBUTING.md) and the issues labelled
[`good first issue`](https://github.com/joealessi/Empire/labels/good%20first%20issue) and
[`help wanted`](https://github.com/joealessi/Empire/labels/help%20wanted).

## Screenshots

| | |
|---|---|
| ![New game setup](docs/screenshots/new-game.png) | ![Combat](docs/screenshots/combat.png) |
| ![Planning a bombing mission](docs/screenshots/bombing-mission.png) | |

## What's in it

- **Land, sea, air and space**: armies, tanks, artillery, anti-aircraft, spies, sappers and miners; destroyers,
  submarines (which dive, run out of air and hide from all but sonar), battleships, carriers, transports and
  patrol boats; fighters, bombers and tankers on fuel; and orbiting, geosynchronous and anti-satellite
  satellites.
- **Fog of war** with line of sight, where mountains block the view, and spies that look like an ordinary army
  to the enemy.
- **An economy**: gold, steel, oil and uranium from mines that pay only while a supply line reaches them.
  Upkeep for every unit beyond what its home city or base supports. A market priced by scarcity.
- **Sieges, civic upgrades and the hydrogen bomb**: surround a city to cut its income, spend a city's people on
  Industry, Fortify, Housing, a Market and more.
- **Bombing missions** with fighter escorts and tankers, a bomb sight that quotes the odds, and a warning before
  a mission the bomber cannot return from.
- **Veterans and elites**: units that win fights gain experience and get better.
- **AI opponents** with six personalities (Balanced, Aggressive, Defensive, Buildup, Naval, Aerial) and four
  difficulty levels.
- **ENN, the Enterprise News Network**: a news ticker that reports the war, with commentators who have
  opinions about it.
- Seeded map generation (five map types), save and load, and click-and-drag map panning with a minimap.

## Requirements

- Windows: the game uses WPF.
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

## Build and run

```powershell
git clone https://github.com/joealessi/Empire.git
cd Empire
dotnet run
```

Or open `Empire.sln` in Visual Studio 2022 and press F5. A clean build shows about 300 nullable-reference
warnings; they were there before you, and only errors and new warnings matter.

## Developer tools

The game has no test framework. Instead, `Empire.exe` has switches that run without opening the game. Each
one writes its output to the folder you give it:

| Switch | What it does |
|---|---|
| `--self-test <folder>` | Checks hundreds of engine rules on small hand-built maps. Exits with 0 only if every check passes. |
| `--render-preview <folder>` | Saves still pictures of the map, the windows and the icons, so you can check drawing changes without playing. |
| `--playthrough <folder>` | Plays seven whole games with no window and audits the game state after every turn. |
| `--measure-starts <folder>` | Measures how far apart players start across many generated maps. |

```powershell
dotnet build
.\bin\Debug\net8.0-windows\Empire.exe --self-test "$env:TEMP\empire-selftest"
```

[CLAUDE.md](CLAUDE.md) is the architecture guide. It explains where each rule lives and why it is built the
way it is. Read the section on the code you are changing before you change it.

## License

[GNU Affero General Public License v3.0](LICENSE.txt). You may use, change and share the game, provided that
anything you distribute or offer over a network is released under the same license.
