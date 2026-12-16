using System;
using System.Linq;
using HarmonyLib;
using Handy.DrifterUI;
using Handy.Guide;
using Handy.Gui;
using Handy.Handywork;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Handy;

// client side only, so it works on servers that don't have it
public class Core : ModSystem
{
    public const string ModId = "handy";
    public const string ConfigFile = ModId + ".json";
    public const string HotkeyCode = "handyguide";
    public const string HudHotkeyCode = "handyhud";
    public const string WatchHotkeyCode = "handywatch";

    private static Harmony? harmony;

    private ICoreClientAPI? capi;
    private GuideTracker? tracker;
    private GuiDialogGuide? dialog;
    private HandyApi? handyApi;
    private HudGuide? hud;
    private GuiDialogReplay? replay;
    private RecipePickerHighlight? pickerHighlight;
    private Jokes? jokes;
    private DoneLines? doneLines;
    private CraftingGridGhost? craftingGhost;
    private MapWatch? mapWatch;
    private ProspectWatch? prospectWatch;
    private TradeWatch? tradeWatch;

    public HandyConfig Config { get; private set; } = new();

    private bool OnWatchKey()
    {
        var now = tracker?.NowObjective();
        if (tracker != null && now != null && tracker.CanMarkDone(now) && !(replay?.IsOpened() ?? false))
        {
            tracker.MarkDone(now);
            return true;
        }
        return replay?.OpenOrClose() ?? false;
    }

    public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Client;

    public override void StartClientSide(ICoreClientAPI api)
    {
        capi = api;
        Config = LoadConfig(api);
#if TEST_COMMANDS
        Perf.Log = Mod.Logger;
#endif

        /* each patch applied on its own, the tutorial ones only when that setting is on, so vanilla stays untouched
           where i don't need it, and a patch that no longer fits the game just gets skipped and logged */
        if (harmony == null)
        {
            harmony = new Harmony(ModId);
            SlotGlow.Log = Mod.Logger;
            HarmonyPatches.Apply(harmony, Mod.Logger, typeof(SlotGlow.InventorySlots), "The bag slot glow");
            if (Config.DisableVanillaTutorial)
            {
                HarmonyPatches.Apply(harmony, Mod.Logger, typeof(VanillaTutorialPatches.NoTutorialPages), "Hiding the game's tutorial page");
                HarmonyPatches.Apply(harmony, Mod.Logger, typeof(VanillaTutorialPatches.NoTutorialStart), "Turning off the game's tutorial");
                HarmonyPatches.Apply(harmony, Mod.Logger, typeof(VanillaTutorialPatches.NoTutorialTab), "Hiding the handbook's tutorial tab");
            }
        }

        // J is the journal, K is free once the vanilla tutorial is off
        api.Input.RegisterHotKey(HotkeyCode, Lang.Get("handy:hotkey-guide"), GlKeys.K, HotkeyType.GUIOrOtherControls);
        api.Input.SetHotKeyHandler(HotkeyCode, _ => HotkeyPress.First(HotkeyCode) && ToggleGuide());
        api.Input.RegisterHotKey(HudHotkeyCode, Lang.Get("handy:hotkey-hud"), GlKeys.K, HotkeyType.GUIOrOtherControls, shiftPressed: true);
        api.Input.SetHotKeyHandler(HudHotkeyCode, _ => HotkeyPress.First(HudHotkeyCode) && ToggleHud());
        // Ctrl+K is free in vanilla defaults, opens the step's replay, or ticks the step if it's one the player ticks
        // themselves (those never have a replay)
        api.Input.RegisterHotKey(WatchHotkeyCode, Lang.Get("handy:hotkey-watch"), GlKeys.K, HotkeyType.GUIOrOtherControls, ctrlPressed: true);
        api.Input.SetHotKeyHandler(WatchHotkeyCode, _ => HotkeyPress.First(WatchHotkeyCode) && OnWatchKey());
        // so holding a key doesn't open and close a window over and over
        HotkeyPress.Start(api);
        Handywork.Text.Domain = ModId;

        // item names in the tips link as handyitem://<item or block code>
        api.RegisterLinkProtocol("handyitem", link => ItemIcon.OpenHandbook(api, ItemIcon.StackFor(api, link.Href.Substring("handyitem://".Length))));

        // assets and the world are only all there once the level is ready
        api.Event.LevelFinalize += OnLevelFinalize;
        api.Event.LeaveWorld += OnLeaveWorld;
        api.Event.KeyDown += OnKeyDown;
    }

    // for the Konami code, yes really
    private void OnKeyDown(KeyEvent e)
    {
        bool replayShown = (dialog?.IsOpened() ?? false) || (replay?.IsOpened() ?? false);
        jokes?.OnKey(e, replayShown);
    }

    public override void Dispose()
    {
        if (capi != null)
        {
            capi.Event.LevelFinalize -= OnLevelFinalize;
            capi.Event.LeaveWorld -= OnLeaveWorld;
            capi.Event.KeyDown -= OnKeyDown;
        }
        OnLeaveWorld();
        harmony?.UnpatchAll(harmony.Id);
        harmony = null;
    }

