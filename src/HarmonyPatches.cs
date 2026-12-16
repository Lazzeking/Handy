using System;
using HarmonyLib;
using Vintagestory.API.Common;

namespace Handy;

/* never PatchAll, each class goes on its own so a game update only turns off the one feature it broke (and logs it)
   instead of one exception sinking the whole mod, and each Prepare() skips the patch if its target is gone */
public static class HarmonyPatches
{
    // false when skipped or failed
    public static bool Apply(Harmony harmony, ILogger log, Type patchClass, string feature)
    {
        try
        {
            var patched = harmony.CreateClassProcessor(patchClass).Patch();
            if (patched != null && patched.Count > 0) return true;
            log.Warning("Handy: {0} is off: the game no longer has what {1} patches", feature, patchClass.Name);
        }
        catch (Exception e)
        {
            log.Warning("Handy: {0} is off: {1} could not be applied: {2}", feature, patchClass.Name, e.Message);
        }
        return false;
    }
}
