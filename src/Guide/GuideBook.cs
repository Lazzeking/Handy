using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Handy.Guide;

// every chapter and objective, from config/guide/chapters/ in every mod's assets
public class GuideBook
{
    public const string ChapterPath = "config/guide/chapters/";
    public const string GuideFile = "config/guide/guide.json";

    // Handy's basics first, then each mod's
    public readonly List<GuideDef> Guides = new();
    public readonly Dictionary<string, GuideDef> GuidesByCode = new();

    public readonly List<ChapterDef> Chapters = new();
    public readonly Dictionary<string, ChapterDef> ChaptersById = new();
    public readonly Dictionary<string, ObjectiveDef> ObjectivesById = new();

    public IEnumerable<ObjectiveDef> Objectives => Chapters.SelectMany(c => c.Objectives);

    public static GuideBook Load(ICoreClientAPI capi, ILogger log)
    {
        var book = new GuideBook();

        // json only, so a stray readme next to the chapters doesn't blow up
        foreach (IAsset asset in capi.Assets.GetMany(ChapterPath).Where(a => a.Location.Path.EndsWith(".json")).OrderBy(a => a.Location.ToString()))
        {
            ChapterDef chapter;
            try
            {
                chapter = asset.ToObject<ChapterDef>();
            }
            catch (Exception e)
            {
                log.Error("Handy: could not read guide chapter {0}: {1}", asset.Location, e.Message);
                continue;
            }

            if (string.IsNullOrEmpty(chapter.Code))
            {
                log.Error("Handy: guide chapter {0} has no code, skipped", asset.Location);
                continue;
            }

            chapter.Domain = asset.Location.Domain;
            chapter.Id = QualifyChapter(chapter.Domain, chapter.Code);
            if (book.ChaptersById.Remove(chapter.Id, out var replaced))
            {
                log.Warning("Handy: guide chapter {0} in {1} replaces an earlier one with the same code", chapter.Id, asset.Location);
                book.Chapters.Remove(replaced);
            }
            book.Chapters.Add(chapter);
            book.ChaptersById[chapter.Id] = chapter;
        }

        foreach (var chapter in book.Chapters) chapter.Guide = book.GuideFor(capi, chapter.Domain, log);
        book.Guides.Sort((a, b) => a.SortOrder != b.SortOrder ? a.SortOrder.CompareTo(b.SortOrder) : string.CompareOrdinal(a.Code, b.Code));
        book.Chapters.Sort((a, b) =>
            a.Guide != b.Guide ? book.Guides.IndexOf(a.Guide).CompareTo(book.Guides.IndexOf(b.Guide))
            : a.Order != b.Order ? a.Order.CompareTo(b.Order) : string.CompareOrdinal(a.Id, b.Id));

        bool mapAllowed = MapWatch.Allowed(capi);
        foreach (var chapter in book.Chapters)
        {
            var objectives = new List<ObjectiveDef>();
            foreach (var objective in chapter.Objectives)
            {
                if (string.IsNullOrEmpty(objective.Code))
                {
                    log.Error("Handy: an objective in guide chapter {0} has no code, skipped", chapter.Id);
                    continue;
                }
                // no map on this server, nothing to open or mark
                if (objective.NeedsMap && !mapAllowed) continue;
                objective.Chapter = chapter;
                objective.Id = chapter.Id + "/" + objective.Code;
                if (!book.ObjectivesById.TryAdd(objective.Id, objective))
                {
                    log.Error("Handy: guide objective {0} appears twice, the second one is skipped", objective.Id);
                    continue;
                }
                objectives.Add(objective);
            }
            chapter.Objectives = objectives.ToArray();
        }

        /* drop chapters with no steps left (another mod patched them all away), and guides with no chapters left */
        foreach (var empty in book.Chapters.Where(c => c.Objectives.Length == 0).ToList())
        {
            book.Chapters.Remove(empty);
            book.ChaptersById.Remove(empty.Id);
        }
        book.Guides.RemoveAll(g => !book.Chapters.Any(c => c.Guide == g));
        foreach (var code in book.GuidesByCode.Keys.Where(code => book.Guides.All(g => g.Code != code)).ToList()) book.GuidesByCode.Remove(code);

        // references only resolve once every chapter and objective is known
        foreach (var chapter in book.Chapters)
        {
            chapter.RequiresIds = chapter.Requires
                .Select(r => book.ResolveChapter(chapter.Domain, r, $"chapter {chapter.Id}", log))
                .OfType<string>()
                .ToArray();

            foreach (var objective in chapter.Objectives)
            {
                string where = $"objective {objective.Id}";
                objective.RequiresIds = objective.Requires
                    .Select(a => book.ResolveObjective(chapter, a, where, log))
                    .OfType<string>()
                    .ToArray();
                // a gather step without a goal gets one further down, once the steps it gathers for are ready
                if (!(objective.Gather != null && objective.Goal.IsEmpty)) book.Prepare(objective.Goal, chapter, where, log);
                if (objective.RevealWhen != null) book.Prepare(objective.RevealWhen, chapter, where + " revealWhen", log);
                book.PrepareNeeds(objective.Needs, chapter, where, log);
                foreach (var stage in objective.Stages ?? Array.Empty<StageDef>())
                {
                    if (stage.When != null) book.Prepare(stage.When, chapter, $"{where} stage {stage.Code}", log);
                    book.PrepareNeeds(stage.Needs, chapter, $"{where} stage {stage.Code}", log);
                    stage.PickLocs = (stage.Pick ?? Array.Empty<string>()).Select(code => new AssetLocation(code)).ToArray();
                }
            }
        }

        // gather steps last, they need every other step's needs first
        foreach (var objective in book.Objectives.Where(o => o.Gather != null))
        {
            string where = $"objective {objective.Id}";
            objective.GatherIds = objective.Gather!
                .Select(g => book.ResolveObjective(objective.Chapter, g, where, log))
                .OfType<string>()
                .ToArray();
            var gathered = Needs.Merge(objective.GatherIds.SelectMany(id => Needs.Of(book.ObjectivesById[id])));
            objective.Needs = (objective.Needs ?? Array.Empty<ConditionDef>()).Concat(gathered).ToArray();
            if (objective.Goal.IsEmpty)
            {
                objective.Goal = new ConditionDef { AllOf = objective.Needs.Select(n => n.WithQuantity(n.Quantity)).ToArray() };
                book.Prepare(objective.Goal, objective.Chapter, where, log);
            }
            if (objective.Needs.Length == 0) log.Warning("Handy: {0} gathers for steps that need nothing", where);
        }

        log.Notification("Handy: loaded {0} guide chapters with {1} objectives", book.Chapters.Count, book.ObjectivesById.Count);
        return book;
    }

