# Riverborn (Godot) — remake plan

*Bad Ideas Works · Design: Tom · Engineering: Sage · Status: kickoff, 2026-12-07*

The browser M1 in `badsadcode/LastVein/games/riverborn` stays the **design prototype**: ideas get
proved there or here, and this project is the **release version**. Design brief: `Riverborn.md` in
that repo (to be copied into `docs/` here and kept as the source of truth from now on).

## Fixed choices

- **Godot 4.7.2 .NET, C#, Forward+** (`D:\GODOT472`). .NET 8 target like River and Blackwater.
- "All bells and whistles": SDFGI or VoxelGI, volumetric fog, SSR + SSAO + SSIL, TAA/FSR2,
  glow, physical sky and a day cycle, with a **Low preset** that switches them off (office PCs, and
  the mobile wish later).
- **Hero: Kito, a BadCharacters GLB** for now (orange shirt, red shorts, dark curls, big grin),
  generated with its CLI and kept as a `.badchar.json` recipe in `Assets/Characters/` so it can be
  regenerated. BadCharacters already has the clips we need: sweep oar, poling, axe, saw, swim,
  carry, walk/run/idle, sitting. External repos are **sources, never modified** (Blackwater's rule).

## Where the code comes from

| Piece | Source | How |
|---|---|---|
| River course (Kinoshita meanders, cross-section, eddies, sandbars) | Riverborn `river/course.ts` | Port to pure C# `Game/Core/` |
| Canoe sim (two-point drag, stroke rhythm, poling, holding the bank) | Riverborn `sim/canoe.ts` | Port; keep the existing tests as C# tests |
| Felling, logs, raft, commission | Riverborn `sim/timber.ts`, `logs.ts`, `raft.ts`, `commission.ts` | Port; logs may move to Jolt rigid bodies if custom rolling feels wrong |
| Water shader, terrain shader, flow textures, buoyancy points, mist, foliage wind | Tom's Godot **River** (`_refs/river`) | Borrow and adapt (it's already 4.7.2 / C# / Forward+) |
| Jungle | Tom's rainforest pack (`vegetation.glb`) | Import the original models, MultiMesh + LOD/impostors |
| Audio | Riverborn `audio.ts` (all synthesized) | Port the ideas; real samples where they beat synthesis |

The pure C# core (no Godot types) runs headless tests: `dotnet run --project Tests/Core.Tests`.

## BadWORLD rules (every generator)

Tom polishes the world in BadWORLD (`D:\Sage\BadWORLD`); his changes come back as overrides the game applies at
load. So, from G1 on:

- **Stable ids** from the generator's inputs: `riverborn:tree/<reach>/<cell>`, `riverborn:landing/<name>`...
- **A seed per object** (`TestBank.Rand(index, channel)`), never one random sequence shared by a group.
- **One placement function** used by both the game and the export.
- **Pure height and water functions** (the river course gives both), and the course as a `river` spline.
- **Gameplay state stays out of the world**: felled trees, logs and the raft are state, not foundation.
- **Markers** for gameplay spots: the landing, the raft bay, villagers, wildlife haunts, commission givers.
- **Terrain sculpting** (BadWORLD's height edits) in G1, wherever the ground height is read, *including* the
  flow field and water, so a sculpted bank also changes the current.

## Beyond the original (Tom approved all six, 2026-12-07)

| # | Idea | What it means | Lands in | Engineering notes |
|---|---|---|---|---|
| 1 | **One seamless river** | No mode switches or loads: canoe, landing, forest, raft and village are one streamed world. Beach the canoe anywhere and walk ashore. | G1 (architecture), G2 | River's `WorldStreamer` + floating origin. Acts become *activities* on one world, not scenes. Landing points are markers, so Tom can add more in BadWORLD. |
| 2 | **The raft is home on the way back** | Walk around on the drifting raft: palm shelter, fire, fishing off the edge, canoe tied alongside. Steering is one job aboard, not the whole act. | G3 | River's player-in-the-raft's-frame controller and deck colliders. Steering oar and pole become stations Kito walks to. |
| 3 | **The river changes during the trip** | Rain upstream while you fell raises the water: the float home is faster and wilder, or slow and sandbar-strewn in the dry season. | G4 | Water level and discharge as inputs to the flow field (pure C#, tested). Sandbars emerge/drown with level. Ties into weather. |
| 4 | **A crew that grows** | Villagers join over time: one paddles the bow, one helps haul, one sings the work songs. Company and progression without multiplayer. | G4 (M3) | BadCharacters villagers with the same clips as Kito. Crew members add force to the canoe/log sims (already per-stroke / per-push). |
| 5 | **You place the village's buildings** | Each delivery becomes a building the player chooses where to put. | G4 (M3) | Reuses BadWORLD's placement ideas in-game (ground snap, rotate). Placed buildings are save state, not foundation. |
| 6 | **Kito's sketchbook** | Draw the animals and places you see into his journal: a gentle collection goal, no hunting. | G4 | Sight check + "hold to sketch" timing; journal pages from BadCharacters/BadZoo renders. |

## Milestones

1. **G0 — Skeleton.** Repo, project, CLAUDE.md, decisions log, test project, launch .bat files,
   Kito imported and standing in a lit test scene with the full Forward+ environment. ✅
   BadWORLD round trip on the test scene (export, overrides, markers, test mode). ✅
2. **G1 — The river (parity with M0).** One streamed, seamless world (idea 1). Course, flow field, water, terrain, banks, canoe paddling
   upriver with Kito animated in the canoe. *Must feel at least as good as the browser M0.* ✅ Built, waiting for
   Tom's verdict. Also in: Tom's vegetation packs on the banks, the water level model (idea 3's foundation).
3. **G2 — The forest (parity with M1 Act 2).** Walk ashore, fell (notch + back cut), buck, lever,
   skids, chute, bay. ✅ Built (lashing moved to G3, next to the raft it makes).
4. **G3 — Home (parity with M1).** Lashing the raft in the bay, the raft ride with a walkable raft (idea 2), verdict,
   village arrival. The full loop playable. ✅ Built: `--loopdemo` runs lash → launch → ride → verdict unattended.
5. **G4 — Better than the original.** Brief M2: living river (wildlife, villagers, day/weather),
   irregular banks and obstacles, camping, music, a changing river (3), the sketchbook (6). Then M3 progression with
   the crew (4) and village placement (5), and M4 polish/release.

## Look (Tom's question, 2026-12-07)

Tom likes "stylized PBR with cinematic GI" (Pixar-like light). Possible in Godot 4.7 Forward+: SDFGI (on), VoxelGI
for small places, leaf transmittance / subsurface scattering, volumetric sunbeams (on), DOF and bloom. Not available:
real-time path tracing. Plan: a "golden light" look pass after G2, on Tom's go-ahead (art decision).

## Decided with Tom (2026-12-07)

- Repository: **`badsadcode/Riverborn`**, public.
- Kito's BadCharacters style: **Chibi**.
- Camera: **third-person** while paddling and chopping (first-person may come later).
