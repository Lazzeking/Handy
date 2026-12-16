using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using Handy.Guide;
using Handy.Gui;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Handy;

/* once per world load, looks up every name the guide and the mod use and logs one warning per kind for what's missing,
   so after a game update one load tells me what drifted instead of a quietly empty spot in the guide */
public static class SelfCheck
{
    public static void Run(ICoreClientAPI capi, GuideBook book, SceneLibrary scenes, ILogger log)
    {
        var watch = Stopwatch.StartNew();
        var codes = new CodeIndex(capi);
        var handbookPages = new Lazy<HashSet<string>>(() => TextPages(capi));
        var guide = new List<string>();

        foreach (var g in book.Guides)
        {
            if (g.Icon != null) CheckIcon(capi, g.Icon, "guide " + g.Code, guide);
        }
        foreach (var chapter in book.Chapters)
        {
            CheckIcon(capi, chapter.Icon, "chapter " + chapter.Id, guide);
        }

        foreach (var objective in book.Objectives)
        {
            string where = objective.Id;
            CheckIcon(capi, objective.Icon, where, guide);
            foreach (var code in objective.Examples ?? Array.Empty<string>())
                CheckExact(capi, code, where + " example", guide);
            foreach (var code in objective.RecipeUse ?? Array.Empty<string>())
                CheckExact(capi, code, where + " recipeUse", guide);
            foreach (var code in objective.Recipe ?? Array.Empty<string>())
            {
                if (!codes.AnyMatch(new AssetLocation(code), items: true, blocks: true))
                    guide.Add(where + " recipe '" + code + "'");
            }
            if (objective.Handbook != null && !HandbookPageExists(capi, objective.Handbook, handbookPages))
                guide.Add(where + " handbook page '" + objective.Handbook + "'");

            CheckCondition(objective.Goal, where, codes, guide);
            foreach (var need in objective.Needs ?? Array.Empty<ConditionDef>())
                CheckCondition(need, where, codes, guide);
            bool picks = false;
            foreach (var stage in objective.Stages ?? Array.Empty<StageDef>())
            {
                if (stage.When != null) CheckCondition(stage.When, where, codes, guide);
                foreach (var need in stage.Needs ?? Array.Empty<ConditionDef>())
                    CheckCondition(need, where, codes, guide);
                foreach (var pick in stage.PickLocs)
                {
                    picks = true;
                    if (!codes.AnyMatch(pick, items: true, blocks: true)) guide.Add(where + " pick '" + pick + "'");
                }
            }
            if (picks && scenes.For(objective) == null)
                guide.Add(where + " replay (no knapping or clay forming recipe makes what it picks)");
        }

        // a handyitem:// code that's gone would make a dead link in the tips
        foreach (var objective in book.Objectives)
        {
            string key = objective.LangPrefix + "-tips";
            if (!Lang.HasTranslation(key)) continue;
            foreach (Match match in Regex.Matches(Lang.Get(key), "handyitem://([^\"]+)"))
                CheckExact(capi, match.Groups[1].Value, objective.Id + " tip link", guide);
        }

        var vanilla = new List<string>();
        VanillaRefs.Check(capi, vanilla);
        Handywork.Vanilla.Check(capi, vanilla);
        DrifterUI.Vanilla.Check(capi, vanilla);

        if (guide.Count > 0)
        {
            log.Warning("Handy: the guide refers to things this game doesn't have "
                + "(a renamed item, or a mod that isn't installed): {0}", string.Join("; ", guide.Distinct()));
        }
        if (vanilla.Count > 0)
        {
            log.Warning("Handy: parts of the game Handy uses are gone, the features using them fall back: {0}",
                string.Join("; ", vanilla));
        }
        log.VerboseDebug("Handy: self-check took {0} ms", watch.ElapsedMilliseconds);
    }

    private static void CheckIcon(ICoreClientAPI capi, IconDef? icon, string where, List<string> problems)
    {
        if (icon == null || string.IsNullOrEmpty(icon.Code)) return;
        if (GuideIcons.Stack(capi, icon) == null) problems.Add(where + " icon '" + icon.Code + "'");
    }

    private static void CheckExact(ICoreClientAPI capi, string code, string where, List<string> problems)
    {
        if (DrifterUI.ItemIcon.StackFor(capi, code) == null) problems.Add(where + " '" + code + "'");
    }

