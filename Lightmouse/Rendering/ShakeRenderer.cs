using System.Numerics;
using Dalamud.Bindings.ImGui;
using Lightmouse.Shake;

namespace Lightmouse.Rendering;

/// <summary>
/// Puts a shake effect's frame (<see cref="ShakePicture"/>) on a draw list: the dim with Dalamud's normal blending, then
/// the light added to what is behind it (<see cref="AdditiveBlend"/>; drawn normally if that isn't available).
/// </summary>
internal sealed class ShakeRenderer
{
    private readonly ShakePicture picture = new();

    public void Draw(ImDrawListPtr drawList, ShakeEffect effect, Vector2 origin)
    {
        picture.Build(effect, origin);
        Copy(drawList, picture.Dim);
        if (picture.Light.Positions.Count == 0) {
            return;
        }

        var additive = AdditiveBlend.Available;
        if (additive) {
            AdditiveBlend.Begin(drawList);
        }

        try {
            Copy(drawList, picture.Light);
        }
        finally {
            if (additive) {
                AdditiveBlend.End(drawList);
            }
        }
    }

    private static void Copy(ImDrawListPtr drawList, Mesh mesh)
    {
        var uv = ImGui.GetFontTexUvWhitePixel();
        for (var b = 0; b < mesh.Blocks.Count; b++) {
            var (firstVertex, firstIndex) = mesh.Blocks[b];
            var endVertex = b + 1 < mesh.Blocks.Count ? mesh.Blocks[b + 1].FirstVertex : mesh.Positions.Count;
            var endIndex = b + 1 < mesh.Blocks.Count ? mesh.Blocks[b + 1].FirstIndex : mesh.Indices.Count;
            drawList.PrimReserve(endIndex - firstIndex, endVertex - firstVertex);
            var start = drawList.VtxCurrentIdx; // after PrimReserve, which may start a new vertex block
            for (var i = firstVertex; i < endVertex; i++) {
                drawList.PrimWriteVtx(mesh.Positions[i], uv, mesh.Colors[i]);
            }

            for (var i = firstIndex; i < endIndex; i++) {
                drawList.PrimWriteIdx((ushort)(start + mesh.Indices[i]));
            }
        }
    }
}
