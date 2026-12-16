# Extending the guide from your mod

No code needed, Handy reads `config/guide/chapters/*.json` from every mod, what goes in one is in [guide-format.md](guide-format.md).

## Your own chapter

`assets/<yourmod>/config/guide/chapters/beekeeping.json`:

```json5
{
  code: "beekeeping",
  order: 10,                 // mine are 1 to 6
  icon: { type: "item", code: "honeycomb" },
  requires: ["firstday"],    // [] to open straight away
  objectives: [
    { code: "skep", key: true, icon: { type: "block", code: "skep-reed-empty-east" }, goal: { type: "have", match: ["skep-*"] } }
  ]
}
```

with the text in your own `lang/en.json` (`chapter-beekeeping-title`, `obj-beekeeping-skep-title`, `-goal`, `-tips`). Shared stage texts like `stage-chip` come from your domain so copy them over, need names can point to mine (`handy:need-knappable`), and without Handy installed the files just do nothing.

## Your own guide

Your chapters make up a guide of their own, shown under your mod's name in the guide's tabs, after mine. Players can turn any guide off on its page there, so someone who already knows the basics can follow just yours, and someone who doesn't care about bees can turn yours off. Nothing to do for that, but you can name it and give it an icon in `assets/<yourmod>/config/guide/guide.json`:

```json5
{
  order: 100,                                 // where it sits among the guides, mine is 0
  icon: { type: "item", code: "honeycomb" }
}
```

and in your `lang/en.json`, `guide-name` (your mod's name when left out) and `guide-description` (a line on its page).

A chapter of yours can still `requires: ["handy:copper"]`. If the player turned my guide off, that one counts as met, so they aren't stuck waiting on chapters they chose not to see. The same goes for a step's `requires`. Order only matters within a guide now: `order: 10` puts your chapter after your other ones, not between mine.

A player who adds your mod to a world they already play gets one line, "New guide, ...", a few seconds after joining. Every guide starts on, nothing is asked.

## Changing or removing mine

Regular JSON patches in `assets/<yourmod>/patches/`, paths count `objectives` from 0:

```json
[
  { "op": "replace", "path": "/objectives/3/goal/quantity", "value": 12, "file": "handy:config/guide/chapters/01-firstday.json" },
  { "op": "remove", "path": "/objectives/5", "file": "handy:config/guide/chapters/02-settlingin.json" },
  { "op": "replace", "path": "/objectives", "value": [], "file": "handy:config/guide/chapters/06-smithing.json" }
]
```

That's more dry grass, one step less and no Smithing at all, a chapter with no steps isn't shown and the ones requiring it just open. Steps you add to my chapters take their text from `handy:`, so ship it in your own `assets/handy/lang/en.json`, though your own chapter is usually less of a headache.

## Talking to Handy from code

Say your mod adds a kiln and you want a "Fire your kiln" step, Handy can't see inside your kiln so you tell it. In your chapter:

```json5
{ code: "firekiln", goal: { type: "signal", code: "mymod:kiln-fired" } }
```

and in your kiln's code, when it finishes:

```cs
capi.Event.PushEvent("handy:signal", new StringAttribute("mymod:kiln-fired"));
```

A "How do I use this?" button on your kiln that opens my guide right at that step:

```cs
capi.Event.PushEvent("handy:open", new StringAttribute("mymod:pottery/firekiln"));
```

Only show your own hints until the player made a knife:

```cs
var tree = new TreeAttribute();
tree.SetString("step", "firstday/knife");
capi.Event.PushEvent("handy:query", tree);
if (!tree.GetBool("done")) ShowMyHints();   // tree also gets "current", the step on the panel
```

Do something when a step gets done, like a little chat message:

```cs
capi.Event.RegisterEventBusListener((string name, ref EnumHandling h, IAttribute data) =>
{
    if ((data as ITreeAttribute)?.GetString("step") == "copper/smelt") capi.ShowChatMessage("Your first copper!");
}, filterByEventName: "handy:stepdone");
```

(`handy:chapteropened` works the same with `chapter`.) Step ids are `chapter/step`, with your domain in front for your chapters, and none of this needs a reference to my dll, without Handy it just does nothing. Handy is client only, so a server side kiln has to tell the client first.
