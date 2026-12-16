using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Handy.DrifterUI;
using Handy.Guide;
using Handy.Handywork;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace Handy.Gui;

// what a step asks right now, worded the same in the panel and on the guide page
public static class StepText
{
    // what's still missing, else the current stage, else the first tip
    public static string Now(ICoreClientAPI capi, GuideTracker tracker, ObjectiveDef objective)
    {
        var missing = tracker.MissingNeeds(objective);
        if (missing.Count > 0)
            return Lang.Get("handy:hud-gather", string.Join(", ", missing.Select(m => GuideIcons.NeedLabel(capi, m.need, m.have, k => tracker.CountKind(m.need, k)))));

        var stages = objective.Stages;
        if (stages == null || stages.Length == 0) return FirstAction(objective);
        int stage = Math.Clamp(tracker.Stage(objective), 0, stages.Length - 1);
        return Lang.Get(StageKey(objective, stages[stage].Code));
    }

    // falls back to the shared "handy:stage-chip" style key so every knapped or clay-formed item doesn't need its own
    // lines
    public static string StageKey(ObjectiveDef objective, string stageCode, string suffix = "")
    {
        string own = objective.LangPrefix + "-stage-" + stageCode + suffix;
        if (Lang.HasTranslation(own)) return own;
        string shared = objective.Chapter.Domain + ":stage-" + stageCode + suffix;
        return Lang.HasTranslation(shared) ? shared : own;
    }

    public static bool HasNow(GuideTracker tracker, ObjectiveDef objective) =>
        (objective.Stages?.Length ?? 0) > 0 || tracker.MissingNeeds(objective).Count > 0;

    // links get stripped since the panel can't be clicked, and a step with no tips just shows its goal
    private static string FirstAction(ObjectiveDef objective)
    {
        string key = objective.LangPrefix + "-tips";
        if (!Lang.HasTranslation(key)) return Lang.Get(objective.LangPrefix + "-goal");

        string text = Lang.Get(key).Split("<br>")[0];
        text = Regex.Replace(text, "</?a[^>]*>", "");
        text = Regex.Replace(text, @"^\s*\d+\.\s*", "");
        var end = Regex.Match(text, @"\.\s+(?=[A-Z<])");
        return end.Success ? text.Substring(0, end.Index + 1) : text;
    }

    // "x", "x2", "x3"... while the lang file has them, or "x1", "x2"... when there's no plain one
    public static List<string> Variants(string key)
    {
        var keys = new List<string>();
        if (Lang.HasTranslation(key)) keys.Add(key);
        for (int i = keys.Count > 0 ? 2 : 1; Lang.HasTranslation(key + i); i++) keys.Add(key + i);
        return keys;
    }
}
