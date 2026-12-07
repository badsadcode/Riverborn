using Godot;
using Riverborn.Core;

namespace Riverborn.World;

/// <summary>
/// The river field packed into GPU textures, as Tom's River project does (its FieldTextures.cs):
///   flow_tex  (RGBA float): current x, current z, depth, foam
///   shape_tex (RGBA float): water surface η, signed shore distance, ground height, eddy (lee zone 0..1)
/// Sampled at uv = (local.xz / cell + 0.5) / size, where local = world − field origin.
/// </summary>
public sealed class FieldTextures
{
    public readonly ImageTexture FlowTex, ShapeTex;
    public readonly Vector2 Size;
    public readonly float Cell;

    public FieldTextures(RiverField f)
    {
        int n = f.Nx * f.Nz;
        var flow = new float[n * 4];
        var shape = new float[n * 4];
        for (int i = 0; i < n; i++)
        {
            flow[i * 4 + 0] = f.VelX[i];
            flow[i * 4 + 1] = f.VelZ[i];
            flow[i * 4 + 2] = f.Depth[i];
            flow[i * 4 + 3] = f.Foam[i];
            shape[i * 4 + 0] = f.Eta[i];
            shape[i * 4 + 1] = Mathf.Clamp(f.ShoreDist[i], -500f, 500f);
            shape[i * 4 + 2] = f.Height[i];
            shape[i * 4 + 3] = f.Eddy[i];
        }
        FlowTex = ImageTexture.CreateFromImage(Image.CreateFromData(f.Nx, f.Nz, false, Image.Format.Rgbaf, ToBytes(flow)));
        ShapeTex = ImageTexture.CreateFromImage(Image.CreateFromData(f.Nx, f.Nz, false, Image.Format.Rgbaf, ToBytes(shape)));
        Size = new Vector2(f.Nx, f.Nz);
        Cell = f.Cell;
    }

    private static byte[] ToBytes(float[] a)
    {
        var b = new byte[a.Length * 4];
        System.Buffer.BlockCopy(a, 0, b, 0, b.Length);
        return b;
    }

    public void Apply(ShaderMaterial m)
    {
        m.SetShaderParameter("flow_tex", FlowTex);
        m.SetShaderParameter("shape_tex", ShapeTex);
        m.SetShaderParameter("field_size", Size);
        m.SetShaderParameter("field_cell", Cell);
    }
}
