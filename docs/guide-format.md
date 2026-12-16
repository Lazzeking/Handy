# Writing guide chapters

A chapter is one JSON5 file in `config/guide/chapters/` with its text in `lang/en.json` (hooking it into your mod is in [modding.md](modding.md)). Bad references and conditions get a warning in the client log, a mispelled field is just ignored so double check those.

## Chapter

```json5
{
  code: "firstday",
  order: 1,                  // within its guide: every mod's chapters make up that mod's guide
  icon: { type: "item", code: "knife-generic-flint" },
  requires: [],              // chapters whose key steps open this one, "othermod:chapter" for someone else's (met when the player turned that guide off)
  objectives: [ /* steps */ ]
}
```

## Steps

Only `code` and `goal` are required, asking for more than one of something gives a counter:

```json5
{
  code: "axe",
  key: true,
  icon: { type: "item", code: "axe-flint" },
  handbook: "craftinginfo-knapping",
  stages: [
    { code: "surface", needs: [{ attribute: "knappable", quantity: 2, keep: 1, name: "handy:need-knappable" }] },
    { code: "chip", when: { type: "block", match: ["knappingsurface"], mode: "present" }, pick: ["axehead-*"] },
    { code: "craft", when: { type: "have", match: ["axehead-*"] }, needs: [{ match: ["stick"] }] }
  ],
  goal: { type: "have", match: ["axe-*"] }
}
```

