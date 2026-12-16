using Vintagestory.API.Config;

namespace Handy.Handywork;

// the replays' words, from the lang file of whichever mod uses them, as "<Domain>:scene-<key>"
public static class Text
{
    public static string Domain = "handy";

    public static string Get(string key, params object[] args) => Lang.Get(Domain + ":scene-" + key, args);
}
