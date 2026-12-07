# Riverborn

A calm river-and-timber game set in a fictional equatorial African river valley around 1900.
Paddle upriver, fell the great hardwoods, lash them into a raft and ride the current home.

Godot 4.7.2 · C# · Forward+ · by Bad Ideas Works. The playable browser prototype lives in
[LastVein](https://github.com/badsadcode/LastVein) (`games/riverborn`).

- [Design brief](docs/Riverborn.md) · [Plan](docs/PLAN.md) · [Decisions](docs/DECISIONS.md)

## Run
Needs the .NET 8 SDK and Godot 4.7.2 .NET. Double-click **Play Riverborn.bat** (or open the project in Godot,
Build, then F5). Add `-- --low` for the Low graphics preset.

**G1, the river:** paddle Kito's canoe from Bosambe upriver to the forest landing (the red cloth).

| Input | Action |
| --- | --- |
| `A` / `D`, left / right mouse | Stroke on that side; alternate in an easy rhythm (the pips fill), hold to sweep-turn |
| `S` / `Q` / `E` | Back stroke / pole off the bottom (shallows) / hold the bank to rest |
| Click, then mouse | Look around (Esc releases the mouse) · wheel zooms · `H` hides the help |

The inside of a bend is the fast way upstream; the outside is deep and fast against you.

## BadWORLD
Open `riverborn.badworld-game.json` in BadWORLD (or *Open game…*), click **Refresh from game**, edit, **Save**.
The game applies your changes the next time it starts.
