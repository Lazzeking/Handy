using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Handy.Guide;

// checks the objectives against what the player has and where they are, and keeps their progress
public class GuideTracker
{
    private const int TickMs = 1000;
    // blocks and rooms every other tick, the inventory every tick
    private const int WorldCheckEvery = 2;
    private const int ScanStepMs = 100;
    private static readonly string[] InventoryNames =
    {
        GlobalConstants.hotBarInvClassName,
        GlobalConstants.backpackInvClassName,
        GlobalConstants.characterInvClassName,
        GlobalConstants.mousecursorInvClassName,
    };

    private readonly ICoreClientAPI capi;
    private readonly HandyConfig config;
    private readonly ILogger log;
    private readonly BlockScanner scanner;
    private readonly RoomRegistry? rooms;
    private GuideProgressStore? store;
    private long tickListener, scanListener;
    private int tickCount;
    // looked up once per world check
    private Room? room;
    private bool roomLooked;
    // so the guide only redraws when a shown count actually changes
    private int countsSignature;

    public GuideBook Book { get; }
    public GuideProgress Progress => store?.Progress ?? new GuideProgress();

    // null outside a closed room or when nothing needs it
    public CellarInfo? Cellar { get; private set; }

    public event Action? Changed;
    // for the event bus, never fired for stuff already done or open when the player joined
    public event Action<ObjectiveDef>? ObjectiveDone;
    public event Action<ChapterDef>? ChapterOpened;
    private readonly List<ObjectiveDef> doneThisCheck = new();
    private readonly List<ChapterDef> openedThisCheck = new();
    private bool checking, checkAgain;

    /* world stage results are kept for the in-between checks that only look at the inventory */
    private readonly Dictionary<string, int> stageOf = new();
    /* placing the thing takes it out of the inventory before the block scan spots it (up to about 3s), so a stage
       holds this long before going back, otherwise "place" flips back to "craft" for a moment */
    private const long StageBackMs = 4000;
    private readonly Dictionary<string, long> stageDroppedAt = new();
    private readonly Dictionary<ConditionDef, bool> stageWorldResults = new();
    // open when the player died, respawning fills every stat back up and that's not fixing anything
    private readonly HashSet<ObjectiveDef> openAtDeath = new();
    private bool wasDead;
    private readonly ToolWear toolWear = new();
    public const string Died = "handy:died";

    public int Stage(ObjectiveDef objective) => stageOf.TryGetValue(objective.Id, out int stage) ? stage : 0;

    // the recipe picker highlight for whatever stage the panel shows now
    public AssetLocation[] PickTargets()
    {
        var objective = NowObjective();
        var stages = objective?.Stages;
        if (objective == null || stages == null || stages.Length == 0) return Array.Empty<AssetLocation>();
        return stages[Math.Clamp(Stage(objective), 0, stages.Length - 1)].PickLocs;
    }

    public GuideTracker(ICoreClientAPI capi, GuideBook book, HandyConfig config, ILogger log)
    {
        this.capi = capi;
        this.config = config;
        this.log = log;
        Book = book;
        scanner = new BlockScanner(capi.World, BlockConditions(includeDone: true));
        rooms = capi.ModLoader.GetModSystem<RoomRegistry>();
        if (rooms == null) log.Warning("Handy: the game's room registry isn't loaded, room objectives can't complete");
    }

    public void Start()
    {
        var player = capi.World.Player;
        store = new GuideProgressStore(capi.World.SavegameIdentifier, player.PlayerUID, log);
        store.Load();
        // chapters already open on join never show their notice
        foreach (var chapter in Book.Chapters.Where(IsChapterOpen)) Progress.Opened.Add(chapter.Id);
        // a guide is only news to someone who was here before it, on a first join everything is new anyway
        foreach (var guide in Book.Guides)
        {
            if (Progress.GuidesSeen.Add(guide.Code) && Progress.Joined) NewGuides.Add(guide);
        }
        if (NewGuides.Count > 0) store.Dirty = true;
        tickListener = capi.Event.RegisterGameTickListener(OnTick, TickMs);
        scanListener = capi.Event.RegisterGameTickListener(_ => ScanStep(), ScanStepMs);
    }

    private void ScanStep()
    {
        var pos = capi.World.Player?.Entity?.Pos.AsBlockPos;
        if (pos == null) return;
        using (Perf.Time("block scan step")) scanner.Step(pos);
    }

    public void Stop()
    {
        if (tickListener != 0) capi.Event.UnregisterGameTickListener(tickListener);
        if (scanListener != 0) capi.Event.UnregisterGameTickListener(scanListener);
        tickListener = scanListener = 0;
        store?.Save();
    }