| Field | Default | Meaning |
|---|---|---|
| `code` | required | Unique in the chapter, [text keys](#text) come from it |
| `key` | `false` | Needed to open the next chapter |
| `optional` | `false` | Shown as "Optional" |
| `needsMap` | `false` | Left out of the guide when the server turns the world map off for the player |
| `revealWhen` | none | A [condition](#conditions), the step stays hidden until it holds once, a chapter of only these opens with the first |
| `icon` | none | `{ type: "item" or "block", code }` |
| `handbook` | none | Page for the handbook link |
| `requires` | `[]` | Steps first, `"plant"` or `"settlingin/armor"` |
| `needs` | none | Stuff to have in hand, see [needs](#needs) |
| `gather` | none | Steps whose needs get gathered up front |
| `stages` | none | See [stages](#stages) |
| `goal` | required | A [condition](#conditions), done for good once it holds (`gather` steps can skip it) |
| `recipe` | the icon | Items whose crafting grid is shown, `[]` for none |
| `recipeUse` | none | Items shown for an ingredient instead of cycling every match |
| `examples` | none | Items that all do the job, the icon cycles them |
| `readout` | none | `"cellar"` for the live cellar readout |

## Needs

A need is a [`have` condition](#conditions) without the `type`:

```json5
{ match: ["stick"] }
{ attribute: "knappable", quantity: 2, keep: 1, name: "handy:need-knappable" }
{ match: ["cattailtops", "papyrustops"], quantity: 10, sameKind: true, name: "handy:need-reeds" }
```

`keep` isn't used up (the stone you hit with), `sameKind` means all one kind and `name` is the label when several items fit, with where to find it in `<name>-hint` and `-about` (or `<modid>:need-<item>`). Put needs on the stage that uses them, the panel asks for all of them before work starts and then only the current stage's, and a `gather: ["knife", "axe"]` step adds up several steps' needs (kept ones count once).

## Stages

A `code`, a `when` [condition](#conditions) (the first can skip it), `needs`, `pick` for recipes to light up in the knapping or clay picker, which also gives the step its replay, and `gridGhost: true` to show the step's crafting recipe faded into the empty slots of the crafting grid, made from the player's own stuff (the knife, the axe and most other grid crafts do this). It picks from the step's `recipe` list (or its icon), and only a recipe the player can fully make right now, so a step with two grid crafts (hay, then the bed) shows the right one at each stage. The panel shows the furthest stage whose `when` holds.

## Conditions

```json5
// Inventory, including the cursor and crafting grid
{ type: "have", match: ["knife-generic-*"] }
{ type: "have", match: ["crock-*"], attributes: { sealed: true } }   // the stack's attributes
{ type: "have", attribute: "knappable", quantity: 2 }                // the item type's attribute is true
{ type: "have", nutrition: true }                                    // anything edible
{ type: "have", match: ["basket-normal-*"], slot: "bag" }            // in a bag slot

// Blocks within `radius` (8)
{ type: "block", match: ["firepit-lit"] }                      // new since the last look
{ type: "block", match: ["knappingsurface"], mode: "present" } // there right now

// The room you're in
{ type: "room", lenient: true }   // crude doors and one gap are fine
{ type: "room", enclosed: true, contains: ["bed-*"] }
{ type: "room", cellarQuality: 0.9 }

// Something alive within `radius` (8), animals, monsters, traders
{ type: "entity", match: ["wolf-*", "bear-*"], radius: 12 }

// What's going on in the world
{ type: "world", is: "night" }       // also storm, stormsoon (the chat warning is out), spring, summer, fall, winter, keepinventory

{ type: "manual" }                               // you tick it
{ type: "signal", code: "mymod:kiln-fired" }     // another mod says so, see modding.md
{ type: "signal", code: "handy:map-opened" }     // Handy's own: the big map was opened (handy:waypoint-added when a waypoint is added on it)
{ type: "signal", code: "handy:prospected" }    // Handy's own: a prospecting pick gave a reading
{ type: "signal", code: "handy:traded" }        // Handy's own: a trader's shop was opened
{ type: "signal", code: "handy:died" }          // Handy's own: the player died
{ type: "objective", code: "settlingin/armor" }  // another step is done

// How the player is doing
{ type: "player", stat: "bodyTemp", below: 36 }   // degrees, 37 is normal and freezing starts around 35
{ type: "player", stat: "health", below: 0.4 }    // health, saturation and stability are 0 to 1
{ type: "player", stat: "freeSlots", below: 1 }    // empty hotbar and bag slots
{ type: "player", stat: "wornTools", above: 0.5 }  // kinds of tool where all you've got is under 15%, stays until there's one over half
{ type: "player", stat: "deathDistance", below: 5 } // blocks to where you last died
{ anyOf: [] }  { allOf: [] }  { not: {} }
```

`match` takes `*` wildcards, loose on purpose so a copper knife ticks the knife step too.

Blocks get looked at in the background, a full look takes about a second, so a block step can take a second or two to tick. A step only starts watching for new blocks once it could tick, so a firepit that was already lit before doesn't count. Keep `radius` small: the work goes with its cube, 16 (the max) is 8 times the work of 8.

`revealWhen` with a `player` condition is how the Staying Alive chapter works, a step about warming up only shows up once you actually get cold, so nobody reads a wall of survival tips on day one, and it doesn't have to be `player`, a block, an item, an animal walking by or the season changing all work too.

A step in a chapter that isn't open yet can still get revealed, it just shows up once the chapter opens. A hidden `key` step doesn't hold up the next chapter until it's been revealed.

`player` goals don't count straight after a respawn, dying fills everything back up and that isn't fixing anything, so the stat has to dip and come back first.

Every code in a chapter gets looked up when a world loads, and anything that doesn't exist ends up in one warning in the client log.

## Text

| Key | Used for |
|---|---|
| `chapter-<chapter>-title` | Tab and heading |
| `obj-<chapter>-<step>-title` | Step name |
| `obj-<chapter>-<step>-goal` | Why bother, one line |
| `obj-<chapter>-<step>-tips` | How to do it |
| `obj-<chapter>-<step>-stage-<stage>` (+ `-hint`) | Panel text for a stage |
| `stage-<stage>` (+ `-hint`) | Shared stage text: `surface`, `chip`, `craft`, `start`, `shape`, `fire` |
| `obj-<chapter>-<step>-hudtip` | Panel tip for a step without stages |
| `obj-<chapter>-<step>-examples` | Line above the examples |
| `obj-<chapter>-<step>-note` | Grey note under the grid |
| `obj-<chapter>-<step>-done` (+ `-done2`, `-done3`...) | What the panel says when it's done, one picked at random along with Handy's own ("Done", "Nailed it!"...) |
| `<need>-hint`, `<need>-about` | Where to find a need |

Handbook markup works (links do nothing on the panel), and write like you're helping a friend, if a tip reads like a manual its probably to long.
