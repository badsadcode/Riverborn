# Riverborn Riverbank Vegetation · Volume 02

This companion pack adds 24 independently modeled variants across eight plant families. Each family has three size and shape variants, A through C.

| Folder | Contents |
| --- | --- |
| Trees | Stilt-root mangroves and umbrella musanga |
| Thickets | River bamboo |
| Understory | Feather ferns and scarlet forest ginger |
| Wetlands | Papyrus sedges and river reed tufts |
| Water | Flowering water lily colonies |
| LOD1 | Nine optional lower-detail tree and bamboo meshes |
| Textures | 1024 × 1024 riverbank color atlas PNG |

## Import and placement

- GLBs use meters and Y-up. Set terrestrial origins at soil level and lily origins at the water surface. Mangroves have exposed stilt roots that can be sunk into a bank or shallows.
- Each GLB embeds the color atlas. Bark grain, leaf veins, and petal colors were procedurally authored in a hand-painted style. Leaves and petals use two-sided opaque geometry with vertex-color tinting. Preserve vertex colors when overriding materials.
- LOD1 files share origin and scale with the primary models. They are separate meshes for manual distance swaps or use as lower-detail stand-ins.
- Meshes are static. Collision and wind are left to the game. The water ripple graphics appear only in the contact sheet.
- All 33 GLBs were instantiated in Godot 4.7.2 and checked for expected triangle counts and embedded textures. Exact dimensions and triangle counts are in Asset_Manifest.csv.
