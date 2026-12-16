using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace Handy;

// every vanilla name the base mod uses (patch targets, sounds, settings, lang keys), the list to look over after an
// update along with Handywork/Vanilla.cs and DrifterUI/Vanilla.cs, types aren't here since the compiler checks those
public static class VanillaRefs
{
    // private ones are strings, so the compiler can't check them, Check does at load
    public const string TutorialPagesMethod = "ModSystemTutorial_OnInitCustomPages";
    public const string TutorialStartMethod = nameof(ModSystemTutorial.StartTutorial);
    public const string HandbookTabsMethod = "genTabs";
    public const string TutorialCategory = "tutorial";

    public const string ChapterOpenedSound = "sounds/effect/writing.ogg";
    public const string StepDoneSound = "sounds/tutorialstepsuccess.ogg";
    public const string FlowersSound = "sounds/block/plant";

    // 1 top left, 2 bottom left, 3 bottom right, anything else top right
    public const string MinimapCornerSetting = "minimapHudPosition";

    public const string CloseLangKey = "general-close";

    public static void Check(ICoreClientAPI capi, List<string> problems)
    {
        CheckSounds(capi, problems, ChapterOpenedSound, StepDoneSound, FlowersSound);
        if (!Lang.HasTranslation(CloseLangKey)) problems.Add("lang key " + CloseLangKey);
    }

    // resolved like vanilla does, "game:" when there's no domain and ".ogg" when there's no extension
    public static void CheckSounds(ICoreClientAPI capi, List<string> problems, params string[] sounds)
    {
        foreach (string sound in sounds)
        {
            var location = new AssetLocation(sound).WithPathAppendixOnce(".ogg");
            if (!capi.Assets.Exists(location)) problems.Add("sound " + sound);
        }
    }
}
