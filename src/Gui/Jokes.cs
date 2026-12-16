using System;
using System.Collections.Generic;
using System.Linq;
using Handy.DrifterUI;
using Handy.Guide;
using Handy.Handywork;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Handy.Gui;

/* the odd joke, kept rare so it never gets in the way (a cheeky tip now and then, a remark when the player rushes
   steps, dies on the first day or opens the same handbook page over and over), every roll is kept so a redraw doesn't
   swap it */
public class Jokes : IDisposable
{
    private const double TipChance = 0.25;
    // only steps the player could see count as rushing, and not right after joining while the guide catches up on old
    // progress
    private const int RushCount = 3;
    private const long RushWindowMs = 20_000;
    private const long JoinGraceMs = 30_000;
    // per item, per session
    private const int HandbookRepeats = 5;

    private readonly ICoreClientAPI capi;
    private readonly GuideTracker tracker;
    private readonly HandyConfig config;
    private readonly Random random = new();

    private readonly Dictionary<string, string?> tips = new();
    private readonly List<long> recentDone = new();
    private readonly long startedMs;
#pragma warning disable CS0649 // only the test command sets it
    private bool alwaysTips;
#pragma warning restore CS0649
    private bool rushSaid;
    private readonly Dictionary<string, int> handbookOpens = new();
    private bool diedOnFirstDay;
    private long respawnListener;

    public Jokes(ICoreClientAPI capi, GuideTracker tracker, HandyConfig config)
    {
        this.capi = capi;
        this.tracker = tracker;
        this.config = config;
        startedMs = capi.ElapsedMilliseconds;
        tracker.ObjectiveDone += OnObjectiveDone;
        ItemIcon.HandbookOpened += OnHandbookOpened;
        capi.Event.PlayerDeath += OnPlayerDeath;
    }

    public void Dispose()
    {
        tracker.ObjectiveDone -= OnObjectiveDone;
        ItemIcon.HandbookOpened -= OnHandbookOpened;
        capi.Event.PlayerDeath -= OnPlayerDeath;
        if (respawnListener != 0) capi.Event.UnregisterGameTickListener(respawnListener);
        respawnListener = 0;
    }

    // a step can have several ("<step>-joke", "<step>-joke2" and so on)
    public string? Tip(ObjectiveDef objective)
    {
        if (!config.Jokes) return null;
        if (tips.TryGetValue(objective.Id, out var tip)) return tip;
        var keys = StepText.Variants(objective.LangPrefix + "-joke");
        tip = keys.Count > 0 && (alwaysTips || random.NextDouble() < TipChance) ? Lang.Get(keys[random.Next(keys.Count)]) : null;
        tips[objective.Id] = tip;
        return tip;
    }

    private void OnObjectiveDone(ObjectiveDef objective)
    {
        long now = capi.ElapsedMilliseconds;
        if (now - startedMs < JoinGraceMs || !tracker.RecentlyDone.Any(r => r.objective == objective)) return;
        recentDone.Add(now);
        recentDone.RemoveAll(t => now - t > RushWindowMs);
        if (recentDone.Count >= RushCount && !rushSaid)
        {
            rushSaid = true;
            Say("handy:joke-rush");
        }
    }

    private void OnHandbookOpened(ItemStack stack)
    {
        string code = stack.Collectible.Code.ToString();
        int count = handbookOpens.GetValueOrDefault(code) + 1;
        handbookOpens[code] = count;
        if (count == HandbookRepeats) Say("handy:joke-handbook");
    }

