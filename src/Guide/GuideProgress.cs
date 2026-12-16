using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Handy.Guide;

// one player's progress in one world, saved client side
public class GuideProgress
{
    public int Version = 1;
    // objective id -> in-game day it got done
    public Dictionary<string, double> Completed = new();
    // ticked by hand, kept so a re-check never un-ticks them
    public HashSet<string> Manual = new();
    // step id, chapter id, or null to just follow along
    public string? Followed;
    // chapters marked "i already know this"
    public HashSet<string> Skipped = new();
    // unlock notice shown, and an opened chapter stays open even if a step it needed gets redone
    public HashSet<string> Opened = new();
    // the panel only waits to fade in on the very first join
    public bool Joined;
    public Dictionary<string, RedoState> Redo = new();
    // event bus signals from other mods, code -> count
    public Dictionary<string, int> Signals = new();
    // by mod domain, chapters of these aren't shown or checked but the progress stays
    public HashSet<string> GuidesOff = new();
    // so a guide from a mod added later gets announced once
    public HashSet<string> GuidesSeen = new();
    // steps with revealWhen that already happened to the player
    public HashSet<string> Revealed = new();
    // x, y, z where the player last died
    public double[]? DeathPos;
}

// a redone step only ticks for something new, not for stuff the player already had or was already doing
public class RedoState
{
    // restored if the player cancels
    public double OriginalDay;
    public string? PreviousFollowed;
    /* per "have" condition path, the lowest count held since the redo started, the step needs that many more */
    public Dictionary<string, int> Have = new();
    // room and block present conditions that went false since the redo started, only those can count
    public HashSet<string> Armed = new();
}

public class GuideProgressStore
{
    private readonly string path;
    private readonly ILogger log;

    public GuideProgress Progress { get; private set; } = new();
    public bool Dirty { get; set; }

    // ModData/handy/<savegame id>/<player uid>.json
    public GuideProgressStore(string savegameId, string playerUid, ILogger log)
    {
        this.log = log;
        path = Path.Combine(GamePaths.DataPath, "ModData", Core.ModId, SafeName(savegameId), SafeName(playerUid) + ".json");
    }

    public void Load()
    {
        if (!File.Exists(path)) return;
        try
        {
            Progress = JsonConvert.DeserializeObject<GuideProgress>(File.ReadAllText(path)) ?? new GuideProgress();
        }
        catch (Exception e)
        {
            // keep the broken file around, someone might still fix it by hand
            string backup = path + ".broken";
            log.Error("Handy: could not read guide progress {0}, starting fresh and keeping it as {1}: {2}", path, backup, e.Message);
            try { File.Copy(path, backup, true); } catch (Exception) { }
            Progress = new GuideProgress();
        }
    }

    public void Save()
    {
        if (!Dirty) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // write to a temp file and move it over, so a crash mid-write can't leave half a file
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonConvert.SerializeObject(Progress, Formatting.Indented));
            File.Move(temp, path, true);
            Dirty = false;
        }
        catch (Exception e)
        {
            log.Error("Handy: could not save guide progress to {0}: {1}", path, e.Message);
        }
    }

    private static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }
}
