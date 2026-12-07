# Riverborn Rainforest Vegetation

The pack contains 24 original, African rainforest-inspired plant models and 12 optional simplified tree meshes in glTF 2.0 binary format. Each plant family has three separately modeled variants, A through C, with increasing height.

| Folder | Contents |
| --- | --- |
| Trees | Kapok, rainforest fig with aerial roots, African mahogany, and raffia palm |
| Understory | Riverbank shrub and arrowleaf |
| Vines | Twisted liana and leafy vine curtain |
| LOD1/Trees | Optional reduced meshes for every tree and palm |
| Textures | Editable 1024 × 1024 color atlas |

## Import and placement

- Import the GLBs directly. All 36 files were loaded and checked in Godot 4.7.2 for mesh triangle counts and embedded textures.
- Units are meters and Y is up. Tree and understory origins are at soil level. Vine origins are at the hanging end's anchor height, with geometry extending below the origin. Position the origin under the branch or ledge where the vine should hang.
- Each mesh has separate bark and foliage surfaces. The color atlas is embedded in every GLB, and the standalone PNG is included for editing or sharing a single texture across multiple imported meshes. Materials use vertex-color tinting. Preserve it when overriding them.
- Foliage uses cut-to-shape, two-sided geometry with opaque materials. Leaf veins, mottling, bark grain, and lichen color are procedurally authored in a hand-painted style.
- The separate LOD1 files share origin and scale with the primary models. Use them for distance swaps or as simpler stand-ins. They are separate meshes and do not switch automatically.
- The assets are static meshes. Collision and wind animation are left to the project.
- See Asset_Manifest.csv for actual imported extents and triangle counts. The contact sheet frames every model individually and labels its real height.
