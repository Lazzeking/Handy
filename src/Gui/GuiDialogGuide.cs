using System;
using System.Collections.Generic;
using System.Linq;
using Cairo;
using Handy.DrifterUI;
using Handy.Guide;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

using Handy.Handywork;

namespace Handy.Gui;

// the guide window, laid out like the handbook (chapter tabs on the left, scrolling page on the right)
public class GuiDialogGuide : PausingDialog
{
    private const double PageWidth = 560;
    // the page grows with its content up to MaxPageHeight, then scrolls
    private const double MinPageHeight = 260;
    private const double PagePadding = 12;
    private const double MaxPageHeight = 520;
    private double PageHeight = MaxPageHeight;
    private const double IconSize = 40;
    private const double SmallIconSize = 24;

    private readonly GuideTracker tracker;
    private readonly HandyConfig config;
    private readonly Jokes jokes;
    private readonly GuideRecipes recipes;
    private readonly SceneLibrary library;
    // only opened chapters, so later ones stay a surprise
    private List<ChapterDef> visible = new();
    private ChapterDef? shown;
    /* when other mods bring their own guides a dropdown picks one and the tabs only show that guide (its own page, then
       its chapters), so the tab column doesn't explode with every mod installed, with one guide the tabs are just
       chapters */
    private List<object> tabEntries = new();
    private GuideDef? tabGuide;
    private GuideDef? shownGuide;
    // with many guides a picker takes the "Guide" title's place
    private bool ManyGuides => tracker.Book.Guides.Count > 1;
    private float scrollY;
    private bool resetScroll;

    public override string ToggleKeyCombinationCode => Core.HotkeyCode;
    // deep enough that a window opened on top (the handbook) covers the 3d piece too
    public override float ZSize => SceneViewComponent.DialogZSize;

    private readonly Action<bool> setHudShown;

    public GuiDialogGuide(ICoreClientAPI capi, GuideTracker tracker, HandyConfig config, Action<bool> setHudShown, SceneLibrary library, Jokes jokes) : base(capi)
    {
        this.tracker = tracker;
        this.config = config;
        this.jokes = jokes;
        this.setHudShown = setHudShown;
        this.library = library;
        recipes = new GuideRecipes(capi);
        tracker.Changed += OnTrackerChanged;
    }

    // keeps the switch in sync when the panel gets toggled by hotkey while the guide is open
    public void HudShownChanged()
    {
        if (IsOpened()) SingleComposer?.GetSwitch("hudswitch")?.SetValue(config.TrackerEnabled);
    }

    public override void OnGuiClosed()
    {
        DisposeScenes();
        base.OnGuiClosed();
    }

    // always opens on the panel's step at the top of the page, not wherever it was left
    public override void OnGuiOpened()
    {
        visible = VisibleChapters();
        shown = DefaultChapter();
        // with every guide off, show the first guide's page so there's a way to turn one back on
        tabGuide = shown?.Guide ?? (ManyGuides ? tracker.Book.Guides[0] : null);
        shownGuide = shown == null ? tabGuide : null;
        scrollY = 0;
        resetScroll = true;
        Compose();
        base.OnGuiOpened();
    }

    public override void Dispose()
    {
        tracker.Changed -= OnTrackerChanged;
        DisposeScenes();
        base.Dispose();
    }

    private void OnTrackerChanged()
    {
        // a link click changes progress from inside this dialog's own mouse handling, so redraw after, not during
        if (IsOpened()) capi.Event.EnqueueMainThreadTask(() => { if (IsOpened()) Compose(); }, "handy-guide-redraw");
    }

    // kept while the guide is open so a redraw doesn't restart the replays
    private readonly Dictionary<ObjectiveDef, ScenePlayer?> scenes = new();

    private ScenePlayer? SceneFor(ObjectiveDef objective)
    {
        if (scenes.TryGetValue(objective, out var player)) return player;
        var scene = library.For(objective);
        return scenes[objective] = scene == null ? null : new ScenePlayer(capi, scene);
    }

    // so the scroll wheel can zoom the one under the mouse
    private readonly List<SceneViewComponent> sceneViews = new();

