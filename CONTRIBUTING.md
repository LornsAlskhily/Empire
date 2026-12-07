# Contributing to Empire 2026

Thanks for your interest. Bug reports, ideas, balance feedback from real games and code are all welcome.

## Ways to help

- **Play it and report what you find.** Open an issue and include the map seed. The seed is written to the
  message log at the start of every game, and it reproduces the map, though not the fights.
- **Pick up an issue.** Issues labelled
  [`good first issue`](https://github.com/joealessi/Empire/labels/good%20first%20issue) are small and well
  defined. Issues labelled [`help wanted`](https://github.com/joealessi/Empire/labels/help%20wanted) are bigger.
  Comment on one before you start, so two people don't take the same one.
- **Suggest something.** For ideas and questions that aren't bugs, use
  [Discussions](https://github.com/joealessi/Empire/discussions). If you remember something from the original
  Empire that this version should keep, that's especially useful.

## Getting set up

You need Windows and the .NET 8 SDK; see the [README](README.md#build-and-run). Then read
[CLAUDE.md](CLAUDE.md). It's the architecture guide: where each rule lives, which file is the single source
of truth for costs, rates and upgrades, and which traps earlier changes fell into. Each section tells you
what to touch and what to leave alone.

The three layers in brief:

- **Rules**: `Models/` (`Game.cs` is the centre) and `Services/`. They have no WPF in them.
- **Drawing**: `Services/MapRenderer.cs` draws the whole map into one bitmap.
- **Interface**: `MainWindow.xaml(.cs)` and the other windows. They ask the rules what to do; they don't
  decide it.

## Before you open a pull request

1. `dotnet build` finishes with **0 errors**. The build already shows about 300 nullable warnings; please
   don't add new ones in the files you touch.
2. `Empire.exe --self-test <folder>` ends with **ALL CHECKS PASSED**. If you changed a rule that can be
   checked without playing, add a check to `Services/EngineSelfTest.cs`. Make sure the check fails when your
   change is undone: a check that passes either way proves nothing.
3. If you changed how something is drawn, run `Empire.exe --render-preview <folder>` and look at the pictures.
   For an interface change, attach a screenshot to the pull request.
4. If you changed balance (combat, upkeep, the economy or the AI), run `Empire.exe --playthrough <folder>`.
   Say in the pull request what changed in `playthrough.txt`.
5. If you changed a rule, update its section in `CLAUDE.md`.

## Style

- C#, in the style of the file you're in. Constants go in the class that owns the rule. Don't put a copy of a
  number at a call site.
- Comments say **why**, not what. If a number or a rule was chosen by measuring or playing, say so in the
  comment, so the next person doesn't undo it.
- Keep a pull request to one change. Small pull requests get reviewed faster.

## License

By contributing, you agree that your contribution is licensed under the
[GNU AGPL v3.0](LICENSE.txt), the same license as the rest of the project.
