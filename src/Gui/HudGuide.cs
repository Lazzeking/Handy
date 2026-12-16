using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Cairo;
using Handy.DrifterUI;
using Handy.Guide;
using Handy.Handywork;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Handy.Gui;

/* the little corner panel with the one step to do now, styled like the minimap it sits under (or where the minimap
   would be, if it's off or in a bottom corner) */
// every row is its own composer and only redraws when what it says changes, since laying out text and uploading it to
// the gpu is the expensive bit and this thing is on screen all the time, the background is separate too so rows just
// slide
public class HudGuide : HudElement
{
    // the minimap's own width (250 plus its frame), for before i've seen it
    private const double DefaultWidth = 254;
    private const double MinimapGap = 4;
    private const double IconSize = 32;
    private const float FadeInSeconds = 0.5f;
    private const float FadeOutSeconds = 0.35f;
    // share of the gap closed per second while sliding
    private const float SlideSpeed = 10f;
    private const double Pad = 14;
    private const double RowGap = 8;

    private class Row
    {
        public required string Key;
        public required Func<RichTextComponentBase[]> Build;
        // everything the row depends on as a string, same string means no redraw
        public required Func<string> Sign;
        public string? Shown;
        public float Alpha;
        public bool Leaving;
        public double CurrentY;
        public double TargetY;
        public GuiComposer? Composer;
        public ElementBounds? Anchor;
        public ElementBounds? Bounds;
        public double Height;
        public double ComposedWidth;
        // the rich text holds on to this and reads it every frame, so it fades without a redraw
        public readonly Vec4f Color = new(0, 0, 0, 0);
    }

    private readonly GuideTracker tracker;
    private readonly HandyConfig config;
    private readonly SceneLibrary scenes;
    private readonly DoneLines doneLines;
    private List<Row> rows = new();
    // waits here until the leaving rows have faded out
    private List<Row>? pending;
    private bool closing;
    private float panelAlpha;
    // premultiplied alpha like every game dialog, so all four channels take the fade
    private readonly Vec4f panelColor = new(0, 0, 0, 0);
    private GuiComposer? bgComposer;
    private double bgHeight;
    private double bgTargetHeight;
    private int composedBgHeight = -1;
    // unscaled GUI units
    private (double x, double y, double width) slot;
    // remembered so the panel keeps the same width when the map gets turned off
    private double minimapWidth = DefaultWidth;
    private bool snapBackground = true;
    // checking where the minimap is every frame would be silly, a few times a second is plenty
    private const float SlotCheckSeconds = 0.25f;
    private float slotCheckIn;

    public HudGuide(ICoreClientAPI capi, GuideTracker tracker, HandyConfig config, SceneLibrary scenes, DoneLines doneLines) : base(capi)
    {
        this.doneLines = doneLines;
        this.tracker = tracker;
        this.config = config;
        this.scenes = scenes;
        tracker.Changed += OnTrackerChanged;
    }

    public override bool ShouldReceiveMouseEvents() => false;

    public override void Dispose()
    {
        tracker.Changed -= OnTrackerChanged;
        foreach (var row in rows) DisposeRow(row);
        if (pending != null) foreach (var row in pending) DisposeRow(row);
        base.Dispose();
    }

    // hidden on a first join until the welcome popup has had its moment
    public bool HeldBack { get; set; }