    public bool IsDone(string objectiveId)
    {
        if (Progress.Completed.ContainsKey(objectiveId)) return true;
        // a step being redone isn't done, even in a skipped chapter
        if (Progress.Redo.ContainsKey(objectiveId)) return false;
        return Book.ObjectivesById.TryGetValue(objectiveId, out var objective) && Progress.Skipped.Contains(objective.Chapter.Id);
    }

    public bool IsDone(ObjectiveDef objective) => IsDone(objective.Id);

    // unfinished required steps shown at once per chapter, optional ones show up once the player reaches them
    public const int RevealAhead = 1;
    public const int RecentlyDoneMs = 6000;

    // only steps the player could see when they got done, newest last
    public readonly List<(ObjectiveDef objective, long doneAtMs)> RecentlyDone = new();

    // up to RevealAhead required ones plus any optional ones in between
    public List<ObjectiveDef> RevealedPending(ChapterDef chapter)
    {
        var list = new List<ObjectiveDef>();
        int required = 0;
        foreach (var objective in chapter.Objectives)
        {
            if (IsDone(objective) || IsHidden(objective)) continue;
            if (required >= RevealAhead) break;
            list.Add(objective);
            if (!objective.Optional) required++;
        }
        return list;
    }

    // done steps always show, unfinished ones once revealed, nothing from an unopened chapter
    public bool IsRevealed(ObjectiveDef objective)
    {
        if (!IsChapterOpen(objective.Chapter)) return false;
        return IsDone(objective) || RevealedPending(objective.Chapter).Contains(objective);
    }

    /* first open chapter with anything left (optional steps too), so a freshly opened chapter waits its turn
       instead of barging in while the one before still has steps */
    public ChapterDef? CurrentChapter()
    {
        return Book.Chapters.FirstOrDefault(c => IsChapterOpen(c) && !Progress.Skipped.Contains(c.Id) && HasStepsLeft(c));
    }

    // steps in a turned off guide count as done here, so other guides don't get stuck waiting on them
    public bool IsAvailable(ObjectiveDef objective) => objective.RequiresIds.All(id => IsDone(id) || InGuideOff(id));

    // turned off guides aren't shown or checked, and pick up where they were when turned back on
    public bool IsGuideOn(GuideDef guide) => !Progress.GuidesOff.Contains(guide.Code);
    public bool IsChapterOn(ChapterDef chapter) => IsGuideOn(chapter.Guide);

    private bool InGuideOff(string objectiveId) =>
        Book.ObjectivesById.TryGetValue(objectiveId, out var objective) && !IsChapterOn(objective.Chapter);

    // guides that turned up since last time (a mod added to the world), announced once
    public readonly List<GuideDef> NewGuides = new();

    public void SetGuideOn(GuideDef guide, bool on)
    {
        if (on == IsGuideOn(guide)) return;
        if (on)
        {
            Progress.GuidesOff.Remove(guide.Code);
            // stuff that opened while it was off opens quietly, not as a burst of "new chapter" notices
            foreach (var chapter in Book.Chapters.Where(c => c.Guide == guide && IsChapterOpen(c))) Progress.Opened.Add(chapter.Id);
        }
        else
        {
            Progress.GuidesOff.Add(guide.Code);
            if (Progress.Followed != null && FollowsInto(guide)) Progress.Followed = null;
        }
        SaveSoon();
        Check(false);
        Changed?.Invoke();
    }

    private bool FollowsInto(GuideDef guide) =>
        Progress.Followed == GuideFollowPrefix + guide.Code
        || (Book.ObjectivesById.TryGetValue(Progress.Followed!, out var objective) && objective.Chapter.Guide == guide)
        || (Book.ChaptersById.TryGetValue(Progress.Followed!, out var chapter) && chapter.Guide == guide);

    // a chapter in a guide that's off is never open, and nothing waits on one either
    public bool IsChapterOpen(ChapterDef chapter)
    {
        if (!IsChapterOn(chapter)) return false;
        // a chapter of nothing but steps that haven't happened yet waits for the first one
        if (chapter.Objectives.All(IsHidden)) return false;
        // a hidden key step that hasn't happened yet doesn't hold up the next chapter
        if (Progress.Opened.Contains(chapter.Id)) return true;
        return chapter.RequiresIds.All(id =>
        {
            var required = Book.ChaptersById[id];
            return Progress.Skipped.Contains(id) || !IsChapterOn(required) || required.Objectives.Where(o => o.IsKey && !IsHidden(o)).All(IsDone);
        });
    }

    // step id, chapter id, or null to follow along automatically
    public string? Followed => Progress.Followed;

    public void Follow(string? id)
    {
        Progress.Followed = id;
        SaveSoon();
    }

