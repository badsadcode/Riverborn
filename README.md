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

**G2, the forest:** at the landing, `E` draws the canoe up and Kito goes ashore.

| Input | Action |
| --- | --- |
| `W A S D`, `Shift`, mouse | Walk, run, look |
| Hold and release the mouse (or `Space`) | Swing the axe: release at the top of the swing for a clean stroke. With the lever: heave |
| `Q` (or `1` / `2`) | Axe / lever |
| `F` | Take skids from the pile, lay them as rails, pick them up |
| `E` | Beside the canoe: back on the river |

**G3, home:** `B` by the bay builds the raft: drag logs side by side (`R` / wheel turns them), hold on a gold ring to
lash and release in the gold, `L` launches. On the raft: `A` / `D` or the mouse buttons swing the stern oar, `E` lets
go of the oar to walk the deck (`W A S D`), `Space` poles toward where you look, `Tab` lets the river hurry. Elder
Nkasa wants three hardwood beams, 5 m or longer; a short delivery is still welcome.

Felling works like the real thing: notch the side you want the tree to fall, then the back cut opposite. Trim the
crown, cut logs where you stand (the gold ring), and get them down the mud chute into the bay. Logs only roll
sideways; push near one end to swing one round. Ebony sinks.

## BadWORLD
Open `riverborn.badworld-game.json` in BadWORLD (or *Open game…*), click **Refresh from game**, edit, **Save**.
The game applies your changes the next time it starts.