    // made lazily the first time one of the mod's chapters asks
    private GuideDef GuideFor(ICoreClientAPI capi, string domain, ILogger log)
    {
        if (GuidesByCode.TryGetValue(domain, out var guide)) return guide;
        guide = new GuideDef();
        var asset = capi.Assets.TryGet(new AssetLocation(domain, GuideFile));
        if (asset != null)
        {
            try { guide = asset.ToObject<GuideDef>() ?? guide; }
            catch (Exception e) { log.Error("Handy: could not read {0}, using the defaults: {1}", asset.Location, e.Message); }
        }
        guide.Code = domain;
        // its own lang name, else the mod's name
        string key = guide.LangPrefix + "-name";
        guide.Name = Vintagestory.API.Config.Lang.HasTranslation(key) ? Vintagestory.API.Config.Lang.Get(key)
            : capi.ModLoader.GetMod(domain)?.Info?.Name ?? domain;
        GuidesByCode[domain] = guide;
        Guides.Add(guide);
        return guide;
    }

    // mine go by bare code, other mods' by domain:code
    private static string QualifyChapter(string domain, string code)
    {
        return domain == Core.ModId ? code : domain + ":" + code;
    }

    // "settlingin" looks in the same mod first then Handy, "othermod:chapter" points at another mod
    private string? ResolveChapter(string fromDomain, string reference, string where, ILogger log)
    {
        string? id = null;
        if (reference.Contains(':'))
        {
            var parts = reference.Split(':', 2);
            id = QualifyChapter(parts[0], parts[1]);
        }
        else if (ChaptersById.ContainsKey(QualifyChapter(fromDomain, reference)))
        {
            id = QualifyChapter(fromDomain, reference);
        }
        else if (ChaptersById.ContainsKey(reference))
        {
            id = reference;
        }

        if (id == null || !ChaptersById.ContainsKey(id))
        {
            log.Warning("Handy: {0} refers to chapter '{1}', which doesn't exist", where, reference);
            return null;
        }
        return id;
    }

