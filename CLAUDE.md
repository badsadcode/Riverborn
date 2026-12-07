# Working on RIVERBORN (Godot)

Bad Ideas Works. Tom is the founder/designer; Sage (Claude) engineers; Noor (ChatGPT) co-designs.
Studio motto #001: *code shall remain understandable to whichever AI inherits this mess.*

## Fixed choices
* Godot **4.7.2 .NET** (`D:\GODOT472`), **C#** (.NET 8), **Forward+** with everything on in the High preset; a Low preset
  (`-- --low`) must stay smooth on office PCs. Third-person camera. Solo game.
* Design brief: `docs/Riverborn.md` (copied from the browser prototype, now the source of truth). Plan: `docs/PLAN.md`.
* The browser M1 (`badsadcode/LastVein`, `games/riverborn`) is the design prototype: port its sims, don't diverge silently.
* Hero **Kito** is a BadCharacters **chibi** GLB. Regenerate with `tools/make-kito.ts` (header says how).
* External repos are **sources, never modified**: LastVein (Riverborn sims), BadCharacters (Kito), Tom's Godot
  **River** (`D:\Sage\_refs\river`: water/terrain shaders, buoyancy).

## How to work
* Decide technical things yourself and log them in `docs/DECISIONS.md`. Ask Tom before artistic decisions (looks, palette, tone).
* Commit small, push often. No pull requests unless Tom asks.
* Headless tests: `dotnet run --project Tests/Core.Tests -c Release`.
* Check a build: `dotnet build Riverborn.csproj`, then
  `Godot_v4.7.2-stable_mono_win64_console.exe --path . -- --capture D:/Sage/Riverborn/captures/x.png` (add `--low`).
  Grep the output for `ERROR` / `SHADER ERROR`. Godot does not allow `return` in `fragment()`.

## BadWORLD (Tom's world editor, `D:\Sage\BadWORLD`)
* Guide: `D:\Sage\BadWORLD\docs\GAME_INTEGRATION.md`. Kit copies in `Game/BadWorld/Kit` and `Bridge`: never edit,
  rerun `D:\Sage\BadWORLD\integrations\godot\install.ps1 D:\Sage\Riverborn Game/BadWorld` to update.
* Riverborn's glue: `Game/BadWorld/RbBadWorld.cs`. Profile: `riverborn.badworld-game.json`. Tom's edits land in
  `data/world/<world>.overrides.json` + `CHANGES.md` (commit them; act on his notes).
* Switches (after `--`): `--badworld-export=<dir>`, `--badworldtest` (exit 1 on conflicts), `--nooverrides`.
* Every new generator follows the BadWORLD rules in `docs/PLAN.md`.

## Layout
* `Game/Core/` — pure C# (no Godot types), tested headlessly: `RiverCourse` (meanders, depth, flow, ground, water
  level `Stage`), `RiverField` (the baked grid), `CanoeSim`, `SurfaceWaves` (mirror of the shader's waves: change
  both together), `Timber`, `Logs`, `Landing`, `Raft` (lashing, RaftSim, Commission), `Vegetation` (where Tom's packs grow), `Noise`, `Quality`.
* `Game/World/` — `RiverWorld` (the one seamless world: field textures, streamed ground/water chunks, far mesh),
  `VegetationStreamer` (MultiMesh blocks), `RiverProps` (rocks, snags, landing, huts), `EnvironmentRig`.
* `Game/Shaders/` — `River.gdshader` (borrowed from River, see its header), `Terrain.gdshader`.
* `Game/Forest/` — `ForestPlay` (Kito ashore: felling, bucking, lever, skids), `ForestViews` (stand trees, logs, skids, boom).
* `Game/Raft/` — `RaftBuilder` (lashing in the bay), `RaftPlay` (the ride home, walkable deck, arrival).
* `Game/Canoe/` — `CanoeNode` (sim, waves, paddle choreography), `PaddlerIK` (Kito's arms on the paddle).
* `Game/Player/` — Kito's model. `Game/Debug/` — cameras. `Game/UI/` — HUD. `Game/Main.cs` — entry.
* `Assets/Characters/Kito/` — `Kito.glb` + recipe. `Assets/Vegetation/` — Tom's packs (Rainforest, Riverbank Vol. 02;
  the zips stay out of git).

## Checking a change
* `--capture path.png` (waits for the world), `--shot=aerial|landing|side|front`, `--autopaddle=secs` (paddles upriver,
  prints fps), `--ashore`, `--forestdemo` (fell, trim, buck, heave), `--loopdemo` (lash, launch, ride home at 5x, verdict), `--shot=over|ride`, `--novsync` (real frame rates), `--ikdebug`. G1 baseline on Tom's RTX 3080, 1600×900, High: 51–68 fps.
