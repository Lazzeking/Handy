using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace Handy.DrifterUI;

// every vanilla name DrifterUI leans on, so a game update is one file to look over, Check lists the ones that went
// missing
public static class Vanilla
{
    // the handbook's own setting, PausingDialog shares it
    public const string NoHandbookPauseSetting = "noHandbookPause";
    public const string PauseGameLangKey = "Pause game";

    // tooltips with debug details, same client setting vanilla's tooltips read
    public const string ExtendedDebugInfoSetting = "extendedDebugInfo";

    public static void Check(ICoreClientAPI capi, List<string> problems)
    {
        if (!Lang.HasTranslation(PauseGameLangKey)) problems.Add("lang key " + PauseGameLangKey);
    }
}