    public void Refresh()
    {
        var wanted = config.TrackerEnabled && !HeldBack ? WantedRows() : new List<Row>();

        if (wanted.Count == 0)
        {
            pending = null;
            closing = IsOpened();
            return;
        }
        closing = false;

        if (!IsOpened() || rows.Count == 0)
        {
            // appearing, so the panel as a whole fades in at full size instead of row by row
            foreach (var row in wanted) row.Alpha = 1;
            foreach (var row in rows) DisposeRow(row);
            rows = wanted;
            pending = null;
            panelAlpha = 0;
            snapBackground = true;
            Compose();
            TryOpen();
            return;
        }

        // the tracker fires on every little change and most of them (a count on a step that isn't shown) don't touch
        // the panel
        if (pending == null && SameAsShown(wanted)) return;

        var wantedKeys = wanted.Select(r => r.Key).ToHashSet();
        var current = rows.ToDictionary(r => r.Key);
        foreach (var row in rows)
        {
            row.Leaving = !wantedKeys.Contains(row.Key);
        }
        foreach (var row in wanted)
        {
            if (current.TryGetValue(row.Key, out var existing))
            {
                // same row keeps its fade, just takes the new content
                existing.Build = row.Build;
                existing.Sign = row.Sign;
            }
        }
        pending = wanted.Select(r => current.TryGetValue(r.Key, out var existing) ? existing : r).ToList();

        if (!rows.Any(r => r.Leaving)) ApplyPending();
        else Compose();
    }