    // "plant" is in the same chapter, "settlingin/armor" in another one
    private string? ResolveObjective(ChapterDef from, string reference, string where, ILogger log)
    {
        string? id;
        if (reference.Contains('/'))
        {
            int slash = reference.LastIndexOf('/');
            string? chapterId = ResolveChapter(from.Domain, reference[..slash], where, log);
            id = chapterId == null ? null : chapterId + "/" + reference[(slash + 1)..];
        }
        else
        {
            id = from.Id + "/" + reference;
        }

        if (id == null || !ObjectivesById.ContainsKey(id))
        {
            log.Warning("Handy: {0} refers to objective '{1}', which doesn't exist", where, reference);
            return null;
        }
        return id;
    }

    // needs are "have" conditions with the type left out
    private void PrepareNeeds(ConditionDef[]? needs, ChapterDef chapter, string where, ILogger log)
    {
        foreach (var need in needs ?? Array.Empty<ConditionDef>())
        {
            need.Type ??= "have";
            if (need.Type != "have") log.Warning("Handy: {0} has a need of type '{1}'; needs are things to have", where, need.Type);
            Prepare(need, chapter, where, log);
        }
    }

    private void Prepare(ConditionDef cond, ChapterDef chapter, string where, ILogger log)
    {
        // codes without a domain are the game's, same as in vanilla assets
        cond.MatchLocs = (cond.Match ?? Array.Empty<string>()).Select(m => new AssetLocation(m)).ToArray();
        cond.ContainsLocs = (cond.Contains ?? Array.Empty<string>()).Select(m => new AssetLocation(m)).ToArray();

        if (cond.AnyOf != null) foreach (var c in cond.AnyOf) Prepare(c, chapter, where, log);
        if (cond.Not != null) Prepare(cond.Not, chapter, where, log);
        if (cond.AllOf != null) foreach (var c in cond.AllOf) Prepare(c, chapter, where, log);

        switch (cond.Type)
        {
            case null:
                if (cond.AnyOf == null && cond.AllOf == null && cond.Not == null)
                    log.Warning("Handy: {0} has a condition without a type, it can never complete", where);
                break;
            case "have":
                if (cond.MatchLocs.Length == 0 && !cond.Nutrition && cond.Attribute == null)
                    log.Warning("Handy: {0} has a 'have' condition with nothing to match", where);
                break;
            case "block":
                if (cond.MatchLocs.Length == 0)
                    log.Warning("Handy: {0} has a 'block' condition with nothing to match", where);
                if (cond.Mode != "appears" && cond.Mode != "present")
                    log.Warning("Handy: {0} has a 'block' condition with unknown mode '{1}'", where, cond.Mode);
                break;
            case "objective":
                cond.ObjectiveId = cond.Code == null ? null : ResolveObjective(chapter, cond.Code, where, log);
                break;
            case "signal":
                if (string.IsNullOrEmpty(cond.Code))
                    log.Warning("Handy: {0} has a 'signal' condition without a code, it can never complete", where);
                break;
            case "player":
                if (!PlayerStats.Known(cond.Stat))
                    log.Warning("Handy: {0} has a 'player' condition with unknown stat '{1}', it can never complete", where, cond.Stat);
                if (cond.Below == null && cond.Above == null)
                    log.Warning("Handy: {0} has a 'player' condition without below or above", where);
                break;
            case "entity":
                if (cond.MatchLocs.Length == 0)
                    log.Warning("Handy: {0} has an 'entity' condition with nothing to match", where);
                break;
            case "world":
                if (!WorldState.Known(cond.Is))
                    log.Warning("Handy: {0} has a 'world' condition with unknown is '{1}', it can never complete", where, cond.Is);
                break;
            case "room":
            case "manual":
                break;
            default:
                log.Warning("Handy: {0} has a condition of unknown type '{1}', it can never complete", where, cond.Type);
                break;
        }
    }
}