    // the followed chapter (or the followed step's, or the followed guide's current one), else the current one
    public ChapterDef? FollowedChapter()
    {
        if (Progress.Followed != null)
        {
            if (Book.ObjectivesById.TryGetValue(Progress.Followed, out var objective) && IsChapterOpen(objective.Chapter)) return objective.Chapter;
            if (Book.ChaptersById.TryGetValue(Progress.Followed, out var chapter) && IsChapterOpen(chapter)) return chapter;
            if (FollowedGuide() is { } guide && CurrentChapter(guide) is { } inGuide) return inGuide;
        }
        return CurrentChapter();
    }

    // following a whole guide keeps the panel on its current chapter until the player picks something else
    private const string GuideFollowPrefix = "guide:";
    public void FollowGuide(GuideDef guide) => Follow(GuideFollowPrefix + guide.Code);

    public GuideDef? FollowedGuide() =>
        Progress.Followed != null && Progress.Followed.StartsWith(GuideFollowPrefix)
        && Book.GuidesByCode.TryGetValue(Progress.Followed[GuideFollowPrefix.Length..], out var guide) && IsGuideOn(guide) ? guide : null;

    public ChapterDef? CurrentChapter(GuideDef guide) =>
        Book.Chapters.FirstOrDefault(c => c.Guide == guide && IsChapterOpen(c) && !Progress.Skipped.Contains(c.Id) && HasStepsLeft(c));

    // the "Now" step, the followed one, else the next required step of the followed chapter, else the next optional one
    public ObjectiveDef? NowObjective()
    {
        var followed = FollowedObjective();
        if (followed != null) return followed;
        var chapter = FollowedChapter();
        if (chapter == null) return null;
        var revealed = RevealedPending(chapter);
        return revealed.FirstOrDefault(o => !o.Optional) ?? revealed.FirstOrDefault();
    }

    public void MarkDirty()
    {
        if (store != null) store.Dirty = true;
    }

    public ObjectiveDef? FollowedObjective()
    {
        if (Progress.Followed == null || !Book.ObjectivesById.TryGetValue(Progress.Followed, out var objective)) return null;
        return IsDone(objective) || !IsRevealed(objective) ? null : objective;
    }

    public bool CanMarkDone(ObjectiveDef objective)
    {
        return !IsDone(objective) && IsAvailable(objective) && HasManual(objective.Goal);
    }

    public void MarkDone(ObjectiveDef objective)
    {
        if (!CanMarkDone(objective)) return;
        Progress.Manual.Add(objective.Id);
        Check(false);
    }

    // another mod says something happened, ticks "signal" conditions with that code
    public void Signal(string code)
    {
        if (store == null || string.IsNullOrEmpty(code)) return;
        Progress.Signals[code] = Progress.Signals.GetValueOrDefault(code) + 1;
        if (store != null) store.Dirty = true;
        Check(false);
    }

    // OriginalDay for a redo of a step that was only done because its chapter was skipped
    private const double SkippedDay = -1;

    public bool IsRedoing(ObjectiveDef objective) => Progress.Redo.ContainsKey(objective.Id);

    // only ticks for something done from now on, and the panel follows it until then
    public void Redo(ObjectiveDef objective)
    {
        // steps in a skipped chapter count as done without ever being completed, those can be redone too
        if (!Progress.Completed.TryGetValue(objective.Id, out double day))
        {
            if (!IsDone(objective)) return;
            day = SkippedDay;
        }
        var state = new RedoState { OriginalDay = day, PreviousFollowed = Progress.Followed };
        Progress.Completed.Remove(objective.Id);
        Progress.Manual.Remove(objective.Id);
        Progress.Redo[objective.Id] = state;
        RecentlyDone.RemoveAll(r => r.objective == objective);
        // snapshot what the player has now so it doesn't count
        Evaluate(objective.Goal, objective, OwnStacks(), false, state, "c");
        Progress.Followed = objective.Id;
        SaveSoon();
    }

    // for players who already know it, done right now without doing it, redo still works after
    public void MarkKnown(ObjectiveDef objective)
    {
        if (IsDone(objective)) return;
        Progress.Redo.Remove(objective.Id);
        Progress.Completed[objective.Id] = Math.Round(capi.World.Calendar.TotalDays, 2);
        if (Progress.Followed == objective.Id) Progress.Followed = objective.Chapter.Id;
        SaveSoon();
        Check(false);
    }

    // back to done, as it was before
    public void CancelRedo(ObjectiveDef objective)
    {
        if (!Progress.Redo.TryGetValue(objective.Id, out var state)) return;
        Progress.Redo.Remove(objective.Id);
        if (state.OriginalDay != SkippedDay) Progress.Completed[objective.Id] = state.OriginalDay;
        if (Progress.Followed == objective.Id) Progress.Followed = state.PreviousFollowed;
        SaveSoon();
    }

    public void SetSkipped(ChapterDef chapter, bool skipped)
    {
        if (skipped) Progress.Skipped.Add(chapter.Id);
        else Progress.Skipped.Remove(chapter.Id);
        SaveSoon();
        Check(false);
    }

