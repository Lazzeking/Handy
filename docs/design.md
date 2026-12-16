# How Handy works

The handbook tells you everything about a pit kiln except that you should make one, and the vanilla tutorial just stops after a bit, so Handy tells you what to do next and why.

Nothing is locked or in a fixed order, steps tick when you do the thing (or on join if you already did), tips are always visible (only the long "what is this item" text hides behind a (?)), later chapters stay hidden so its one thing at a time, there are no rewards so progress can live on the client, and it looks like the game, no custom art.

## The panel and the guide

The panel shows "Gather: ..." while something's missing, then the current stage with a tip and counter, picking the step you follow, otherwise the next required one, otherwise the next optional one. Shift+K hides it for good (`TrackerEnabled`).

The guide (K) shows the current step in full, goal, "Now:", "You need" (crossed out when you have it), tips, crafting grid and replay, the rest stay short with "Follow" or "Do again". Its pause button shares the handbook's setting. A chapter opens once the key steps (!!) of the one before are done or skipped, hidden chapters still tick in the backround.

## Chapters

The real thing is in `assets/handy/config/guide/chapters/` and `lang/en.json`, !! means key:

1. **First Day**: gather materials, knife !!, axe !!, dry grass, basket, reed chest, food, firewood, firepit !!, torch, spear, shelter
2. **Settling In**: shovel !!, settle down !!, mark your base on the map (only with the map on), bed, ground storage, light your base, hunt, cook meat !!, temporal storm, improvised armor
3. **Clay & Fire**: clay !!, bowl, cooking pot, fire your pottery !!, cook a meal !!, storage vessel, fire clay
4. **Food That Lasts**: hoe, seeds, plant !!, harvest, fence, cellar !!, crock, rope
5. **Copper**: find copper !!, pan, tongs !!, charcoal !!, crucible, tool molds, smelt !!, pickaxe !!, hammer, mine ore
6. **Smithing**: anvil !!, forge, saw !!, barrel, leather

## How it checks

All client side, inventory for "have", an 8 block scan for blocks ("appears" only counts new ones so ruins don't tick your torch), the game's `RoomRegistry` for rooms plus a lenient shelter check for the first night, and a button or Ctrl+K for what can't be seen. The cellar readout uses the game's spoilage maths (100% = holds 5 degrees) and says what's wrong:

```
quality = IsSmallRoom ? 1 - 0.4 * skylightRatio - 0.5 * clamp(NonCoolingWalls / CoolingWalls, 0, 1) : 0
```

## Saved progress

One file per world and player in ModData, done stays done even if you lose the item.

## Replays

Built from the recipe so modded ones work too, knapping traces the outline and drops cut off bits like the game, clay goes up layer by layer, and it pauses when scrolled out of view. The engine is Handywork, see [libraries.md](libraries.md).

## Done lines

A finished step on the panel doesn't always say "Done", it picks one of the step's own `<step>-done`, `-done2`... or the shared `done`, `done2`... at random, so the knife can be "Look at you, a whole knife!" and other mods can give theirs some too.

## Jokes

All rare or set off by you so they never get in the way, and all in `Gui/Jokes.cs` and `ScenePlayer` (`Jokes` in the config turns them off). A step can have joke tips (`<step>-joke`, `-joke2`...) that show grey under the real tips about one visit in four. Finishing 3 steps you could see in 20 seconds (not right after joining, when the guide catches up), dying before the first day is done or opening the same handbook page 5 times gets a remark in the game's discovery text at the top. In the replays about one run in 20 knocks a bit of the shape off (or dents the clay), holds and puts it back, about one in 25 a chip flies at you and bonks the glass, spinning it hard makes it wobble, and the Konami code while a replay is open turns the chips into flowers.

To try them without waiting for the dice, Debug builds and tools/test-instance.sh have `.handyjoke <name>` (mishap, bonk, dizzy, flowers, tip, rush, death, handbook), the replay ones go off on the next replay thats playing and tip toggles "always".

## Still open

Ticking the temporal storm step by itself after your first storm.