    private bool SameAsShown(List<Row> wanted)
    {
        if (wanted.Count != rows.Count) return false;
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Leaving || rows[i].Key != wanted[i].Key || rows[i].Shown != wanted[i].Sign()) return false;
        }
        return true;
    }

    private void ApplyPending()
    {
        if (pending == null) return;
        foreach (var row in rows)
        {
            if (!pending.Contains(row)) DisposeRow(row);
        }
        rows = pending;
        pending = null;
        Compose();
    }

    public override void OnRenderGUI(float deltaTime)
    {
        if (closing)
        {
            panelAlpha = Math.Max(0, panelAlpha - deltaTime / FadeOutSeconds);
            if (panelAlpha <= 0)
            {
                closing = false;
                foreach (var row in rows) DisposeRow(row);
                rows.Clear();
                TryClose();
                return;
            }
        }
        else
        {
            panelAlpha = Math.Min(1, panelAlpha + deltaTime / FadeInSeconds);
        }

        // the minimap can be moved, rescaled or turned off, so keep following it
        if ((slotCheckIn -= deltaTime) <= 0 && rows.Count > 0)
        {
            slotCheckIn = SlotCheckSeconds;
            if (Slot() != slot) Compose();
        }

        float step = Math.Min(1, deltaTime * SlideSpeed);
        bool moving = false;
        foreach (var row in rows)
        {
            if (Approach(ref row.CurrentY, row.TargetY, step)) PlaceRow(row);
            moving |= row.CurrentY != row.TargetY;
        }
        Approach(ref bgHeight, bgTargetHeight, step);
        moving |= bgHeight != bgTargetHeight;
        ComposeBackground();

        bool stillLeaving = false;
        foreach (var row in rows)
        {
            if (row.Leaving)
            {
                row.Alpha = Math.Max(0, row.Alpha - deltaTime / FadeOutSeconds);
                stillLeaving |= row.Alpha > 0;
            }
            else if (!moving)
            {
                // new rows wait for the others to make room before fading in
                row.Alpha = Math.Min(1, row.Alpha + deltaTime / FadeInSeconds);
            }
        }
        if (!stillLeaving && pending != null)
        {
            ApplyPending();
        }

        panelColor.Set(panelAlpha, panelAlpha, panelAlpha, panelAlpha);
        foreach (var row in rows)
        {
            float a = panelAlpha * row.Alpha;
            row.Color.Set(a, a, a, a);
        }
        // pushed back in depth like the game does for every HUD element
        capi.Render.GlPushMatrix();
        capi.Render.GlTranslate(0f, 0f, -150f);
        bgComposer?.Render(deltaTime);
        foreach (var row in rows) row.Composer?.Render(deltaTime);
        capi.Render.GlPopMatrix();
    }

    // snaps when close, true when it moved
    private static bool Approach(ref double value, double target, float step)
    {
        if (value == target) return false;
        value = Math.Abs(target - value) < 0.5 ? target : value + (target - value) * step;
        return true;
    }

    private double PanelWidth => slot.width;

    // under the minimap when it's in a top corner, else the top corner on its side where the map would be (unscaled GUI
    // units)
    private (double x, double y, double width) Slot()
    {
        double scale = RuntimeEnv.GUIScale;
        GuiDialogWorldMap? map = null;
        foreach (var gui in capi.Gui.OpenedGuis)
        {
            if (gui is GuiDialogWorldMap m && m.DialogType == EnumDialogType.HUD) { map = m; break; }
        }
        var bounds = map?.SingleComposer?.Bounds;
        if (bounds != null && bounds.OuterWidth > 0)
        {
            minimapWidth = Math.Round(bounds.OuterWidth / scale);
            if (bounds.renderY + bounds.OuterHeight <= capi.Render.FrameHeight / 2.0)
            {
                return (Math.Round(bounds.renderX / scale), Math.Round((bounds.renderY + bounds.OuterHeight) / scale + MinimapGap), minimapWidth);
            }
        }

        // vanilla's corner setting: 1 top left, 2 bottom left, 3 bottom right, anything else top right
        int corner = capi.Settings.Int[VanillaRefs.MinimapCornerSetting];
        bool left = corner == 1 || corner == 2;
        double edge = GuiStyle.DialogToScreenPadding;
        double x = left ? edge : Math.Round(capi.Render.FrameWidth / scale - minimapWidth - edge);
        return (x, edge, minimapWidth);
    }

    // a composer only draws inside its own bounds, so this has to be as tall as the panel
    private ElementBounds Anchor(double height)
    {
        return ElementBounds.Fixed(slot.x, slot.y, slot.width, height);
    }

    // only redraws once the height has moved by a whole pixel
    private void ComposeBackground()
    {
        int height = (int)Math.Round(bgHeight);
        if (bgComposer != null && height == composedBgHeight) return;
        composedBgHeight = height;
        using var timing = Perf.Time("hud background");

        var anchor = Anchor(height);
        var bounds = ElementBounds.Fixed(0, 0, PanelWidth, height);
        anchor.WithChildren(bounds);
        bgComposer?.Dispose();
        bgComposer = capi.Gui.CreateCompo("handy-hud-bg", anchor)
            .AddShadedDialogBG(bounds, false)
            .Compose();
        bgComposer.Color = panelColor;
        Composers["handy-hud-bg"] = bgComposer;
    }

    private void OnTrackerChanged()
    {
        capi.Event.EnqueueMainThreadTask(Refresh, "handy-hud-redraw");
    }

    // only rows whose content changed get redrawn (all of them if the width did), then they slide into place
    private void Compose()
    {
        using var timing = Perf.Time("hud compose");
        var before = slot;
        slot = Slot();
        bool resized = slot.width != before.width;
        bool moved = slot != before;
        // a new height the background follows by itself as it slides, a move needs a redraw
        if (moved) composedBgHeight = -1;

        double y = 0;
        foreach (var row in rows)
        {
            if (row.Composer == null) row.CurrentY = y;
            row.TargetY = y;
            if (row.Composer == null || resized || row.Shown != row.Sign()) BuildRow(row);
            else if (moved) PlaceRow(row);
            y += row.Height + RowGap;
        }

        if (rows.Count > 0) y -= RowGap;
        bgTargetHeight = y + 2 * Pad;
        if (snapBackground)
        {
            bgHeight = bgTargetHeight;
            snapBackground = false;
        }
        ComposeBackground();
    }

    // the box includes the panel's padding so an icon poking a bit past the row's edge doesn't get cut off
    private void BuildRow(Row row)
    {
        using var timing = Perf.Time("hud row build");
        DisposeRow(row);
        row.Shown = row.Sign();
        var bounds = ElementBounds.Fixed(Pad, Pad, PanelWidth - 2 * Pad, 1);
        var element = new GuiElementRichtext(capi, row.Build(), bounds);
        element.BeforeCalcBounds();
        row.Height = bounds.fixedHeight;
        row.ComposedWidth = slot.width;
        var anchor = Anchor(row.Height + 2 * Pad);
        anchor.WithChildren(bounds);
        row.Anchor = anchor;
        row.Bounds = bounds;
        row.Composer = capi.Gui.CreateCompo(RowComposerKey(row), anchor).AddInteractiveElement(element, "text").Compose();
        element.RenderColor = row.Color;
        Composers[RowComposerKey(row)] = row.Composer;
        PlaceRow(row);
    }

    private void PlaceRow(Row row)
    {
        if (row.Anchor == null) return;
        row.Anchor.fixedX = slot.x;
        row.Anchor.fixedY = slot.y + row.CurrentY;
        row.Anchor.CalcWorldBounds();
        row.Bounds?.CalcWorldBounds();
    }

    private void DisposeRow(Row row)
    {
        if (row.Composer == null) return;
        Composers.Remove(RowComposerKey(row));
        row.Composer.Dispose();
        row.Composer = null;
        row.Anchor = null;
        row.Bounds = null;
    }

    private static string RowComposerKey(Row row) => "handy-hud-row-" + row.Key;

    /* heading, just finished steps, the step to do now, footer, a step keeps the same row key whether it's now or just
       done so it changes in place instead of fading out and back in */
    private List<Row> WantedRows()
    {
        var chapter = tracker.FollowedChapter();
        var done = tracker.RecentlyDone.Select(r => r.objective).ToList();
        var steps = new List<ObjectiveDef>();
        if (chapter != null)
        {
            // just the one step the guide marks "Now" to keep the panel small (optional ones included, tagged as such)
            var now = tracker.NowObjective();
            if (now != null) steps.Add(now);
        }

        var list = new List<Row>();
        if (done.Count == 0 && steps.Count == 0) return list;

        if (chapter != null)
        {
            bool following = tracker.Followed != null;
            // the key already holds everything the heading shows, so no sign needed
            list.Add(new Row { Key = "head:" + chapter.Id + ":" + following, Build = () => Heading(chapter, following), Sign = () => "" });
        }
        foreach (var objective in done)
        {
            list.Add(new Row { Key = "step:" + objective.Id, Build = () => DoneRow(objective), Sign = () => "done|" + doneLines.For(objective) });
        }
        foreach (var objective in steps)
        {
            list.Add(new Row { Key = "step:" + objective.Id, Build = () => NowRow(objective), Sign = () => NowSignature(objective) });
        }
        list.Add(new Row { Key = "foot", Build = Footer, Sign = FooterSignature });
        return list;
    }

    private string NowSignature(ObjectiveDef objective) =>
        "now|" + tracker.Stage(objective) + "|" + tracker.MissingNeeds(objective).Count + "|" + StepText.Now(capi, tracker, objective)
        + "|" + ProgressSignature(objective);

    private string ProgressSignature(ObjectiveDef objective)
    {
        var count = config.ShowProgressCounts ? tracker.ProgressCount(objective) : null;
        string cellar = "";
        if (objective.Readout == "cellar")
        {
            var info = tracker.Cellar;
            cellar = info == null ? "none" : (int)Math.Round(info.Quality * 100) + ":" + string.Join(",", info.Problems.Select(p => p.key + string.Join("/", p.args)));
        }
        return count + "|" + cellar;
    }

    private string FooterSignature()
    {
        var now = tracker.NowObjective();
        return now == null ? "" : now.Id + "|" + tracker.CanMarkDone(now) + "|" + (scenes.Current(tracker, now) != null);
    }

    private static CairoFont Small => CairoFont.WhiteDetailText();
    private static CairoFont Grey => Fonts.Grey(CairoFont.WhiteDetailText());
    private static CairoFont Title => Fonts.Strong();

    private RichTextComponentBase[] Heading(ChapterDef chapter, bool following)
    {
        // so the player knows why this chapter is showing
        string heading = Lang.Get(chapter.LangPrefix + "-title");
        if (following) heading = Lang.Get("handy:hud-following") + ": " + heading;
        return new RichTextComponentBase[] { new RichTextComponent(capi, heading + "\n", Grey.WithWeight(FontWeight.Bold)) };
    }

    private RichTextComponentBase[] DoneRow(ObjectiveDef objective)
    {
        return IconRow(objective, () => new List<RichTextComponentBase>
        {
            new RichTextComponent(capi, Lang.Get(objective.LangPrefix + "-title"), Fonts.Heading()),
            new RichTextComponent(capi, "  " + doneLines.For(objective) + "\n", Small.WithColor(GuiStyle.SuccessTextColor)),
        });
    }

    // shows the first thing to actually do rather than the goal, the goal is the why and that lives in the guide
    private RichTextComponentBase[] NowRow(ObjectiveDef objective)
    {
        var below = new List<RichTextComponentBase>();
        AddStageHint(below, objective);
        AddProgress(below, objective);
        return IconRow(objective, () => NowText(objective), below);
    }

    private void AddOptionalTag(List<RichTextComponentBase> parts, ObjectiveDef objective)
    {
        if (objective.Optional) parts.Add(new RichTextComponent(capi, Lang.Get("handy:optional") + "  ", Grey.WithSlant(FontSlant.Italic)));
    }

    private List<RichTextComponentBase> NowText(ObjectiveDef objective)
    {
        var parts = new List<RichTextComponentBase>();
        var stages = objective.Stages;
        if (stages != null && stages.Length > 0)
        {
            int stage = Math.Clamp(tracker.Stage(objective), 0, stages.Length - 1);
            parts.Add(new RichTextComponent(capi, Lang.Get(objective.LangPrefix + "-title") + "  ", Title));
            AddOptionalTag(parts, objective);
            // gathering counts as the first part, before the stages
            bool gathers = tracker.Needs(objective).Count > 0;
            int total = stages.Length + (gathers ? 1 : 0);
            int number = stage == 0 && tracker.MissingNeeds(objective).Count > 0 ? 1 : stage + 1 + (gathers ? 1 : 0);
            parts.Add(new RichTextComponent(capi, number + "/" + total + "\n", Grey));
        }
        else
        {
            parts.Add(new RichTextComponent(capi, Lang.Get(objective.LangPrefix + "-title") + (objective.Optional ? "" : "\n"), Title));
            if (objective.Optional) parts.Add(new RichTextComponent(capi, "  " + Lang.Get("handy:optional") + "\n", Grey.WithSlant(FontSlant.Italic)));
        }
        parts.AddRange(Vtml.Parse(capi, StepText.Now(capi, tracker, objective) + "\n", Small));
        return parts;
    }

    private RichTextComponentBase[] IconRow(ObjectiveDef objective, Func<List<RichTextComponentBase>> beside, List<RichTextComponentBase>? below = null)
    {
        var parts = new List<RichTextComponentBase>();
        var icon = Icon(objective);
        if (icon != null)
        {
            // measure the text beside the icon and keep the icon's column that tall, so the text never wraps in under
            // it
            double width = PanelWidth - 2 * Pad - IconSize - icon.PaddingRight / RuntimeEnv.GUIScale;
            using (var measuring = new GuiElementRichtext(capi, beside().ToArray(), ElementBounds.Fixed(0, 0, width, 1)))
            {
                measuring.BeforeCalcBounds();
                icon.MinFloatHeight = measuring.Bounds.fixedHeight;
            }
            parts.Add(icon);
        }
        parts.AddRange(beside());
        if (below != null) parts.AddRange(below);
        parts.Add(new ClearFloatTextComponent(capi, 4));
        return parts.ToArray();
    }

    private void AddStageHint(List<RichTextComponentBase> parts, ObjectiveDef objective)
    {
        // while gathering, say where to find what's missing instead of a tip for a stage not started yet
        var missing = tracker.MissingNeeds(objective);
        if (missing.Count > 0)
        {
            foreach (var (need, _) in missing)
            {
                string? hint = GuideIcons.NeedHint(need, objective.Chapter.Domain);
                if (hint == null) continue;
                parts.Add(new ClearFloatTextComponent(capi, 3));
                parts.AddRange(Vtml.Parse(capi, Lang.Get("handy:hud-tip", hint) + "\n", Grey.WithSlant(FontSlant.Italic)));
            }
            return;
        }
        var stages = objective.Stages;
        string key;
        if (stages == null || stages.Length == 0)
        {
            key = objective.LangPrefix + "-hudtip";
        }
        else
        {
            int stage = Math.Clamp(tracker.Stage(objective), 0, stages.Length - 1);
            key = StepText.StageKey(objective, stages[stage].Code, "-hint");
        }
        if (!Lang.HasTranslation(key)) return;
        parts.Add(new ClearFloatTextComponent(capi, 3));
        parts.AddRange(Vtml.Parse(capi, Lang.Get("handy:hud-tip", Lang.Get(key)) + "\n", Grey.WithSlant(FontSlant.Italic)));
    }


    // the two keys share a line when they fit, otherwise one each, centred
    private RichTextComponentBase[] Footer()
    {
        var now = tracker.NowObjective();
        string guide = Lang.Get("handy:hud-footer");
        string? watch = now == null ? null
            : tracker.CanMarkDone(now) ? Lang.Get("handy:hud-footer-done")
            : scenes.Current(tracker, now) != null ? Lang.Get("handy:hud-footer-watch") : null;

        double inner = GuiElement.scaled(PanelWidth - 2 * Pad);
        var lines = new List<string>();
        if (watch == null) lines.Add(guide);
        else if (MeasureWidth(guide + "   " + watch) <= inner) lines.Add(guide + "   " + watch);
        else { lines.Add(guide); lines.Add(watch); }

        var parts = new List<RichTextComponentBase> { new DividerComponent(capi) };
        for (int i = 0; i < lines.Count; i++)
        {
            double used = MeasureWidth(lines[i]);
            if (used > 0 && used < inner) parts.Add(new SpacerComponent(capi, (inner - used) / 2));
            parts.AddRange(Vtml.Parse(capi, lines[i] + (i < lines.Count - 1 ? "\n" : ""), Grey));
        }
        return parts.ToArray();
    }

    // the footer basically never changes, so its widths only get measured once
    private TextWidths? footerWidths;

    private double MeasureWidth(string text) => (footerWidths ??= new TextWidths(capi, Grey)).Of(text);

    private void AddProgress(List<RichTextComponentBase> parts, ObjectiveDef objective)
    {
        var count = config.ShowProgressCounts ? tracker.ProgressCount(objective) : null;
        if (count != null)
        {
            parts.Add(new RichTextComponent(capi, Lang.Get("handy:progress-count", Math.Min(count.Value.have, count.Value.need), count.Value.need) + "\n", Small));
        }

        if (objective.Readout == "cellar")
        {
            var cellar = tracker.Cellar;
            string text = cellar == null
                ? Lang.Get("handy:cellar-none")
                : Lang.Get("handy:cellar-heading", (int)Math.Round(cellar.Quality * 100));
            parts.Add(new RichTextComponent(capi, text + "\n", cellar == null ? Grey : Small));
            if (cellar != null)
            {
                foreach (var (key, args) in cellar.Problems) parts.Add(new RichTextComponent(capi, "- " + Lang.Get(key, args) + "\n", Grey));
            }
        }
    }

    private ItemIcon? Icon(ObjectiveDef objective)
    {
        var stacks = GuideIcons.Stacks(capi, objective);
        if (stacks.Length == 0) return null;
        // a bit smaller and clipped, so a long item (looking at you, axe) doesn't poke into the margin or the text
        // under it
        return new ItemIcon(capi, stacks, IconSize, EnumFloat.Left) { PaddingRight = 10, ShowTooltip = false, ClipScale = 1.05, DrawScale = 0.85f };
    }
}