    private void OnLevelFinalize()
    {
        if (capi == null) return;
        var book = GuideBook.Load(capi, Mod.Logger);
        tracker = new GuideTracker(capi, book, Config, Mod.Logger);
        tracker.Start();
        var scenes = new SceneLibrary(capi);
        ScenePlayer.Jokes = Config.Jokes;
        jokes = new Jokes(capi, tracker, Config);
        doneLines = new DoneLines(tracker);
#if TEST_COMMANDS
        jokes.RegisterTestCommand();
#endif
        dialog = new GuiDialogGuide(capi, tracker, Config, SetHudShown, scenes, jokes);
        handyApi = new HandyApi(capi, tracker, () => { if (dialog != null && !dialog.IsOpened()) dialog.TryOpen(); });
        replay = new GuiDialogReplay(capi, tracker, scenes);
        // looks up every name the guide and the mod use once and logs what's missing
        SelfCheck.Run(capi, book, scenes, Mod.Logger);
        pickerHighlight = new RecipePickerHighlight(capi, tracker.PickTargets);
        // empty bag slots glow while the step wants a bag worn, only while the panel shows (hiding it hides the
        // inventory hints too)
        var glowTracker = tracker;
        var config = Config;
        SlotGlow.Start(capi);
        SlotGlow.ShouldGlow = slot => config.TrackerEnabled && glowTracker.WantsBagSlot && slot is ItemSlotBackpack && slot.Empty
            && slot.Inventory?.ClassName == GlobalConstants.backpackInvClassName;
        // for the steps about opening the map and adding waypoints
        mapWatch = new MapWatch(capi, tracker.Signal);
        // for the step about using the prospecting pick
        prospectWatch = new ProspectWatch(capi, tracker.Signal);
        // for the step about meeting a trader
        tradeWatch = new TradeWatch(capi, tracker.Signal);
        // at a stage with gridGhost: true the crafting grid shows the recipe faded in, made of the player's own items
        craftingGhost = CraftingGhost.Create(capi, tracker, Config);
        SlotGhost.For = craftingGhost.For;
        hud = new HudGuide(capi, tracker, Config, scenes, doneLines);
        capi.Gui.RegisterDialog(hud);
        // on a world's first join the panel waits a few seconds so it fades in after the join messages settle
        if (!tracker.Progress.Joined)
        {
            hud.HeldBack = true;
            capi.Event.RegisterCallback(_ =>
            {
                if (hud == null || tracker == null) return;
                tracker.Progress.Joined = true;
                tracker.MarkDirty();
                hud.HeldBack = false;
                hud.Refresh();
            }, 5000);
        }
        hud.Refresh();
        AnnounceNewGuides();
    }

    // a mod added to a known world brings its own guide, mentioned once a few seconds in, nothing asked since every
    // guide starts on
    private void AnnounceNewGuides()
    {
        if (tracker == null || tracker.NewGuides.Count == 0) return;
        var names = tracker.NewGuides.Select(g => g.Name).ToArray();
        tracker.NewGuides.Clear();
        capi?.Event.RegisterCallback(_ =>
        {
            foreach (var name in names) capi?.TriggerIngameDiscovery(this, "handy-guide", Lang.Get("handy:guide-new", name));
        }, 6000);
    }

    private void OnLeaveWorld()
    {
        HotkeyPress.Stop();
        handyApi?.Dispose();
        handyApi = null;
        jokes?.Dispose();
        jokes = null;
        doneLines?.Dispose();
        doneLines = null;
        ScenePlayer.Flowers = false;
        dialog?.TryClose();
        dialog?.Dispose();
        dialog = null;
        replay?.TryClose();
        replay?.Dispose();
        replay = null;
        pickerHighlight?.Dispose();
        pickerHighlight = null;
        SlotGlow.Dispose();
        SlotGhost.Dispose();
        craftingGhost = null;
        mapWatch?.Dispose();
        mapWatch = null;
        prospectWatch?.Dispose();
        prospectWatch = null;
        tradeWatch?.Dispose();
        tradeWatch = null;
        hud?.TryClose();
        hud?.Dispose();
        hud = null;
        tracker?.Stop();
        tracker = null;
    }

    private bool ToggleGuide()
    {
        if (dialog == null) return false;
        if (dialog.IsOpened()) dialog.TryClose();
        else dialog.TryOpen();
        return true;
    }

    private bool ToggleHud()
    {
        if (capi == null || hud == null) return false;
        SetHudShown(!Config.TrackerEnabled);
        return true;
    }

    // shared by the hotkey and the guide window's switch, saved to the config
    private void SetHudShown(bool shown)
    {
        if (capi == null) return;
        Config.TrackerEnabled = shown;
        capi.StoreModConfig(Config, ConfigFile);
        hud?.Refresh();
        dialog?.HudShownChanged();
    }

    private HandyConfig LoadConfig(ICoreAPI api)
    {
        HandyConfig? config;
        try
        {
            config = api.LoadModConfig<HandyConfig>(ConfigFile);
        }
        catch (Exception e)
        {
            Mod.Logger.Error("Failed to read {0}, using default settings: {1}", ConfigFile, e.Message);
            return new HandyConfig();
        }

        // writes the file on first start and adds any settings newer versions brought in
        config ??= new HandyConfig();
        api.StoreModConfig(config, ConfigFile);
        return config;
    }
}