    public override void OnMouseWheel(MouseWheelEventArgs args)
    {
        if (!ReplayControls.Zoom(capi, sceneViews, args)) base.OnMouseWheel(args);
    }

    private void DisposeScenes()
    {
        foreach (var player in scenes.Values) player?.Dispose();
        scenes.Clear();
    }

    private void AddScene(List<RichTextComponentBase> parts, ObjectiveDef objective, CairoFont detail)
    {
        var scene = library.Current(tracker, objective);
        var player = scene == null ? null : SceneFor(objective);
        if (scene == null || player == null) return;
        parts.Add(new ClearFloatTextComponent(capi, 12));
        var grey = Fonts.Grey(detail);
        parts.Add(new RichTextComponent(capi, Lang.Get("handy:scene-heading", SceneLibrary.Title(scene)) + "  ", grey.Clone().WithWeight(Cairo.FontWeight.Bold)));
        parts.Add(new RichTextComponent(capi, Lang.Get("handy:scene-controls") + "\n", grey));
        ReplayControls.AddControls(capi, parts, player, detail, sceneViews);
        sceneViews[^1].VisibleIn = () => pageClip;
    }

    // so a replay scrolled out of view holds still
    private ElementBounds? pageClip;

    private List<ChapterDef> VisibleChapters() => tracker.Book.Chapters.Where(tracker.IsChapterOpen).ToList();

    private ChapterDef? DefaultChapter()
    {
        var now = tracker.NowObjective()?.Chapter;
        if (now != null && visible.Contains(now)) return now;
        var followed = tracker.FollowedChapter();
        return followed != null && visible.Contains(followed) ? followed : visible.LastOrDefault();
    }

    private void Compose()
    {
        visible = VisibleChapters();
        if (shown == null || !visible.Contains(shown)) shown = DefaultChapter();
        if (ManyGuides)
        {
            tabGuide ??= shown?.Guide ?? tracker.Book.Guides[0];
            if (shown?.Guide != tabGuide) shownGuide = tabGuide;
        }
        tabEntries = TabEntries();
        int chapterIndex = shownGuide != null ? tabEntries.IndexOf(shownGuide) : shown == null ? -1 : tabEntries.IndexOf(shown);
        var oldScrollbar = resetScroll ? null : SingleComposer?.GetScrollbar("scrollbar");
        if (oldScrollbar != null) scrollY = oldScrollbar.CurrentYPosition;
        resetScroll = false;

        // measure first so a short page doesn't leave an empty box under it
        using (var measuring = new GuiElementRichtext(capi, PageComponents(), ElementBounds.Fixed(0, 0, PageWidth, 1)))
        {
            measuring.BeforeCalcBounds();
            PageHeight = Math.Clamp(measuring.Bounds.fixedHeight + PagePadding, MinPageHeight, MaxPageHeight);
        }

        // the picker lives inside the window so it gets the background and its list opens over the page where it's
        // clickable
        double innerWidth = PageWidth + 7 + GuiElementScrollbar.DefaultScrollbarWidth;
        ElementBounds textBounds = ElementBounds.Fixed(0, 0, PageWidth, PageHeight);
        ElementBounds clipBounds = ElementBounds.Fixed(0, GuiStyle.TitleBarHeight + 5, PageWidth, PageHeight);
        pageClip = clipBounds;
        ElementBounds insetBounds = clipBounds.FlatCopy().FixedGrow(6).WithFixedOffset(-3, -3);
        ElementBounds scrollbarBounds = clipBounds.CopyOffsetedSibling(PageWidth + 7, -3, 0, 6).WithFixedWidth(GuiElementScrollbar.DefaultScrollbarWidth);
        ElementBounds closeBounds = ElementBounds.FixedSize(0, 0).FixedUnder(clipBounds, 15).WithAlignment(EnumDialogArea.RightFixed)
            .WithFixedPadding(20, 4).WithFixedAlignmentOffset(-11, 1);
        ElementBounds bgBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
        bgBounds.BothSizing = ElementSizing.FitToChildren;
        // panel switch, bottom left level with the close button
        ElementBounds switchBounds = ElementBounds.Fixed(0, 0, 30, 30).FixedUnder(clipBounds, 12);
        ElementBounds switchLabelBounds = ElementBounds.Fixed(40, 0, 300, 25).FixedUnder(clipBounds, 18);
        bgBounds.WithChildren(insetBounds, clipBounds, scrollbarBounds, closeBounds, switchBounds, switchLabelBounds);
        ElementBounds dialogBounds = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);