    // waits until the player is back up since the death screen would hide it, and only on the first day (later on dying
    // is just Vintage Story being Vintage Story)
    private void OnPlayerDeath(IClientPlayer player)
    {
        if (player?.PlayerUID != capi.World.Player?.PlayerUID) return;
        if (!tracker.Book.ChaptersById.TryGetValue("firstday", out var firstDay) || firstDay.Objectives.All(o => o.Optional || tracker.IsDone(o))) return;
        diedOnFirstDay = true;
        if (respawnListener != 0) return;
        respawnListener = capi.Event.RegisterGameTickListener(_ =>
        {
            if (!diedOnFirstDay || capi.World.Player?.Entity?.Alive != true) return;
            diedOnFirstDay = false;
            capi.Event.UnregisterGameTickListener(respawnListener);
            respawnListener = 0;
            capi.Event.RegisterCallback(_ => SayDeath(), 2500);
        }, 500);
    }

    private void SayDeath()
    {
        bool shelterDone = tracker.Book.ObjectivesById.TryGetValue("firstday/shelter", out var shelter) && tracker.IsDone(shelter);
        Say(shelterDone ? RandomOf(StepText.Variants("handy:joke-death")) : "handy:joke-death-shelter");
    }

    private void Say(string? key)
    {
        if (!config.Jokes || key == null) return;
        capi.TriggerIngameDiscovery(this, "handy-joke", Lang.Get(key));
    }

    private string? RandomOf(List<string> keys) => keys.Count == 0 ? null : keys[random.Next(keys.Count)];

    // the Konami code, typed while a replay is visible, turns the flying chips into flowers (and back), because why not
    private static readonly GlKeys[] Konami =
        { GlKeys.Up, GlKeys.Up, GlKeys.Down, GlKeys.Down, GlKeys.Left, GlKeys.Right, GlKeys.Left, GlKeys.Right, GlKeys.B, GlKeys.A };
    private readonly Queue<int> lastKeys = new();

    public void OnKey(KeyEvent e, bool replayShown)
    {
        if (!config.Jokes || !replayShown) { lastKeys.Clear(); return; }
        lastKeys.Enqueue(e.KeyCode);
        while (lastKeys.Count > Konami.Length) lastKeys.Dequeue();
        if (!lastKeys.SequenceEqual(Konami.Select(k => (int)k))) return;
        lastKeys.Clear();
        ToggleFlowers();
    }

    private void ToggleFlowers()
    {
        ScenePlayer.Flowers = !ScenePlayer.Flowers;
        capi.Gui.PlaySound(new AssetLocation(VanillaRefs.FlowersSound), randomizePitch: true, volume: 0.8f);
        Say(ScenePlayer.Flowers ? "handy:joke-flowers" : "handy:joke-flowers-off");
    }

#if TEST_COMMANDS
    // .handyjoke <name> fires a joke right away so i don't have to wait for the dice, debug and test builds only
    public void RegisterTestCommand()
    {
        string[] names = { "mishap", "bonk", "dizzy", "flowers", "tip", "rush", "death", "handbook" };
        capi.ChatCommands.Create("handyjoke")
            .WithDescription("Sets off one of Handy's jokes: " + string.Join(", ", names))
            .WithArgs(capi.ChatCommands.Parsers.OptionalWordRange("name", names))
            .HandleWith(args =>
            {
                if (args[0] is not string name) return TextCommandResult.Success("Try one of: " + string.Join(", ", names));
                switch (name)
                {
                    case "mishap": case "bonk": case "dizzy":
                        ScenePlayer.Forced = name;
                        return TextCommandResult.Success("The replay on screen (started over if it had finished) gets a " + name + (name == "bonk" ? " on its next chip" : ""));
                    case "flowers":
                        ToggleFlowers();
                        return TextCommandResult.Success("Flowers " + (ScenePlayer.Flowers ? "on" : "off"));
                    case "tip":
                        alwaysTips = !alwaysTips;
                        tips.Clear();
                        return TextCommandResult.Success("Joke tips " + (alwaysTips ? "always shown, reopen the guide" : "back to random"));
                    case "rush": Say("handy:joke-rush"); break;
                    case "death": SayDeath(); break;
                    case "handbook": Say("handy:joke-handbook"); break;
                }
                return TextCommandResult.Success();
            });
    }
#endif
}