    public (int have, int need)? ProgressCount(ObjectiveDef objective)
    {
        var counted = CountedBy(objective);
        if (counted == null) return null;
        return (CountItems(counted, OwnStacks()), counted.Quantity);
    }

    // what a step's "2/3" counts, its goal when that's having several of something
    private static ConditionDef? CountedBy(ObjectiveDef objective)
    {
        var goal = objective.Goal;
        return goal.Type == "have" && goal.Quantity > 1 ? goal : null;
    }

    public List<(ConditionDef need, int have)> Needs(ObjectiveDef objective) => Counted(AllNeeds(objective));

    /* before the first stage it's everything the step takes so the player gathers it all up front, once working
       it's only what the current stage takes (if it went missing) */
    public List<(ConditionDef need, int have)> MissingNeeds(ObjectiveDef objective)
    {
        if (IsDone(objective)) return new();
        var stages = objective.Stages;
        int stage = Stage(objective);
        // drop the materials before starting and the panel asks again
        bool starting = stage == 0;
        IEnumerable<ConditionDef> needs = starting
            ? AllNeeds(objective)
            : stages == null || stages.Length == 0 ? Array.Empty<ConditionDef>() : Guide.Needs.Merge(stages[Math.Clamp(stage, 0, stages.Length - 1)].Needs ?? Array.Empty<ConditionDef>());
        return Counted(needs).Where(n => n.have < Math.Max(1, n.need.Quantity)).ToList();
    }

    private static IEnumerable<ConditionDef> AllNeeds(ObjectiveDef objective) => Guide.Needs.Of(objective);

    public int CountKind(ConditionDef need, CollectibleObject kind)
    {
        var one = need.WithQuantity(need.Quantity);
        one.SameKind = false;
        one.MatchLocs = new[] { kind.Code };
        one.Attribute = null;
        return CountItems(one, OwnStacks());
    }

    private List<(ConditionDef need, int have)> Counted(IEnumerable<ConditionDef> needs)
    {
        var stacks = OwnStacks();
        return needs.Select(n => (n, CountItems(n, stacks))).ToList();
    }

    // a hash of every shown count (needs always, goal counts when shown), so doing it every tick builds no strings
    private int CountsSignature(List<ItemStack> stacks)
    {
        bool counts = config.ShowProgressCounts;
        var hash = new HashCode();
        foreach (var objective in Book.Objectives)
        {
            if (IsDone(objective)) continue;
            if (counts && CountedBy(objective) is { } counted) hash.Add(CountItems(counted, stacks));
            foreach (var need in AllNeeds(objective)) hash.Add(CountItems(need, stacks));
            // keeps "1, 23" apart from "12, 3"
            hash.Add(-1);
        }
        return hash.ToHashCode();
    }

    private void SaveSoon()
    {
        if (store != null) store.Dirty = true;
        Changed?.Invoke();
    }

    private void OnTick(float dt)
    {
        tickCount++;
        Check(tickCount % WorldCheckEvery == 0);
        store?.Save();
    }

    // a mod reacting to one of my events may signal right back, so that check waits for this one to finish
    private void Check(bool lookAtWorld)
    {
        if (checking)
        {
            checkAgain = true;
            return;
        }
        checking = true;
        try
        {
            using (Perf.Time(lookAtWorld ? "check with world" : "check")) CheckOnce(lookAtWorld);
            for (int i = 0; i < 5 && checkAgain; i++)
            {
                checkAgain = false;
                CheckOnce(false);
            }
        }
        finally
        {
            checking = false;
            checkAgain = false;
        }
    }