        var tabs = tabEntries.Select((entry, i) => new GuiTab
        {
            Name = entry is GuideDef ? Lang.Get("handy:guide-about-tab") : TabName((ChapterDef)entry),
            DataInt = i,
            Active = i == chapterIndex,
        }).ToArray();
        var guides = tracker.Book.Guides;
        double tabsWidth = TabColumn.Width(tabs);
        ElementBounds tabBounds = ElementBounds.Fixed(-tabsWidth, 35, tabsWidth, PageHeight + 45);

        SingleComposer?.Dispose();
        var composer = capi.Gui.CreateCompo("handy-guide", dialogBounds)
            .AddShadedDialogBG(bgBounds)
            .AddDialogTitleBar(ManyGuides ? "" : Lang.Get("handy:guide-title"), () => TryClose())
            .AddVerticalTabs(tabs, tabBounds, OnTabClicked, "tabs")
            .BeginChildElements(bgBounds);
        if (ManyGuides)
        {
            composer = TitlePicker.Add(capi, composer, bgBounds, guides.Select(g => g.Code).ToArray(), guides.Select(GuideTabName).ToArray(),
                tabGuide == null ? 0 : guides.IndexOf(tabGuide), OnGuidePicked, PauseButtonLeft(innerWidth), "guidepicker");
        }
        composer = composer
                .AddInset(insetBounds, 3, 0.85f)
                .BeginClip(clipBounds)
                    .AddRichtext(PageComponents(), textBounds, "richtext")
                .EndClip()
                .AddVerticalScrollbar(OnScroll, scrollbarBounds, "scrollbar")
                .AddSwitch(on => setHudShown(on), switchBounds, "hudswitch")
                .AddStaticText(Lang.Get("handy:show-panel"), CairoFont.WhiteSmallText(), switchLabelBounds);
        SingleComposer = AddPauseButton(composer, bgBounds, innerWidth)
                .AddSmallButton(Lang.Get(VanillaRefs.CloseLangKey), () => TryClose(), closeBounds, EnumButtonStyle.Normal)
            .EndChildElements()
            .Compose();

        if (chapterIndex >= 0 && chapterIndex < tabs.Length) SingleComposer.GetVerticalTab("tabs").SetValue(chapterIndex, false);
        SingleComposer.GetSwitch("hudswitch").SetValue(config.TrackerEnabled);
        ShowPauseSetting();

