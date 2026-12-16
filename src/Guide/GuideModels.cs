using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

namespace Handy.Guide;

// the shapes of assets/<domain>/config/guide/chapters/*.json, docs/design.md has every field

/* one mod's chapters (Handy's basics or another mod's guide), the player can turn a whole guide off.
   assets/<domain>/config/guide/guide.json is optional */
public class GuideDef
{
    // Handy's basics are 0, other mods default to 100
    public int? Order;
    public IconDef? Icon;

    // filled in by the loader
    [JsonIgnore] public string Code = "";
    [JsonIgnore] public string Name = "";
    [JsonIgnore] public int SortOrder => Order ?? (Code == Core.ModId ? 0 : 100);
    // <domain>:guide-name and <domain>:guide-description
    [JsonIgnore] public string LangPrefix => Code + ":guide";
}

public class ChapterDef
{
    public string Code = "";
    public int Order;
    public IconDef? Icon;
    public string[] Requires = Array.Empty<string>();
    public ObjectiveDef[] Objectives = Array.Empty<ObjectiveDef>();

    // filled in by the loader
    [JsonIgnore] public string Domain = "";
    [JsonIgnore] public GuideDef Guide = null!;
    // "firstday" for mine, "othermod:chapter" for other mods'
    [JsonIgnore] public string Id = "";
    [JsonIgnore] public string[] RequiresIds = Array.Empty<string>();

    [JsonIgnore] public string LangPrefix => Domain + ":chapter-" + Code;
}

public class ObjectiveDef
{
    public string Code = "";
    public bool Key;
    public bool Optional;
    public IconDef? Icon;
    public string? Handbook;
    // prerequisites, until they're done this one doesn't count but stays visible ("plant" here, "settlingin/armor"
    // elsewhere)
    public string[] Requires = Array.Empty<string>();
    /* "have" conditions minus the type, stuff to hold before starting. stages can have their own too, and before the
       first stage the panel asks for everything still missing so the player gathers first */
    public ConditionDef[]? Needs;
    // steps whose needs get gathered up front, added up (a knife's and an axe's stones and sticks), with no goal set
    // the goal is holding all of it at once
    public string[]? Gather;
    public ConditionDef Goal = new();
    public string? Readout;
    // codes (wildcards ok) whose grid recipes show under the step, left out it uses the icon, empty shows none
    public string[]? Recipe;
    // shown for any ingredient they fit instead of cycling every match (just the copper hammer where any hammer works)
    public string[]? RecipeUse;
    // in order, the panel shows the furthest stage whose "when" holds (the first needs none), text is
    // <prefix>-stage-<code>
    public StageDef[]? Stages;
    /* for steps lots of things complete (any food), the icon cycles through these and they get listed under the tips
       after <prefix>-examples, missing codes are skipped */
    public string[]? Examples;
    // left out when the server doesn't let the player use the world map
    public bool NeedsMap;
    /* hidden until this holds once (getting cold, getting hurt), so a step shows up when it actually happens to you
       instead of in a list of stuff to read */
    public ConditionDef? RevealWhen;

    // filled in by the loader
    [JsonIgnore] public ChapterDef Chapter = null!;
    // "firstday/knife" for mine, "othermod:chapter/objective" for other mods'
    [JsonIgnore] public string Id = "";
    [JsonIgnore] public string[] RequiresIds = Array.Empty<string>();
    [JsonIgnore] public string[] GatherIds = Array.Empty<string>();

    [JsonIgnore] public string LangPrefix => Chapter.Domain + ":obj-" + Chapter.Code + "-" + Code;

    // optional ones never count toward opening a chapter
    [JsonIgnore] public bool IsKey => Key && !Optional;
}

public class StageDef
{
    public string Code = "";
    // checked fresh every time, so a stage can go back (like walking away from a knapping surface)
    public ConditionDef? When;
    // gathered with the rest before the first stage, only asked for again here if it went missing
    public ConditionDef[]? Needs;
    // highlighted in the game's recipe picker (knapping, clay forming) while this stage shows
    public string[]? Pick;
    // fades the step's recipe into the empty grid slots using the player's own items (CraftingGhost)
    public bool GridGhost;

    [JsonIgnore] public AssetLocation[] PickLocs = Array.Empty<AssetLocation>();
}

public static class Needs
{
    // each thing once, however many stages ask for it
    public static IEnumerable<ConditionDef> Of(ObjectiveDef objective) =>
        Merge((objective.Needs ?? Array.Empty<ConditionDef>())
            .Concat((objective.Stages ?? Array.Empty<StageDef>()).SelectMany(st => st.Needs ?? Array.Empty<ConditionDef>())));

    // used-up amounts add, kept ones count once (two knapped tools take a stone each plus one to strike with, so three)
    public static IEnumerable<ConditionDef> Merge(IEnumerable<ConditionDef> needs) =>
        needs.GroupBy(Key).Select(g =>
        {
            int kept = g.Max(n => Math.Clamp(n.Keep, 0, Math.Max(1, n.Quantity)));
            int used = g.Sum(n => Math.Max(1, n.Quantity) - Math.Clamp(n.Keep, 0, Math.Max(1, n.Quantity)));
            var merged = g.First().WithQuantity(used + kept);
            merged.Keep = kept;
            return merged;
        });

    public static string Key(ConditionDef need) =>
        string.Join(",", need.Match ?? Array.Empty<string>()) + "|" + need.Attribute + "|" + need.Nutrition + "|" + need.Attributes + "|" + need.SameKind;
}

public class IconDef
{
    public string Type = "item";
    public string Code = "";
}

public class ConditionDef
{
    // have, block, entity, room, world, manual, objective, signal, player, or null for anyOf/allOf
    public string? Type;

    // have, block
    public string[]? Match;
    public int Quantity = 1;
    public JObject? Attributes;

    // have
    public bool Nutrition;
    // a bool set true in the item's own JSON (flint and hard stones have "knappable")
    public string? Attribute;
    // for needs, how many are kept not used up (the stone you strike with when knapping)
    public int Keep;
    // 10 cattails or 10 papyrus, not 5 of each
    public bool SameKind;
    // "bag" only counts what's worn in a bag slot, like a basket has to be to give room
    public string? Slot;
    // lang key for needs many items fill ("Knappable stone"), left out it's the first match's name
    public string? Name;

    // block
    public string Mode = "appears";
    // block, entity
    public int Radius = 8;

    // room
    public bool Enclosed;
    // use my forgiving ShelterCheck instead of the game's room check
    public bool Lenient;
    public string[]? Contains;
    public float? CellarQuality;

    // objective
    public string? Code;

    // player: bodyTemp (37 is normal, freezing starts around 35), health, saturation, stability (0 to 1 shares)
    public string? Stat;
    public float? Below;
    public float? Above;

    // world: night, storm, stormsoon, spring, summer, fall, winter
    public string? Is;

    public ConditionDef[]? AnyOf;
    // "the crucible is no longer in the inventory"
    public ConditionDef? Not;
    public ConditionDef[]? AllOf;

    // filled in by the loader
    [JsonIgnore] public AssetLocation[] MatchLocs = Array.Empty<AssetLocation>();
    [JsonIgnore] public AssetLocation[] ContainsLocs = Array.Empty<AssetLocation>();
    [JsonIgnore] public string? ObjectiveId;

    public ConditionDef WithQuantity(int quantity)
    {
        var copy = (ConditionDef)MemberwiseClone();
        copy.Quantity = quantity;
        return copy;
    }

    // a step that leaves out its goal
    [JsonIgnore] public bool IsEmpty => Type == null && AnyOf == null && AllOf == null && Not == null;
}
