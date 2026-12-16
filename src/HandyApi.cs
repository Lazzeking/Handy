using System;
using Handy.Guide;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace Handy;

/* the API for other mods, all through the client event bus so nobody has to reference Handy and nothing breaks
   without it, how-to in docs/modding.md

   handy:signal         in   { code } or a string   ticks "signal" conditions with that code
   handy:open           in   { step } or a string   follows that step (if open) and opens the guide
   handy:query          in   { step }               fills in done, current, followed, read them right after pushing
   handy:stepdone       out  { step, chapter }      a step got done
   handy:chapteropened  out  { chapter }            a chapter opened
*/
public class HandyApi
{
    public const string Signal = "handy:signal";
    public const string Open = "handy:open";
    public const string Query = "handy:query";
    public const string StepDone = "handy:stepdone";
    public const string ChapterOpened = "handy:chapteropened";

    private readonly ICoreClientAPI capi;
    private readonly GuideTracker tracker;
    private readonly Action openGuide;
    private readonly EventBusListenerDelegate onSignal, onOpen, onQuery;

    public HandyApi(ICoreClientAPI capi, GuideTracker tracker, Action openGuide)
    {
        this.capi = capi;
        this.tracker = tracker;
        this.openGuide = openGuide;
        onSignal = (string _, ref EnumHandling _, IAttribute data) => tracker.Signal(Text(data, "code"));
        onOpen = (string _, ref EnumHandling _, IAttribute data) => OpenAt(Text(data, "step"));
        onQuery = (string _, ref EnumHandling _, IAttribute data) => Answer(data as ITreeAttribute);
        capi.Event.RegisterEventBusListener(onSignal, filterByEventName: Signal);
        capi.Event.RegisterEventBusListener(onOpen, filterByEventName: Open);
        capi.Event.RegisterEventBusListener(onQuery, filterByEventName: Query);
        tracker.ObjectiveDone += OnObjectiveDone;
        tracker.ChapterOpened += OnChapterOpened;
    }

    public void Dispose()
    {
        capi.Event.UnregisterEventBusListener(onSignal);
        capi.Event.UnregisterEventBusListener(onOpen);
        capi.Event.UnregisterEventBusListener(onQuery);
        tracker.ObjectiveDone -= OnObjectiveDone;
        tracker.ChapterOpened -= OnChapterOpened;
    }

    // takes a bare string or a tree with that key
    private static string Text(IAttribute? data, string key)
    {
        if (data is StringAttribute s) return s.value ?? "";
        return (data as ITreeAttribute)?.GetString(key) ?? "";
    }

    private void OpenAt(string step)
    {
        if (tracker.Book.ObjectivesById.TryGetValue(step, out var objective)
            && tracker.IsChapterOpen(objective.Chapter) && !tracker.IsDone(objective))
            tracker.Follow(objective.Id);
        openGuide();
    }

    private void Answer(ITreeAttribute? tree)
    {
        if (tree == null) return;
        string step = tree.GetString("step") ?? "";
        if (step != "") tree.SetBool("done", tracker.IsDone(step));
        tree.SetString("current", tracker.NowObjective()?.Id ?? "");
        tree.SetString("followed", tracker.Progress.Followed ?? "");
    }

    private void OnObjectiveDone(ObjectiveDef objective)
    {
        var tree = new TreeAttribute();
        tree.SetString("step", objective.Id);
        tree.SetString("chapter", objective.Chapter.Id);
        capi.Event.PushEvent(StepDone, tree);
    }

    private void OnChapterOpened(ChapterDef chapter)
    {
        var tree = new TreeAttribute();
        tree.SetString("chapter", chapter.Id);
        capi.Event.PushEvent(ChapterOpened, tree);
    }
}