    private static void CheckCondition(ConditionDef cond, string where, CodeIndex codes, List<string> problems)
    {
        // "block" conditions only look at blocks, "entity" ones at creatures, "have" ones at items and blocks
        bool blockOnly = cond.Type == "block", entity = cond.Type == "entity";
        foreach (var pattern in cond.MatchLocs)
        {
            bool found = entity
                ? codes.AnyMatch(pattern, items: false, blocks: false, entities: true)
                : codes.AnyMatch(pattern, items: !blockOnly, blocks: true);
            if (!found) problems.Add(where + " match '" + pattern + "'");
        }
        foreach (var pattern in cond.ContainsLocs)
        {
            if (!codes.AnyMatch(pattern, items: false, blocks: true))
                problems.Add(where + " room contains '" + pattern + "'");
        }
        foreach (var child in cond.AllOf ?? Array.Empty<ConditionDef>()) CheckCondition(child, where, codes, problems);
        foreach (var child in cond.AnyOf ?? Array.Empty<ConditionDef>()) CheckCondition(child, where, codes, problems);
        if (cond.Not != null) CheckCondition(cond.Not, where, codes, problems);
    }

    // an item/block page ("block-forge", "item-knife-flint") or a text page from config/handbook (pages a mod adds from
    // code are invisible here)
    private static bool HandbookPageExists(ICoreClientAPI capi, string pageCode, Lazy<HashSet<string>> textPages)
    {
        foreach (var (prefix, isBlock) in new[] { ("block-", true), ("item-", false) })
        {
            if (!pageCode.StartsWith(prefix)) continue;
            var location = new AssetLocation(pageCode.Substring(prefix.Length));
            if (isBlock ? capi.World.GetBlock(location) != null : capi.World.GetItem(location) != null) return true;
        }
        return textPages.Value.Contains("*") || textPages.Value.Contains(pageCode);
    }

    private static HashSet<string> TextPages(ICoreClientAPI capi)
    {
        var pages = new HashSet<string>();
        try
        {
            foreach (var page in capi.Assets.GetMany<GuiHandbookTextPage>(capi.Logger, "config/handbook").Values)
            {
                if (page?.pageCode != null) pages.Add(page.pageCode);
            }
        }
        catch (Exception)
        {
            // couldn't read them, better to report nothing than every page as missing
            pages.Add("*");
        }
        return pages;
    }

    // wildcard checks only test codes starting with the bit before the first *, instead of every pattern against
    // everything
    private class CodeIndex
    {
        private readonly ICoreClientAPI capi;
        private readonly List<AssetLocation> items = new(), blocks = new(), entities = new();
        private readonly Dictionary<(string, bool, bool, bool), bool> seen = new();

        public CodeIndex(ICoreClientAPI capi)
        {
            this.capi = capi;
            foreach (var item in capi.World.Items) if (item?.Code != null) items.Add(item.Code);
            foreach (var block in capi.World.Blocks) if (block?.Code != null) blocks.Add(block.Code);
            foreach (var type in capi.World.EntityTypes) if (type?.Code != null) entities.Add(type.Code);
        }

        public bool AnyMatch(AssetLocation pattern, bool items, bool blocks, bool entities = false)
        {
            var key = (pattern.ToString(), items, blocks, entities);
            if (seen.TryGetValue(key, out bool found)) return found;
            return seen[key] = Find(pattern, items, blocks, entities);
        }

        private bool Find(AssetLocation pattern, bool wantItems, bool wantBlocks, bool wantEntities)
        {
            bool regex = pattern.Path.StartsWith("@");
            if (!regex && !pattern.Path.Contains('*') && !pattern.Domain.Contains('*') && !wantEntities)
                return (wantItems && capi.World.GetItem(pattern) != null)
                    || (wantBlocks && capi.World.GetBlock(pattern) != null);

            int star = pattern.Path.IndexOf('*');
            string prefix = regex ? "" : pattern.Path.Substring(0, star >= 0 ? star : pattern.Path.Length);
            bool anyDomain = pattern.Domain.Contains('*');
            bool Search(List<AssetLocation> codes)
            {
                foreach (var code in codes)
                {
                    if (!anyDomain && code.Domain != pattern.Domain) continue;
                    if (!code.Path.StartsWith(prefix)) continue;
                    if (WildcardUtil.Match(pattern, code)) return true;
                }
                return false;
            }
            return (wantItems && Search(items)) || (wantBlocks && Search(blocks)) || (wantEntities && Search(entities));
        }
    }
}
