using System;
using System.Collections.Generic;

namespace Riverborn.Core;

/// <summary>
/// Where Tom's vegetation packs grow (Assets/Vegetation: Rainforest, Riverbank Vol. 02). Pure placement, no Godot.
/// Five layers, each scattered on its own cell grid with a seed per cell (so deleting or moving one plant in BadWORLD
/// never shifts another; a plant's id is its layer and cell):
///   Canopy     — kapok, mahogany, fig, musanga on dry land; mangroves, raffia palms and figs crowd the water's edge.
///   Understory — shrubs, arrowleaf, ferns, scarlet ginger, bamboo thickets near the water.
///   Wetland    — reeds and papyrus along the waterline and on low bars.
///   Water      — lily colonies in slack shallows (eddies, the inside of bends).
///   Vines      — curtains and lianas hanging over the river from bank trees (origin = the anchor, geometry below).
/// Kept clear: open sand on point bars, Bosambe, and a little space around the forest landing.
/// </summary>
public static class Vegetation
{
    public enum Layer { Canopy, Understory, Wetland, Water, Vines }

    /// <summary>A model: files relative to Assets/Vegetation, its layer, and how tall it is (manifest).</summary>
    public sealed record Model(int Index, string Family, string File, string? Lod1, Layer Layer, float Height);

    /// <summary>One plant. Y is where the model's origin goes; Yaw about +Y; Scale uniform.</summary>
    public readonly record struct Plant(int Model, Layer Layer, int Cx, int Cz, int Sub, float X, float Y, float Z, float Yaw, float Scale);

    public static readonly List<Model> Models = new();
    private static readonly Dictionary<string, int[]> _family = new();

    static Vegetation()
    {
        void Fam(string family, string folder, string stem, Layer layer, float[] heights, bool lod)
        {
            var ids = new int[3];
            for (int v = 0; v < 3; v++)
            {
                char c = (char)('A' + v);
                string pack = folder.StartsWith("RF/") ? "Rainforest/" : "Riverbank/";
                string sub = folder[3..];
                string file = $"{pack}{sub}/{stem}_{c}.glb";
                string? l1 = lod ? $"{pack}LOD1/{sub}/{stem}_{c}_LOD1.glb" : null;
                ids[v] = Models.Count;
                Models.Add(new Model(Models.Count, family, file, l1, layer, heights[v]));
            }
            _family[family] = ids;
        }
        Fam("Kapok", "RF/Trees", "Kapok", Layer.Canopy, new[] { 6.65f, 9.87f, 13.98f }, true);
        Fam("Fig", "RF/Trees", "Rainforest_Fig", Layer.Canopy, new[] { 4.92f, 7.64f, 10.99f }, true);
        Fam("Mahogany", "RF/Trees", "African_Mahogany", Layer.Canopy, new[] { 6.06f, 9.36f, 12.43f }, true);
        Fam("Raffia", "RF/Trees", "Raffia_Palm", Layer.Canopy, new[] { 4.43f, 6.35f, 8.75f }, true);
        Fam("Mangrove", "RB/Trees", "Stilt-root_Mangrove", Layer.Canopy, new[] { 3.77f, 5.8f, 7.63f }, true);
        Fam("Musanga", "RB/Trees", "Umbrella_Musanga", Layer.Canopy, new[] { 4.33f, 6.86f, 9.75f }, true);
        Fam("Bamboo", "RB/Thickets", "River_Bamboo", Layer.Understory, new[] { 2.05f, 3.58f, 5.56f }, true);
        Fam("Shrub", "RF/Understory", "Riverbank_Shrub", Layer.Understory, new[] { 0.86f, 1.29f, 1.92f }, false);
        Fam("Arrowleaf", "RF/Understory", "Arrowleaf", Layer.Understory, new[] { 0.73f, 1.09f, 1.5f }, false);
        Fam("Fern", "RB/Understory", "Feather_Fern", Layer.Understory, new[] { 0.47f, 0.68f, 1.07f }, false);
        Fam("Ginger", "RB/Understory", "Scarlet_Forest_Ginger", Layer.Understory, new[] { 0.8f, 1.24f, 1.63f }, false);
        Fam("Papyrus", "RB/Wetlands", "Papyrus_Sedge", Layer.Wetland, new[] { 0.99f, 1.52f, 2.54f }, false);
        Fam("Reed", "RB/Wetlands", "River_Reed_Tuft", Layer.Wetland, new[] { 0.74f, 1.25f, 1.83f }, false);
        Fam("Lily", "RB/Water", "Water_Lily_Colony", Layer.Water, new[] { 0.17f, 0.3f, 0.47f }, false);
        Fam("Curtain", "RF/Vines", "Vine_Curtain", Layer.Vines, new[] { 1.52f, 2.77f, 4.38f }, false);
        Fam("Liana", "RF/Vines", "Twisted_Liana", Layer.Vines, new[] { 1.91f, 3.22f, 5.27f }, false);
    }

