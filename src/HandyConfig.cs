namespace Handy;

// ModConfig/handy.json, client only so every setting here is yours
public class HandyConfig
{
    // the floating list of current steps on screen, Shift+K toggles it in game
    public bool TrackerEnabled = true;

    // shows the cellar readout in any room, not just while the cellar step is open
    public bool CellarReadoutAlways = false;

    // counts like "63 / 180" on steps that have a progress condition
    public bool ShowProgressCounts = true;

    // turns off vanilla's first steps tutorial, Handy replaces it anyway
    public bool DisableVanillaTutorial = true;

    // the odd joke, a cheeky tip now and then, a remark when you do something funny and a rare mishap in the replays
    public bool Jokes = true;
}