    private void CheckOnce(bool lookAtWorld)
    {
        var player = capi.World.Player;
        if (player?.Entity == null || store == null) return;

        roomLooked = false;
        room = null;
        bool changed = false;

        if (lookAtWorld)
        {
            // the scanner chews through these in the background, what it found so far is read below
            scanner.SetWanted(BlockConditions(includeDone: false));
            changed |= UpdateCellar();
        }

        if (!player.Entity.Alive)
        {
            foreach (var objective in Book.Objectives)
            {
                if (!IsDone(objective)) openAtDeath.Add(objective);
            }
            if (!wasDead)
            {
                // where the stuff got dropped, kept with the progress so a relog doesn't lose it
                var pos = player.Entity.Pos;
                Progress.DeathPos = new[] { pos.X, pos.Y, pos.Z };
                Progress.Signals[Died] = Progress.Signals.GetValueOrDefault(Died) + 1;
                store.Dirty = true;
            }
        }
        wasDead = !player.Entity.Alive;

        var stacks = OwnStacks();
        toolWear.Update(stacks);
        WantsBagSlot = ComputeWantsBagSlot(stacks);
        changed |= RevealSteps(stacks, lookAtWorld);
        long now = capi.ElapsedMilliseconds;
        int recentBefore = RecentlyDone.Count;
        RecentlyDone.RemoveAll(r => now - r.doneAtMs > RecentlyDoneMs);
        changed |= RecentlyDone.Count != recentBefore;
        // only announce steps the player could already see, finishing a hidden one mustn't spoil it
        var revealedBefore = new HashSet<ObjectiveDef>();
        foreach (var chapter in Book.Chapters)
        {
            if (IsChapterOpen(chapter)) revealedBefore.UnionWith(RevealedPending(chapter));
        }

        // finishing one can complete another that waits on it, so go round a few times
        for (int pass = 0; pass < 5; pass++)
        {
            bool any = false;
            foreach (var objective in Book.Objectives)
            {
                if (IsDone(objective) || IsHidden(objective) || !IsAvailable(objective) || !IsChapterOn(objective.Chapter)) continue;
                Progress.Redo.TryGetValue(objective.Id, out var redo);
                if (!Evaluate(objective.Goal, objective, stacks, lookAtWorld, redo, "c")) continue;
                Progress.Completed[objective.Id] = Math.Round(capi.World.Calendar.TotalDays, 2);
                doneThisCheck.Add(objective);
                if (revealedBefore.Contains(objective)) RecentlyDone.Add((objective, now));
                if (redo != null)
                {
                    // done again, back to whatever the panel followed before
                    Progress.Redo.Remove(objective.Id);
                    if (Progress.Followed == objective.Id) Progress.Followed = redo.PreviousFollowed;
                }
                // a finished followed step hands over to its chapter
                else if (Progress.Followed == objective.Id) Progress.Followed = objective.Chapter.Id;
                any = true;
            }
            if (!any) break;
            changed = true;
        }

        if (changed && store != null) store.Dirty = true;
        bool announced = AnnounceOpenedChapters();
        changed |= announced;
        changed |= MoveFollowOn();
        // one sound per check, a new chapter beats a finished step
        if (announced) capi.Gui.PlaySound(new AssetLocation(VanillaRefs.ChapterOpenedSound), false, 0.7f);
        else if (RecentlyDone.Any(r => r.doneAtMs == now)) capi.Gui.PlaySound(new AssetLocation(VanillaRefs.StepDoneSound), false, 0.6f);

        changed |= UpdateStages(stacks, lookAtWorld);

        int counts = CountsSignature(stacks);
        changed |= counts != countsSignature;
        countsSignature = counts;

        if (lookAtWorld) scanner.ClearAppeared();

        if (changed) Changed?.Invoke();
        FireEvents();
    }

    private void FireEvents()
    {
        var done = doneThisCheck.ToArray();
        var opened = openedThisCheck.ToArray();
        doneThisCheck.Clear();
        openedThisCheck.Clear();
        foreach (var objective in done) Safely(() => ObjectiveDone?.Invoke(objective));
        foreach (var chapter in opened) Safely(() => ChapterOpened?.Invoke(chapter));
    }

    // someone else's listener throwing mustn't break the guide
    private void Safely(Action action)
    {
        try { action(); }
        catch (Exception e) { log.Error("Handy: an event bus listener failed: {0}", e); }
    }

    // a finished followed chapter hands over to the next open one with steps left, true when it moved
    private bool MoveFollowOn()
    {
        if (Progress.Followed == null || !Book.ChaptersById.TryGetValue(Progress.Followed, out var chapter)) return false;
        if (HasStepsLeft(chapter)) return false;

        // stay in the same guide, someone following a mod's chapters shouldn't get bounced to another one
        int index = Book.Chapters.IndexOf(chapter);
        var next = Book.Chapters.Skip(index + 1).FirstOrDefault(c =>
            c.Guide == chapter.Guide && IsChapterOpen(c) && !Progress.Skipped.Contains(c.Id) && HasStepsLeft(c));
        // nothing open there yet, so follow the guide itself and pick up its next chapter once it opens
        Progress.Followed = next?.Id ?? GuideFollowPrefix + chapter.Guide.Code;
        if (store != null) store.Dirty = true;
        return true;
    }

    private bool HasStepsLeft(ChapterDef chapter) => chapter.Objectives.Any(o => !IsDone(o) && !IsHidden(o));

    // a revealWhen step that hasn't happened to the player yet
    public bool IsHidden(ObjectiveDef objective) =>
        objective.RevealWhen != null && !Progress.Revealed.Contains(objective.Id) && !IsDone(objective);

