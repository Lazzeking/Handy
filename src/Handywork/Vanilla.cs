using System.Collections.Generic;
using System.Reflection;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Handy.Handywork;

/* every vanilla name the replays use, kept in one place so a game update is one file to look over. Check lists the
   ones that are gone (the mod using Handywork logs them), and nothing breaks if one goes missing, the replay just falls
   back to an unknown texture, no sound or no highlight */
public static class Vanilla
{
    // blocks the piece borrows textures from, and the texture keys it asks for
    public const string KnappingSurface = "knappingsurface";
    public const string ClayForm = "clayform";
    public const string FlintTexture = "flint";
    public const string RockTexture = "granite";
    public const string ClayTexturePrefix = "clayworkitem-";
    public static readonly string[] ClayColours = { "red", "blue", "fire" };

    // what the Konami code throws instead of chips
    public static readonly string[] Flowers = { "flower-cornflower-free", "flower-goldenpoppy-free", "flower-wilddaisy-free", "flower-forgetmenot-free" };

    public static readonly string[] KnapSounds = { "sounds/player/knap1", "sounds/player/knap2" };
    public const string ClayFormSound = "sounds/effect/clayform";
    public const string SquishSound = "sounds/effect/squish1";
    public const string LooseStoneSound = "sounds/block/loosestone1";
    public const string ThudSound = "sounds/thud";
    public const string GlassKnockSound = "sounds/block/heavyice";

    // the game's outline colours for voxels to add and remove
    public const string AddColour = "voxelColorGreen";
    public const string RemoveColour = "voxelColorOrange";

    // client setting for wireframe thickness
    public const string WireframeSetting = "wireframethickness";

    // the recipe picker's private entry list, reached by reflection (RecipePickerHighlight)
    public const string RecipeSelectorItemsField = "skillItems";
    public static readonly FieldInfo? RecipeSelectorItems =
        typeof(GuiDialogBlockEntityRecipeSelector).GetField(RecipeSelectorItemsField, BindingFlags.NonPublic | BindingFlags.Instance);
    // the key the picker composes its entry grid under
    public const string RecipeSelectorGridKey = "skillitemgrid";

    public static void Check(ICoreClientAPI capi, List<string> problems)
    {
        CheckTextures(capi, problems, KnappingSurface, FlintTexture, RockTexture);
        var clay = new List<string>();
        foreach (string colour in ClayColours) clay.Add(ClayTexturePrefix + colour);
        CheckTextures(capi, problems, ClayForm, clay.ToArray());
        foreach (string flower in Flowers)
        {
            if (capi.World.GetBlock(new AssetLocation(flower)) == null) problems.Add("block " + flower);
        }
        var sounds = new List<string>(KnapSounds) { ClayFormSound, SquishSound, LooseStoneSound, ThudSound, GlassKnockSound };
        foreach (string sound in sounds)
        {
            var location = new AssetLocation(sound).WithPathAppendixOnce(".ogg");
            if (!capi.Assets.Exists(location)) problems.Add("sound " + sound);
        }
        if (RecipeSelectorItems == null) problems.Add("recipe picker field " + RecipeSelectorItemsField + " (the picker highlight is off)");
    }

    private static void CheckTextures(ICoreClientAPI capi, List<string> problems, string blockCode, params string[] keys)
    {
        var block = capi.World.GetBlock(new AssetLocation(blockCode));
        if (block == null)
        {
            problems.Add("block " + blockCode);
            return;
        }
        foreach (string key in keys)
        {
            if (block.Textures == null || !block.Textures.ContainsKey(key)) problems.Add("texture " + key + " of " + blockCode);
        }
    }
}