    /// <summary>Cell size per layer (m).</summary>
    public static float CellOf(Layer l) => l switch
    {
        Layer.Canopy => 5f, Layer.Understory => 2.1f, Layer.Wetland => 1.7f, Layer.Water => 4f, _ => 6.5f,
    };

    /// <summary>The model ids of a family (variants A, B, C).</summary>
    public static int[] Family(string name) => _family[name];

    /// <summary>
    /// Everything that grows in the square [x0, x0+size) × [z0, z0+size). <paramref name="density"/> scales every
    /// layer (Low preset). Deterministic: the same square always grows the same plants.
    /// </summary>
    public static List<Plant> Scatter(RiverCourse r, RiverField f, float x0, float z0, float size, float density = 1f, bool understory = true, Landing? landing = null)
    {
        var plants = new List<Plant>();
        var clear = Clearings(r, landing);
        foreach (var layer in new[] { Layer.Canopy, Layer.Understory, Layer.Wetland, Layer.Water })
        {
            if (layer is Layer.Understory or Layer.Wetland or Layer.Water && !understory) continue;
            float cell = CellOf(layer);
            int c0 = (int)MathF.Floor(x0 / cell), c1 = (int)MathF.Floor((x0 + size - 1e-3f) / cell);
            int d0 = (int)MathF.Floor(z0 / cell), d1 = (int)MathF.Floor((z0 + size - 1e-3f) / cell);
            for (int cz = d0; cz <= d1; cz++)
            for (int cx = c0; cx <= c1; cx++)
            {
                float H(int ch) => Noise.Hash01(r.Seed ^ (0x7e9ul + (ulong)layer * 0x1000), cx * 7919 + ch, cz);
                float x = (cx + 0.15f + 0.7f * H(0)) * cell, z = (cz + 0.15f + 0.7f * H(1)) * cell;
                // Only the cell's own square: a cell straddling two blocks belongs to the one holding its point.
                if (x < x0 || z < z0 || x >= x0 + size || z >= z0 + size) continue;
                if (clear(x, z, layer)) continue;
                var site = Site(r, f, x, z);
                int model = Choose(layer, site, H(2), H(3), H(4), density);
                if (model < 0) continue;
                var m = Models[model];
                float scale = 0.85f + 0.3f * H(5);
                if (layer == Layer.Canopy && m.Family is "Kapok" or "Mahogany" && model % 3 == 2 && H(6) < 0.25f)
                    scale = 1.4f + 0.5f * H(7); // emergents rising above the canopy (the brief asks for 25–35 m)
                float y = layer == Layer.Water ? site.Eta + 0.01f : site.Ground - (m.Family == "Mangrove" ? 0.4f : 0.05f);
                var plant = new Plant(model, layer, cx, cz, 0, x, y, z, MathF.Tau * H(8), scale);
                plants.Add(plant);
                if (layer == Layer.Canopy && site.Shore < 9 && site.Shore > 0 && H(9) < 0.7f * density)
                    plants.Add(VineFrom(r, plant, site, H(10), H(11), H(12)));
            }
        }
        return plants;
    }

    /// <summary>What a spot is like: ground, water surface, depth, signed distance from the waterline, slope, current.</summary>
    public readonly record struct SiteInfo(float Ground, float Eta, float Depth, float Shore, float Slope, float Speed, float Eddy, bool InnerBank);

    public static SiteInfo Site(RiverCourse r, RiverField f, float x, float z)
    {
        float g = r.GroundAt(x, z);
        float gx = r.GroundAt(x + 1, z) - r.GroundAt(x - 1, z), gz = r.GroundAt(x, z + 1) - r.GroundAt(x, z - 1);
        float slope = MathF.Sqrt(gx * gx + gz * gz) / 2;
        if (!f.Contains(x, z)) return new SiteInfo(g, -100, -100, 500, slope, 0, 0, false);
        float eta = f.Sample(f.Eta, x, z);
        float vx = f.Sample(f.VelX, x, z), vz = f.Sample(f.VelZ, x, z);
        var p = r.Project(x, z);
        float b = RiverCourse.BendAt(p.Sample);
        bool inner = (b > 0.25f && p.N > 0) || (b < -0.25f && p.N < 0);
        return new SiteInfo(g, eta, eta - g, f.Sample(f.ShoreDist, x, z), slope, MathF.Sqrt(vx * vx + vz * vz), f.Sample(f.Eddy, x, z), inner);
    }

