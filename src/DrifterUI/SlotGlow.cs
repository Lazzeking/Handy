using System;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Handy.DrifterUI;

// a slot pulsing in vanilla's highlight orange (the links and active tabs colour), draw it yourself or set ShouldGlow
// for inventory slots
public static class SlotGlow
{
    private static LoadedTexture? texture;
    private static int textureSize;
    private static readonly Vec4f color = new(1, 1, 1, 1);

    // asked every frame for every drawn slot, so keep it cheap
    public static System.Func<ItemSlot, bool>? ShouldGlow;

    // z 90 sits on top of a slot's background, the inventory glow goes lower to stay under the item
    public static void Draw(ICoreClientAPI capi, double x, double y, double size, float z = 90)
    {
        if (texture == null || textureSize != (int)size)
        {
            texture?.Dispose();
            texture = Make(capi, (int)size);
            textureSize = (int)size;
        }
        // premultiplied texture, so all four channels fade together
        float alpha = (float)(0.3 + 0.6 * (0.5 + 0.5 * Math.Sin(capi.ElapsedMilliseconds / 450.0)));
        color.Set(alpha, alpha, alpha, alpha);
        capi.Render.Render2DTexturePremultipliedAlpha(texture.TextureId, x, y, size, size, z, color);
    }

    private static LoadedTexture Make(ICoreClientAPI capi, int size)
    {
        var c = GuiStyle.ActiveButtonTextColor;
        using var surface = new Cairo.ImageSurface(Cairo.Format.Argb32, size, size);
        using var ctx = new Cairo.Context(surface);
        ctx.SetSourceRGBA(c[0], c[1], c[2], 0.85);
        GuiElement.RoundRectangle(ctx, 0, 0, size, size, GuiStyle.ElementBGRadius);
        ctx.Fill();
        var loaded = new LoadedTexture(capi);
        capi.Gui.LoadOrUpdateCairoTexture(surface, false, ref loaded);
        return loaded;
    }

    public static void Dispose()
    {
        texture?.Dispose();
        texture = null;
        ShouldGlow = null;
        capi = null;
    }

    // the client the patch draws with, set it along with ShouldGlow
    private static ICoreClientAPI? capi;
    public static void Start(ICoreClientAPI api) => capi = api;

    public static ILogger? Log;
    // after one failure (a game update changed the slot grid) it stays off instead of throwing every frame
    private static bool broken;

    /* a Postfix at z 60 because some grids (the hotbar's bag slots) draw their slot backgrounds every frame at z 50
       with items at 90, drawn before them the glow would hide the items through the depth test, after them at
       60 it sits right between

       runs for every grid every frame, so it bails early when nothing glows and switches off for good on the first
       failure, a changed game should never break the inventory screens
    */
    [HarmonyPatch]
    public static class InventorySlots
    {
        private const float GlowZ = 60;

        private static MethodBase? Target() =>
            AccessTools.Method(typeof(GuiElementItemSlotGridBase), nameof(GuiElementItemSlotGridBase.RenderInteractiveElements), new[] { typeof(float) });
        public static bool Prepare() => Target() != null;
        public static MethodBase TargetMethod() => Target()!;

        public static void Postfix(GuiElementItemSlotGridBase __instance)
        {
            var should = ShouldGlow;
            var ghost = SlotGhost.For;
            var api = capi;
            if ((should == null && ghost == null) || api == null || broken) return;
            try
            {
                var allBounds = __instance.SlotBounds;
                if (allBounds == null) return;
                int i = 0;
                foreach (var entry in __instance.renderedSlots)
                {
                    if (i >= allBounds.Length) break;
                    var slot = entry.Value;
                    var bounds = allBounds[i];
                    if (should != null && should(slot)) Draw(api, bounds.renderX, bounds.renderY, bounds.InnerWidth, GlowZ);
                    // SlotGhost rides the same hook so vanilla only gets patched in one place
                    if (ghost != null && slot.Empty && ghost(slot) is { } stack) SlotGhost.Draw(api, stack, bounds);
                    i++;
                }
            }
            catch (Exception e)
            {
                broken = true;
                Log?.Warning("Handy: the inventory slot glow failed and is off until the game restarts: {0}", e.Message);
            }
        }
    }
}