        var richtext = SingleComposer.GetRichtext("richtext");
        var scrollbar = SingleComposer.GetScrollbar("scrollbar");
        scrollbar.SetHeights((float)PageHeight, (float)richtext.Bounds.fixedHeight);
        scrollbar.CurrentYPosition = Math.Clamp(scrollY, 0, Math.Max(0, (float)(richtext.Bounds.fixedHeight - PageHeight)));
        OnScroll(scrollbar.CurrentYPosition);
    }

    private List<object> TabEntries()
    {
        if (!ManyGuides || tabGuide == null) return visible.Cast<object>().ToList();
        var entries = new List<object> { tabGuide };
        entries.AddRange(visible.Where(c => c.Guide == tabGuide));
        return entries;
    }

    // jumps to the guide's current chapter, or its page when nothing's open (or it's off)
    private void OnGuidePicked(string code)
    {
        if (!tracker.Book.GuidesByCode.TryGetValue(code, out var guide) || guide == tabGuide) return;
        tabGuide = guide;
        shown = tracker.CurrentChapter(guide) ?? visible.LastOrDefault(c => c.Guide == guide);
        shownGuide = shown == null ? guide : null;
        resetScroll = true;
        Compose();
    }

    private string GuideTabName(GuideDef guide) =>
        tracker.IsGuideOn(guide) ? guide.Name : Lang.Get("handy:guide-tab-off", guide.Name);

    private RichTextComponentBase[] GuidePage(GuideDef guide)
    {
        var parts = new List<RichTextComponentBase>();
        var bodyFont = CairoFont.WhiteSmallText();
        var detail = CairoFont.WhiteDetailText();
        var grey = Fonts.Grey(detail);
        bool on = tracker.IsGuideOn(guide);

        var icon = GuideIcons.Stack(capi, guide.Icon);
        if (icon != null) parts.Add(new ItemIcon(capi, icon, IconSize, EnumFloat.Left) { PaddingRight = 10, UnscaledMarginTop = 2 });
        parts.Add(new RichTextComponent(capi, guide.Name + "\n", Fonts.Title()));
        string about = guide.LangPrefix + "-description";
        if (Lang.HasTranslation(about)) parts.AddRange(Vtml.Parse(capi, Lang.Get(about) + "\n", Fonts.Secondary(detail)));
        parts.Add(new ClearFloatTextComponent(capi, 12));

        if (!on) parts.AddRange(Vtml.Parse(capi, Lang.Get("handy:guide-off") + "\n", grey));
        parts.Add(new ClearFloatTextComponent(capi, 4));
        parts.Add(new ButtonTextComponent(capi, Lang.Get(on ? "handy:guide-turn-off" : "handy:guide-turn-on"), () => tracker.SetGuideOn(guide, !on)));
        // lets the panel stick to this guide instead of whichever comes first
        if (on)
        {
            parts.Add(new RichTextComponent(capi, "   ", detail));
            if (tracker.FollowedGuide() == guide)
            {
                parts.Add(new RichTextComponent(capi, Lang.Get("handy:following") + Separator, detail.Clone().WithColor(GuiStyle.SuccessTextColor)));
                parts.Add(new LinkText(capi, Lang.Get("handy:unfollow"), detail, _ => tracker.Follow(null)));
            }
            else
            {
                parts.Add(new LinkText(capi, Lang.Get("handy:follow-guide"), detail, _ => tracker.FollowGuide(guide)));
            }
        }
        parts.Add(new RichTextComponent(capi, "\n", detail));

        if (on)
        {
            var chapters = tracker.Book.Chapters.Where(c => c.Guide == guide).ToList();
            var open = chapters.Where(tracker.IsChapterOpen).ToList();
            parts.Add(new ClearFloatTextComponent(capi, 10));
            parts.Add(new DividerComponent(capi));
            parts.Add(new ClearFloatTextComponent(capi, 6));
            var heading = Fonts.Heading();
            parts.Add(new RichTextComponent(capi, Lang.Get("handy:guide-chapters") + "\n", heading));
            parts.Add(new ClearFloatTextComponent(capi, 6));
            foreach (var chapter in open)
            {
                var shownChapter = chapter;
                parts.Add(new LinkText(capi, TabName(chapter), bodyFont, _ =>
                {
                    shown = shownChapter;
                    shownGuide = null;
                    resetScroll = true;
                    capi.Event.EnqueueMainThreadTask(Compose, "handy-guide-chapter");
                }));
                parts.Add(new RichTextComponent(capi, "\n", bodyFont));
            }
            int locked = chapters.Count - open.Count;
            if (locked > 0) parts.Add(new RichTextComponent(capi, Lang.Get("handy:guide-more-chapters", locked) + "\n", grey));
        }
        return parts.ToArray();
    }

    private string TabName(ChapterDef chapter)
    {
        // steps that haven't happened to the player yet don't count, the number would give them away
        var counted = chapter.Objectives.Where(o => !o.Optional && !tracker.IsHidden(o)).ToArray();
        string title = Lang.Get(chapter.LangPrefix + "-title");
        if (counted.Length == 0) return title;
        int done = counted.Count(tracker.IsDone);
        return Lang.Get("handy:tab-progress", title, done, counted.Length);
    }

    private void OnTabClicked(int index, GuiTab tab)
    {
        if (index < 0 || index >= tabEntries.Count) return;
        if (tabEntries[index] is GuideDef guide)
        {
            if (guide == shownGuide) return;
            shownGuide = guide;
        }
        else
        {
            var chapter = (ChapterDef)tabEntries[index];
            if (chapter == shown && shownGuide == null) return;
            shown = chapter;
            shownGuide = null;
        }
        scrollY = 0;
        // Compose reads the old scrollbar's position, which mustn't carry over to another chapter
        SingleComposer?.GetScrollbar("scrollbar")?.SetScrollbarPosition(0);
        Compose();
    }

    private void OnScroll(float value)
    {
        var richtext = SingleComposer?.GetRichtext("richtext");
        if (richtext == null) return;
        richtext.Bounds.fixedY = 3 - value;
        richtext.Bounds.CalcWorldBounds();
    }

    /* one focus per page, the step to do now gets shown in full and the rest get a line each with a "Follow" link,
       and nothing is said twice (icons already open the handbook, so only mechanics get a "Show in handbook" link) */
    private RichTextComponentBase[] PageComponents()
    {
        sceneViews.Clear();
        if (shownGuide != null) return GuidePage(shownGuide);
        var parts = new List<RichTextComponentBase>();
        if (shown == null) return parts.ToArray();
        var chapter = shown;
        bool skipped = tracker.Progress.Skipped.Contains(chapter.Id);

        var bodyFont = CairoFont.WhiteSmallText();
        var greyFont = Fonts.Grey(CairoFont.WhiteSmallText());
        var detail = CairoFont.WhiteDetailText();

        parts.Add(new RichTextComponent(capi, Lang.Get(chapter.LangPrefix + "-title") + "  ", Fonts.Title()));
        if (tracker.Followed == chapter.Id)
        {
            parts.Add(new RichTextComponent(capi, Lang.Get("handy:following") + Separator, detail.Clone().WithColor(GuiStyle.SuccessTextColor)));
            parts.Add(new LinkText(capi, Lang.Get("handy:unfollow"), detail, _ => tracker.Follow(null)));
        }
        else
        {
            parts.Add(new LinkText(capi, Lang.Get("handy:follow-chapter"), detail, _ => tracker.Follow(chapter.Id)));
        }
        parts.Add(new RichTextComponent(capi, Separator, Fonts.Grey(detail)));
        if (skipped) parts.Add(new RichTextComponent(capi, Lang.Get("handy:chapter-skipped") + "  ", Fonts.Grey(detail)));
        parts.Add(new LinkText(capi, Lang.Get(skipped ? "handy:unskip-chapter" : "handy:skip-chapter"), detail,
            _ => tracker.SetSkipped(chapter, !skipped)));
        parts.Add(new RichTextComponent(capi, "\n", detail));
        parts.Add(new ClearFloatTextComponent(capi, 14));

        var pending = tracker.RevealedPending(chapter);
        var focus = Focus(chapter, pending);
        if (focus != null) AddFocus(parts, focus, bodyFont, greyFont);

        int hidden = chapter.Objectives.Count(o => !tracker.IsDone(o)) - pending.Count;
        if (hidden > 0)
        {
            parts.Add(new RichTextComponent(capi, Lang.Get("handy:more-steps") + "\n", Fonts.Grey(detail)));
        }

        var others = pending.Where(o => o != focus && !o.Optional).ToList();
        var optional = pending.Where(o => o != focus && o.Optional).ToList();
        var done = chapter.Objectives.Where(tracker.IsDone).ToList();
        AddSection(parts, "handy:other-heading", others, o => AddCompact(parts, o, greyFont));
        AddSection(parts, "handy:optional-heading", optional, o => AddCompact(parts, o, greyFont));
        AddSection(parts, "handy:done-heading", done, o => AddDoneObjective(parts, o, greyFont));

        return parts.ToArray();
    }

    // plain spaces between rich text parts get swallowed, so a dash keeps the links apart
    private const string Separator = "  -  ";

    // the panel's step if it's in this chapter, else the chapter's next one
    private ObjectiveDef? Focus(ChapterDef chapter, List<ObjectiveDef> pending)
    {
        var now = tracker.NowObjective();
        if (now != null && now.Chapter == chapter && pending.Contains(now)) return now;
        return pending.FirstOrDefault(o => !o.Optional) ?? pending.FirstOrDefault();
    }

    private void AddSection(List<RichTextComponentBase> parts, string headingKey, List<ObjectiveDef> objectives, Action<ObjectiveDef> add)
    {
        if (objectives.Count == 0) return;
        parts.Add(new ClearFloatTextComponent(capi, 6));
        parts.Add(new DividerComponent(capi));
        parts.Add(new ClearFloatTextComponent(capi, 6));
        var heading = Fonts.Heading();
        parts.Add(new RichTextComponent(capi, Lang.Get(headingKey) + "\n", heading));
        parts.Add(new ClearFloatTextComponent(capi, 6));
        foreach (var objective in objectives) add(objective);
    }

    private void AddDoneObjective(List<RichTextComponentBase> parts, ObjectiveDef objective, CairoFont greyFont)
    {
        var icon = GuideIcons.Stack(capi, objective.Icon);
        if (icon != null) parts.Add(new ItemIcon(capi, icon, SmallIconSize, EnumFloat.Left) { PaddingRight = 6 });
        parts.Add(new RichTextComponent(capi, Lang.Get(objective.LangPrefix + "-title") + "  ", greyFont));
        parts.Add(new LinkText(capi, Lang.Get("handy:redo"), CairoFont.WhiteDetailText(), _ => tracker.Redo(objective)));
        parts.Add(new RichTextComponent(capi, "\n", greyFont));
        parts.Add(new ClearFloatTextComponent(capi, 6));
    }

    private void AddCompact(List<RichTextComponentBase> parts, ObjectiveDef objective, CairoFont greyFont)
    {
        var detail = CairoFont.WhiteDetailText();
        var icon = GuideIcons.Stack(capi, objective.Icon);
        if (icon != null) parts.Add(new ItemIcon(capi, icon, SmallIconSize + 4, EnumFloat.Left) { PaddingRight = 8 });

        var titleFont = Fonts.Strong();
        parts.Add(new RichTextComponent(capi, Lang.Get(objective.LangPrefix + "-title") + "  ", titleFont));
        // no optional tag here, the section heading already says so
        parts.Add(new LinkText(capi, Lang.Get("handy:follow"), detail, _ => tracker.Follow(objective.Id)));
        parts.Add(new RichTextComponent(capi, Separator, Fonts.Grey(detail)));
        parts.Add(new LinkText(capi, Lang.Get("handy:know-step"), detail, _ => tracker.MarkKnown(objective)));
        parts.Add(new RichTextComponent(capi, "\n", detail));
        parts.AddRange(Vtml.Parse(capi, Lang.Get(objective.LangPrefix + "-goal") + "\n", Fonts.Secondary(detail)));
        parts.Add(new ClearFloatTextComponent(capi, 12));
    }

    // same list the panel asks for, only one "(?)" opens at a time so the row stays short
    private void AddNeeds(List<RichTextComponentBase> parts, ObjectiveDef objective, CairoFont detail)
    {
        var needs = tracker.Needs(objective);
        if (needs.Count == 0) return;
        parts.Add(new ClearFloatTextComponent(capi, 10));
        parts.Add(new RichTextComponent(capi, Lang.Get("handy:needs") + "\n", Fonts.Secondary(detail)));
        string? opened = null;
        for (int i = 0; i < needs.Count; i++)
        {
            var (need, have) = needs[i];
            var stacks = GuideIcons.NeedStacks(capi, need);
            if (stacks.Length > 0) parts.Add(new ItemIcon(capi, stacks, 28, EnumFloat.Inline) { PaddingRight = 4, VerticalAlign = EnumVerticalAlign.Middle });
            bool enough = have >= System.Math.Max(1, need.Quantity);
            var font = enough ? Fonts.Grey(detail) : detail;
            string label = GuideIcons.NeedLabel(capi, need, have, k => tracker.CountKind(need, k));
            parts.Add(enough
                ? new StrikeTextComponent(capi, label, font) { VerticalAlign = EnumVerticalAlign.Middle }
                : new RichTextComponent(capi, label, font) { VerticalAlign = EnumVerticalAlign.Middle });
            parts.Add(new RichTextComponent(capi, " ", detail) { VerticalAlign = EnumVerticalAlign.Middle });

            string? about = GuideIcons.NeedHint(need, objective.Chapter.Domain, full: true);
            if (about != null)
            {
                string key = objective.Id + "|" + i;
                bool open = expandedNeed == key;
                if (open) opened = about;
                parts.Add(new LinkText(capi, Lang.Get(open ? "handy:need-less" : "handy:need-more"), detail, _ =>
                {
                    expandedNeed = open ? null : key;
                    // not while the page is still handling the click
                    capi.Event.EnqueueMainThreadTask(Compose, "handy-need");
                }) { VerticalAlign = EnumVerticalAlign.Middle });
            }
            parts.Add(new RichTextComponent(capi, "      ", detail) { VerticalAlign = EnumVerticalAlign.Middle });
        }
        parts.Add(new RichTextComponent(capi, "\n", detail));
        if (opened != null)
        {
            parts.Add(new ClearFloatTextComponent(capi, 4));
            parts.AddRange(Vtml.Parse(capi, opened + "\n", Fonts.Secondary(detail)));
        }
    }

    // "<step id>|<index>" of the open "(?)"
    private string? expandedNeed;

    private void AddExamples(List<RichTextComponentBase> parts, ObjectiveDef objective, CairoFont detail)
    {
        var examples = GuideIcons.Examples(capi, objective);
        if (examples.Count == 0) return;
        parts.Add(new ClearFloatTextComponent(capi, 8));
        string key = objective.LangPrefix + "-examples";
        if (Lang.HasTranslation(key)) parts.Add(new RichTextComponent(capi, Lang.Get(key) + "\n", Fonts.Secondary(detail)));
        foreach (var example in examples)
        {
            parts.Add(new ItemIcon(capi, example, 36, EnumFloat.Inline) { PaddingRight = 4 });
        }
        parts.Add(new RichTextComponent(capi, "\n", detail));
    }

    private void AddFocus(List<RichTextComponentBase> parts, ObjectiveDef objective, CairoFont bodyFont, CairoFont greyFont)
    {
        string prefix = objective.LangPrefix;
        var detail = CairoFont.WhiteDetailText();

        var icons = GuideIcons.Stacks(capi, objective);
        if (icons.Length > 0)
        {
            parts.Add(new ItemIcon(capi, icons, IconSize, EnumFloat.Left)
            {
                PaddingRight = 10,
                UnscaledMarginTop = 2,
            });
        }

        var titleFont = Fonts.Strong();
        parts.Add(new RichTextComponent(capi, Lang.Get(prefix + "-title") + "  ", titleFont));
        if (objective.Optional)
        {
            parts.Add(new RichTextComponent(capi, Lang.Get("handy:optional") + "  ", Fonts.Grey(detail)));
        }
        if (tracker.Followed == objective.Id)
        {
            parts.Add(new LinkText(capi, Lang.Get("handy:unfollow"), detail, _ => tracker.Follow(null)));
        }
        if (!tracker.IsDone(objective) && !tracker.IsRedoing(objective))
        {
            if (tracker.Followed == objective.Id) parts.Add(new RichTextComponent(capi, Separator, Fonts.Grey(detail)));
            parts.Add(new LinkText(capi, Lang.Get("handy:know-step"), detail, _ => tracker.MarkKnown(objective)));
        }
        parts.Add(new RichTextComponent(capi, "\n", bodyFont));

        parts.AddRange(Vtml.Parse(capi, Lang.Get(prefix + "-goal") + "\n", Fonts.Secondary(detail)));

        // same words as the panel, so the page never sends the player back a step
        if (!tracker.IsDone(objective) && tracker.IsAvailable(objective) && StepText.HasNow(tracker, objective))
        {
            parts.Add(new ClearFloatTextComponent(capi, 6));
            parts.Add(new RichTextComponent(capi, Lang.Get("handy:guide-now") + " ", bodyFont.Clone().WithWeight(Cairo.FontWeight.Bold)));
            parts.AddRange(Vtml.Parse(capi, StepText.Now(capi, tracker, objective) + "\n", bodyFont));
        }

        if (tracker.IsRedoing(objective))
        {
            parts.Add(new RichTextComponent(capi, Lang.Get("handy:redoing") + " ", Fonts.Grey(detail)));
            parts.Add(new LinkText(capi, Lang.Get("handy:cancel-redo"), detail, _ => tracker.CancelRedo(objective)));
            parts.Add(new RichTextComponent(capi, "\n", detail));
        }

        if (!tracker.IsAvailable(objective))
        {
            string waiting = string.Join(", ", objective.RequiresIds.Where(id => !tracker.IsDone(id)).Select(ObjectiveTitle));
            parts.Add(new RichTextComponent(capi, Lang.Get("handy:after", waiting) + "\n", greyFont));
        }

        var count = config.ShowProgressCounts ? tracker.ProgressCount(objective) : null;
        if (count != null)
        {
            parts.Add(new RichTextComponent(capi, Lang.Get("handy:progress-count", Math.Min(count.Value.have, count.Value.need), count.Value.need) + "\n", bodyFont));
        }

        if (objective.Readout == "cellar") AddCellarReadout(parts, bodyFont, greyFont);
        AddNeeds(parts, objective, detail);

        if (Lang.HasTranslation(prefix + "-tips"))
        {
            parts.Add(new ClearFloatTextComponent(capi, 12));
            parts.AddRange(Vtml.Parse(capi, Lang.Get(prefix + "-tips") + "\n", bodyFont));
        }
        // now and then a tip that's more joke than tip, quietly under the real ones
        if (!tracker.IsDone(objective) && jokes.Tip(objective) is { } joke)
        {
            parts.Add(new ClearFloatTextComponent(capi, 6));
            parts.AddRange(Vtml.Parse(capi, joke + "\n", Fonts.Grey(detail).WithSlant(Cairo.FontSlant.Italic)));
        }

        AddExamples(parts, objective, detail);
        AddRecipe(parts, objective);

        // goes under the grid since that's usually what it explains
        if (Lang.HasTranslation(prefix + "-note"))
        {
            parts.Add(new ClearFloatTextComponent(capi, 2));
            parts.AddRange(Vtml.Parse(capi, Lang.Get(prefix + "-note") + "\n", Fonts.Grey(detail)));
        }

        // only what the icon and item links don't already cover
        var links = new List<RichTextComponentBase>();
        if (objective.Handbook != null)
        {
            links.Add(new LinkText(capi, Lang.Get("handy:show-in-handbook"), detail, null!) { Href = "handbook://" + objective.Handbook });
        }
        if (links.Count > 0)
        {
            parts.Add(new ClearFloatTextComponent(capi, 4));
            for (int i = 0; i < links.Count; i++)
            {
                if (i > 0) parts.Add(new RichTextComponent(capi, Separator, Fonts.Grey(detail)));
                parts.Add(links[i]);
            }
            parts.Add(new RichTextComponent(capi, "\n", detail));
        }
        // the replay is the bulkiest bit, so it goes last under everything it illustrates
        AddScene(parts, objective, detail);
        // ticking by hand is an action, so a button rather than a link
        if (tracker.CanMarkDone(objective))
        {
            parts.Add(new ClearFloatTextComponent(capi, 8));
            parts.Add(new ButtonTextComponent(capi, Lang.Get("handy:mark-done"), () => tracker.MarkDone(objective)));
            parts.Add(new RichTextComponent(capi, "\n", detail));
        }
        parts.Add(new ClearFloatTextComponent(capi, 10));
    }

    private void AddRecipe(List<RichTextComponentBase> parts, ObjectiveDef objective)
    {
        foreach (var group in recipes.Groups(objective)) RecipeRow.Add(capi, parts, group, recipes.Preferred(objective));
    }

    private void AddCellarReadout(List<RichTextComponentBase> parts, CairoFont bodyFont, CairoFont greyFont)
    {
        var cellar = tracker.Cellar;
        if (cellar == null)
        {
            parts.Add(new RichTextComponent(capi, Lang.Get("handy:cellar-none") + "\n", greyFont));
            return;
        }

        parts.Add(new RichTextComponent(capi, Lang.Get("handy:cellar-heading", (int)Math.Round(cellar.Quality * 100)) + "\n", bodyFont));
        foreach (var (key, args) in cellar.Problems)
        {
            parts.Add(new RichTextComponent(capi, "  - " + Lang.Get(key, args) + "\n", greyFont));
        }
    }

    private string ObjectiveTitle(string id)
    {
        return tracker.Book.ObjectivesById.TryGetValue(id, out var objective) ? Lang.Get(objective.LangPrefix + "-title") : id;
    }
}