    private static int Pick(string family, float h) => Family(family)[h < 0.3f ? 0 : h < 0.7f ? 1 : 2];

    /// <summary>Which model (or −1) grows here, from three random draws.</summary>
    private static int Choose(Layer layer, SiteInfo s, float h, float k, float v, float density)
    {
        float above = s.Ground - s.Eta;
        bool openSand = s.InnerBank && s.Shore > 0 && s.Shore < 16 && s.Slope < 0.12f; // keep point bars open
        switch (layer)
        {
            case Layer.Canopy:
                if (s.Shore < 1.0f || openSand) return -1;
                if (s.Shore < 14)
                {
                    if (h > 0.95f * density) return -1;
                    if (above < 1.3f && k < 0.45f) return Pick("Mangrove", v);
                    return k < 0.3f ? Pick("Raffia", v) : k < 0.55f ? Pick("Fig", v) : k < 0.8f ? Pick("Musanga", v) : Pick("Kapok", v);
                }
                if (h > 0.82f * density) return -1;
                return k < 0.3f ? Pick("Kapok", v) : k < 0.55f ? Pick("Mahogany", v) : k < 0.72f ? Pick("Fig", v) : k < 0.86f ? Pick("Musanga", v) : Pick("Raffia", v);
            case Layer.Understory:
                if (s.Shore < 0.8f || openSand || s.Shore > 160) return -1;
                if (h > (s.Shore < 25 ? 0.85f : 0.5f) * density) return -1;
                if (s.Shore < 12 && k < 0.22f) return Pick("Bamboo", v);
                return k < 0.35f ? Pick("Shrub", v) : k < 0.6f ? Pick("Fern", v) : k < 0.85f ? Pick("Arrowleaf", v) : Pick("Ginger", v);
            case Layer.Wetland:
                if (s.Shore < -1.6f || s.Shore > 3.5f || s.Slope > 0.35f) return -1;
                if (openSand && s.Shore > 1.5f) return -1;
                if (h > 0.55f * density) return -1;
                return k < 0.5f ? Pick("Reed", v) : Pick("Papyrus", v);
            case Layer.Water:
                if (s.Depth < 0.25f || s.Depth > 1.6f || s.Speed > 0.35f) return -1;
                if (h > (s.Eddy > 0.2f ? 0.6f : 0.3f) * density) return -1;
                return Pick("Lily", v);
        }
        return -1;
    }

    /// <summary>A vine hanging from a bank tree's crown, out over the water.</summary>
    private static Plant VineFrom(RiverCourse r, Plant tree, SiteInfo s, float h, float k, float v)
    {
        var p = r.Project(tree.X, tree.Z);
        float toWater = -MathF.Sign(p.N == 0 ? 1 : p.N);             // from the bank toward the channel
        var c = p.Sample;
        float lx = MathF.Cos(c.Theta) * toWater, lz = -MathF.Sin(c.Theta) * toWater;
        var m = Models[tree.Model];
        float reach = (1.2f + 2.0f * h) * tree.Scale;
        float height = m.Height * tree.Scale * (0.55f + 0.25f * k);
        int model = k < 0.6f ? Pick("Curtain", v) : Pick("Liana", v);
        // Hanging length never reaches into the water.
        float len = Models[model].Height;
        float anchor = MathF.Max(tree.Y + height, s.Eta + len + 0.4f);
        return new Plant(model, Layer.Vines, tree.Cx, tree.Cz, 1, tree.X + lx * reach, anchor, tree.Z + lz * reach, MathF.Atan2(lx, lz), 1f);
    }

    /// <summary>Places kept clear: Bosambe (its huts stand there) and the forest landing's beach.</summary>
    private static Func<float, float, Layer, bool> Clearings(RiverCourse r, Landing? landing)
    {
        var (vx, vz) = r.PointAt(r.Village.S, r.Village.Side * (r.At(r.Village.S).Width / 2 + 18));
        return (x, z, layer) =>
        {
            float dv = (x - vx) * (x - vx) + (z - vz) * (z - vz);
            if (dv < 55 * 55 && layer != Layer.Water) return true;
            // The landing's worked-open forest: only its great stand grows there (and a few low plants at the edges).
            if (landing != null && layer != Layer.Water && landing.InClearing(x, z, -2))
            {
                if (layer is Layer.Canopy or Layer.Wetland) return true;
                var (u, v) = landing.Local(x, z);
                return MathF.Abs(v) < 34 && u < 42;
            }
            return false;
        };
    }
}
