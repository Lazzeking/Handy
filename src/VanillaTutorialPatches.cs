using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.GameContent;

namespace Handy;

/* Handy replaces vanilla's first steps tutorial, so with DisableVanillaTutorial on its page and tab go away and it
   can't start. each patch's Prepare checks the target still exists, so if an update renames it that patch is skipped
   and logged instead of taking the whole mod down with it */
public static class VanillaTutorialPatches
{
    [HarmonyPatch]
    public static class NoTutorialPages
    {
        private static MethodBase? Target() => AccessTools.Method(typeof(ModSystemTutorial), VanillaRefs.TutorialPagesMethod);
        public static bool Prepare() => Target() != null;
        public static MethodBase TargetMethod() => Target()!;
        public static bool Prefix() => false;
    }

    [HarmonyPatch]
    public static class NoTutorialStart
    {
        private static MethodBase? Target() => AccessTools.Method(typeof(ModSystemTutorial), VanillaRefs.TutorialStartMethod);
        public static bool Prepare() => Target() != null;
        public static MethodBase TargetMethod() => Target()!;
        public static bool Prefix() => false;
    }

    // the handbook always adds a "Tutorials" tab first, which would just sit there empty
    [HarmonyPatch]
    public static class NoTutorialTab
    {
        private static MethodBase? Target() => AccessTools.Method(typeof(GuiDialogSurvivalHandbook), VanillaRefs.HandbookTabsMethod);
        public static bool Prepare() => Target() != null;
        public static MethodBase TargetMethod() => Target()!;

        public static void Prefix(GuiDialogSurvivalHandbook __instance)
        {
            if (__instance.currentCatgoryCode == VanillaRefs.TutorialCategory) __instance.currentCatgoryCode = null;
        }

        public static void Postfix(ref GuiTab[] __result, ref int curTab)
        {
            int index = System.Array.FindIndex(__result, t => t is HandbookTab { CategoryCode: VanillaRefs.TutorialCategory });
            if (index < 0) return;

            var tabs = new List<GuiTab>(__result);
            tabs.RemoveAt(index);
            // the next tab had a gap above it for the tutorial tab, now it's first
            if (index < tabs.Count && index == 0) tabs[0].PaddingTop = 0;
            for (int i = 0; i < tabs.Count; i++) tabs[i].DataInt = i;
            if (curTab > index) curTab--;
            else if (curTab == index) curTab = 0;
            __result = tabs.ToArray();
        }
    }
}
