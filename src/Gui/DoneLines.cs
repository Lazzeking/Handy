using System;
using System.Collections.Generic;
using Handy.Guide;
using Vintagestory.API.Config;

namespace Handy.Gui;

/* the line beside a just finished step, rolled once from the step's own "-done" lines plus the shared "handy:done"
   ones, so it isn't "Done" every single time and other mods can give their steps their own */
public class DoneLines : IDisposable
{
    private readonly GuideTracker tracker;
    private readonly Random random = new();
    private readonly Dictionary<string, string> lines = new();

    public DoneLines(GuideTracker tracker)
    {
        this.tracker = tracker;
        tracker.ObjectiveDone += OnObjectiveDone;
    }

    public void Dispose() => tracker.ObjectiveDone -= OnObjectiveDone;

    public string For(ObjectiveDef objective) => lines.TryGetValue(objective.Id, out var line) ? line : Lang.Get("handy:done");

    private void OnObjectiveDone(ObjectiveDef objective)
    {
        var keys = StepText.Variants(objective.LangPrefix + "-done");
        keys.AddRange(StepText.Variants("handy:done"));
        lines[objective.Id] = Lang.Get(keys[random.Next(keys.Count)]);
    }
}
