using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;

namespace Handy.Guide;

/* what the game keeps about the player that a step can react to, all from the synced attributes so the client
   reads them for free, a missing one (creative, a mod that removes hunger) just never counts */
public static class PlayerStats
{
    public const string BodyTemp = "bodyTemp";
    public const string Health = "health";
    public const string Saturation = "saturation";
    public const string Stability = "stability";
    // empty hotbar and bag slots, a count
    public const string FreeSlots = "freeSlots";
    // the tracker fills these two in, kinds of tool where every one you have is nearly worn out, and blocks to where
    // you last died
    public const string WornTools = "wornTools";
    public const string DeathDistance = "deathDistance";

    public static bool Known(string? stat) =>
        stat is BodyTemp or Health or Saturation or Stability or FreeSlots or WornTools or DeathDistance;

    // degrees for bodyTemp, a 0 to 1 share for the rest
    public static float? Get(ICoreClientAPI capi, string? stat)
    {
        var attributes = capi.World.Player?.Entity?.WatchedAttributes;
        if (attributes == null) return null;
        switch (stat)
        {
            case BodyTemp:
                return attributes.GetTreeAttribute("bodyTemp")?.TryGetFloat("bodytemp");
            case Health:
                return Share(attributes.GetTreeAttribute("health"), "currenthealth", "maxhealth");
            case Saturation:
                return Share(attributes.GetTreeAttribute("hunger"), "currentsaturation", "maxsaturation");
            case Stability:
                return attributes.HasAttribute("temporalStability") ? (float)attributes.GetDouble("temporalStability") : null;
            case FreeSlots:
                return FreeSlotCount(capi);
            default:
                return null;
        }
    }

    private static float? FreeSlotCount(ICoreClientAPI capi)
    {
        var inventories = capi.World.Player?.InventoryManager;
        if (inventories == null) return null;
        int free = 0;
        foreach (var name in new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName })
        {
            var inventory = inventories.GetOwnInventory(name);
            if (inventory == null) continue;
            foreach (var slot in inventory)
            {
                // the bag slots themselves and the offhand aren't room for loot
                if (slot is ItemSlotBackpack or ItemSlotOffhand) continue;
                if (slot.Empty) free++;
            }
        }
        return free;
    }

    private static float? Share(ITreeAttribute? tree, string current, string max)
    {
        float? now = tree?.TryGetFloat(current), most = tree?.TryGetFloat(max);
        return now == null || most == null || most <= 0 ? null : now / most;
    }
}