    /* a step in a chapter that's already open gets its own notice, one in a closed chapter opens it and that notice
       covers it */
    private bool RevealSteps(List<ItemStack> stacks, bool lookAtWorld)
    {
        bool any = false;
        foreach (var objective in Book.Objectives)
        {
            if (!IsHidden(objective) || !IsChapterOn(objective.Chapter)) continue;
            if (!Evaluate(objective.RevealWhen!, objective, stacks, lookAtWorld, null, "reveal")) continue;
            Progress.Revealed.Add(objective.Id);
            if (store != null) store.Dirty = true;
            any = true;
            if (Progress.Opened.Contains(objective.Chapter.Id))
            {
                capi.TriggerIngameDiscovery(this, "handy-step", Lang.Get("handy:step-revealed", Lang.Get(objective.LangPrefix + "-title")));
                capi.Gui.PlaySound(new AssetLocation(VanillaRefs.ChapterOpenedSound), false, 0.7f);
            }
        }
        return any;
    }

    private bool AnnounceOpenedChapters()
    {
        bool any = false;
        foreach (var chapter in Book.Chapters)
        {
            if (Progress.Opened.Contains(chapter.Id) || !IsChapterOpen(chapter)) continue;
            Progress.Opened.Add(chapter.Id);
            if (store != null) store.Dirty = true;
            any = true;
            openedThisCheck.Add(chapter);
            capi.TriggerIngameDiscovery(this, "handy-chapter", Lang.Get("handy:chapter-opened", Lang.Get(chapter.LangPrefix + "-title")));
        }
        return any;
    }

    // redo is set while the step is being redone, path names the condition in the tree for its redo state
    private bool Evaluate(ConditionDef cond, ObjectiveDef objective, List<ItemStack> stacks, bool lookAtWorld, RedoState? redo, string path)
    {
        // no short circuit on purpose, so a redo notes the starting point of every child
        if (cond.AllOf != null)
        {
            bool all = true;
            for (int i = 0; i < cond.AllOf.Length; i++) all &= Evaluate(cond.AllOf[i], objective, stacks, lookAtWorld, redo, path + ".a" + i);
            if (!all) return false;
        }
        if (cond.Not != null)
        {
            // not looking at the world this time means not knowing, which mustn't read as "not there"
            if (LooksAtWorld(cond.Not) && !lookAtWorld) return false;
            if (Evaluate(cond.Not, objective, stacks, lookAtWorld, null, path + ".n")) return false;
        }
        if (cond.AnyOf != null)
        {
            bool any = false;
            for (int i = 0; i < cond.AnyOf.Length; i++) any |= Evaluate(cond.AnyOf[i], objective, stacks, lookAtWorld, redo, path + ".o" + i);
            if (!any) return false;
        }

        switch (cond.Type)
        {
            case null:
                return cond.AllOf != null || cond.AnyOf != null || cond.Not != null;
            case "have":
            {
                int count = CountItems(cond, stacks);
                if (redo == null) return count >= Math.Max(1, cond.Quantity);
                // that many more than the fewest held since the redo started
                int lowest = redo.Have.TryGetValue(path, out int seen) ? Math.Min(seen, count) : count;
                redo.Have[path] = lowest;
                return count - lowest >= Math.Max(1, cond.Quantity);
            }
            case "block":
                if (!lookAtWorld) return false;
                if (cond.Mode != "present") return scanner.Appeared(cond);
                return Edge(scanner.Present(cond));
            case "room":
                if (!lookAtWorld) return false;
                return Edge(RoomMatches(cond));
            case "entity":
                if (!lookAtWorld) return false;
                return Edge(EntityNear(cond));
            case "world":
                return Edge(WorldState.Is(capi, cond.Is));
            case "manual":
                return Progress.Manual.Contains(objective.Id);
            case "signal":
            {
                int count = cond.Code == null ? 0 : Progress.Signals.GetValueOrDefault(cond.Code);
                if (redo == null) return count > 0;
                // needs a signal sent after the redo started
                int before = redo.Have.TryGetValue(path, out int seen) ? seen : count;
                redo.Have[path] = before;
                return count > before;
            }
            case "player":
            {
                float? value = cond.Stat switch
                {
                    PlayerStats.WornTools => toolWear.Count,
                    PlayerStats.DeathDistance => DeathDistance(),
                    _ => PlayerStats.Get(capi, cond.Stat)
                };
                bool holds = value != null && (cond.Below == null || value < cond.Below) && (cond.Above == null || value > cond.Above);
                // after a death the goal has to slip and come back for real, not just respawn met
                if (path.StartsWith('c') && openAtDeath.Contains(objective))
                {
                    if (!holds && capi.World.Player?.Entity?.Alive == true) openAtDeath.Remove(objective);
                    return false;
                }
                return Edge(holds);
            }
            case "objective":
                // a redo has to be done for real, not via some other step that's already done
                return redo == null && cond.ObjectiveId != null && IsDone(cond.ObjectiveId);
            default:
                return false;
        }

        /* stuff that's just true right now (standing in a room, a block nearby) only counts for a redo once it's been
           false since the redo started, otherwise redoing would be a bit pointless */
        bool Edge(bool result)
        {
            if (redo == null || redo.Armed.Contains(path)) return result;
            if (!result) redo.Armed.Add(path);
            return false;
        }
    }

    // blocks to where the player last died, null if they never did
    private float? DeathDistance()
    {
        var at = Progress.DeathPos;
        var pos = capi.World.Player?.Entity?.Pos;
        if (at == null || at.Length != 3 || pos == null) return null;
        return (float)Math.Sqrt(pos.SquareDistanceTo(at[0], at[1], at[2]));
    }

    // something alive with a matching code within the radius, the client already has every loaded entity so it's a
    // short list to walk
    private bool EntityNear(ConditionDef cond)
    {
        var entity = capi.World.Player?.Entity;
        if (entity == null) return false;
        var found = capi.World.GetEntitiesAround(entity.Pos.XYZ, cond.Radius, cond.Radius,
            e => e != entity && e.Alive && Matching.CodeMatches(cond.MatchLocs, e.Code));
        return found.Length > 0;
    }

    private int CountItems(ConditionDef cond, List<ItemStack> stacks, bool anywhere = false)
    {
        if (cond.Slot == "bag" && !anywhere) stacks = BagStacks();
        int count = 0;
        // the most held of any single item type
        var perKind = cond.SameKind ? new Dictionary<AssetLocation, int>() : null;
        foreach (var stack in stacks)
        {
            if (cond.MatchLocs.Length > 0 && !Matching.CodeMatches(cond.MatchLocs, stack.Collectible.Code)) continue;
            if (cond.Attribute != null && stack.Collectible.Attributes?[cond.Attribute].AsBool() != true) continue;
            if (cond.Nutrition && stack.Collectible.GetNutritionProperties(capi.World, stack, capi.World.Player.Entity) == null) continue;
            if (cond.Attributes != null && !Matching.AttributesMatch(cond.Attributes, stack.Attributes)) continue;
            if (perKind != null) perKind[stack.Collectible.Code] = perKind.GetValueOrDefault(stack.Collectible.Code) + stack.StackSize;
            else count += stack.StackSize;
        }
        return perKind != null ? perKind.Values.DefaultIfEmpty(0).Max() : count;
    }

    private List<ItemStack> BagStacks()
    {
        var stacks = new List<ItemStack>();
        var inventory = capi.World.Player?.InventoryManager?.GetOwnInventory(GlobalConstants.backpackInvClassName);
        if (inventory == null) return stacks;
        foreach (var slot in inventory)
        {
            if (slot is ItemSlotBackpack && slot.Itemstack?.Collectible != null) stacks.Add(slot.Itemstack);
        }
        return stacks;
    }

    // the step wants something worn in a bag slot and the player has it elsewhere, so the empty bag slots glow
    public bool WantsBagSlot { get; private set; }

    private bool ComputeWantsBagSlot(List<ItemStack> stacks)
    {
        var goal = NowObjective()?.Goal;
        if (goal?.Slot != "bag") return false;
        return CountItems(goal, stacks, anywhere: true) > CountItems(goal, stacks);
    }

    private List<ItemStack> OwnStacks()
    {
        var stacks = new List<ItemStack>();
        var inventories = capi.World.Player?.InventoryManager;
        if (inventories == null) return stacks;
        foreach (string name in InventoryNames)
        {
            var inventory = inventories.GetOwnInventory(name);
            if (inventory == null) continue;
            foreach (var slot in inventory)
            {
                if (slot?.Itemstack?.Collectible != null) stacks.Add(slot.Itemstack);
            }
        }

        /* stuff in the crafting grid still counts (a blade put there to make a knife), except the last slot, which is
           the output preview and doesn't exist yet */
        var grid = inventories.GetOwnInventory(GlobalConstants.craftingInvClassName);
        if (grid != null)
        {
            for (int i = 0; i < grid.Count - 1; i++)
            {
                var stack = grid[i]?.Itemstack;
                if (stack?.Collectible != null) stacks.Add(stack);
            }
        }
        return stacks;
    }

    private Room? CurrentRoom()
    {
        if (roomLooked) return room;
        roomLooked = true;
        var entity = capi.World.Player?.Entity;
        room = entity == null ? null : rooms?.GetRoomForPosition(entity.Pos.AsBlockPos);
        return room;
    }

    private bool RoomMatches(ConditionDef cond)
    {
        if (cond.Lenient) return ShelterCheck.IsSheltered(capi);
        var current = CurrentRoom();
        if (current == null) return false;
        if (cond.Enclosed && current.ExitCount > 0) return false;
        if (cond.CellarQuality != null && CellarInfo.From(current).Quality < cond.CellarQuality) return false;
        if (cond.ContainsLocs.Length > 0 && !RoomContains(current, cond.ContainsLocs)) return false;
        return true;
    }

    private bool RoomContains(Room current, AssetLocation[] codes)
    {
        var accessor = capi.World.BlockAccessor;
        var location = current.Location;
        var pos = new BlockPos(capi.World.Player.Entity.Pos.AsBlockPos.dimension);
        for (int x = location.X1; x <= location.X2; x++)
        for (int y = location.Y1; y <= location.Y2; y++)
        for (int z = location.Z1; z <= location.Z2; z++)
        {
            pos.Set(x, y, z);
            if (!current.Contains(pos)) continue;
            if (Matching.CodeMatches(codes, accessor.GetBlock(pos).Code)) return true;
        }
        return false;
    }

    // true when the readout changed
    private bool UpdateCellar()
    {
        CellarInfo? cellar = null;
        if (WantsCellarReadout())
        {
            var current = CurrentRoom();
            // vanilla finds a "room" even outdoors (openings, mostly sky), so only closed or mostly covered ones count,
            // like a cellar with its door still open
            if (current != null && (current.ExitCount == 0 || current.SkylightCount < current.NonSkylightCount))
                cellar = CellarInfo.From(current);
        }

        bool changed = Describe(cellar) != Describe(Cellar);
        Cellar = cellar;
        return changed;
    }

    private bool WantsCellarReadout()
    {
        if (config.CellarReadoutAlways) return true;
        return Book.Objectives.Any(o => o.Readout == "cellar" && !IsDone(o));
    }

    private static string Describe(CellarInfo? cellar)
    {
        if (cellar == null) return "";
        return (int)(cellar.Quality * 100) + "|" + string.Join("|", cellar.Problems.Select(p => p.key + string.Join(",", p.args)));
    }

    // true when any stage changed
    private bool UpdateStages(List<ItemStack> stacks, bool lookAtWorld)
    {
        bool changed = false;
        foreach (var objective in Book.Objectives)
        {
            if (objective.Stages == null || objective.Stages.Length == 0 || !IsChapterOn(objective.Chapter)) continue;
            int stage = 0;
            if (!IsDone(objective))
            {
                for (int i = objective.Stages.Length - 1; i > 0; i--)
                {
                    var cond = objective.Stages[i].When;
                    if (cond != null && StageHolds(cond, objective, stacks, lookAtWorld)) { stage = i; break; }
                }
            }
            int was = Stage(objective);
            if (stage < was && !IsDone(objective))
            {
                long now = capi.ElapsedMilliseconds;
                if (!stageDroppedAt.TryGetValue(objective.Id, out long since)) stageDroppedAt[objective.Id] = since = now;
                if (now - since < StageBackMs) continue;
            }
            stageDroppedAt.Remove(objective.Id);
            if (was != stage) changed = true;
            stageOf[objective.Id] = stage;
        }
        return changed;
    }

    private bool StageHolds(ConditionDef cond, ObjectiveDef objective, List<ItemStack> stacks, bool lookAtWorld)
    {
        if (!LooksAtWorld(cond)) return Evaluate(cond, objective, stacks, false, null, "stage");
        if (lookAtWorld) stageWorldResults[cond] = Evaluate(cond, objective, stacks, true, null, "stage");
        return stageWorldResults.TryGetValue(cond, out bool result) && result;
    }

    private static bool LooksAtWorld(ConditionDef cond)
    {
        if (cond.Type is "block" or "room" or "entity") return true;
        return (cond.AnyOf?.Any(LooksAtWorld) ?? false) || (cond.AllOf?.Any(LooksAtWorld) ?? false) || (cond.Not != null && LooksAtWorld(cond.Not));
    }

    // steps that could tick now, or every step with includeDone
    private HashSet<ConditionDef> BlockConditions(bool includeDone)
    {
        var found = new HashSet<ConditionDef>();
        foreach (var objective in Book.Objectives)
        {
            if (!includeDone && (IsDone(objective) || !IsAvailable(objective) || !IsChapterOn(objective.Chapter))) continue;
            Collect(objective.Goal);
            if (objective.RevealWhen != null) Collect(objective.RevealWhen);
            foreach (var stage in objective.Stages ?? Array.Empty<StageDef>())
            {
                if (stage.When != null) Collect(stage.When);
            }
        }
        return found;

        void Collect(ConditionDef cond)
        {
            if (cond.Type == "block") found.Add(cond);
            if (cond.AnyOf != null) foreach (var c in cond.AnyOf) Collect(c);
            if (cond.Not != null) Collect(cond.Not);
            if (cond.AllOf != null) foreach (var c in cond.AllOf) Collect(c);
        }
    }

    private static bool HasManual(ConditionDef cond)
    {
        if (cond.Type == "manual") return true;
        return (cond.AnyOf?.Any(HasManual) ?? false) || (cond.AllOf?.Any(HasManual) ?? false);
    }
}
