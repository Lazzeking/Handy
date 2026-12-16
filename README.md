# Handy

I made this while teaching the game to a friend, the tutorial wasn't helping him much and he ended up relying on me and on videos online, so now a small panel under your minimap tells you the one thing to do right now and ticks it off when you do it, from your first day to copper smithing.

K opens the full guide, Ctrl+K plays a little 3D replay of knapping or clay forming and Shift+K hides the panel untill you want it back, stuff you already did gets ticked and you can skip chapters you know. It replaces the game's tutorial and only runs on your side so any server works, for Vintage Story 1.22.x.

## Settings

In `ModConfig/handy.json`:

- `TrackerEnabled`: the panel, on by default
- `CellarReadoutAlways`: cellar readout in any room, off by default
- `ShowProgressCounts`: counters like "63 / 180", on by default
- `DisableVanillaTutorial`: turns off the game's tutorial, on by default
- `Jokes`: the odd joke in the guide and the replays, on by default

## Modding and building

Adding your own chapters or changing mine from your mod is in [docs/modding.md](docs/modding.md) and what goes in a chapter is in [docs/guide-format.md](docs/guide-format.md), if your curious how it works there's [docs/design.md](docs/design.md) and the reusable bits are in [docs/libraries.md](docs/libraries.md).

`dotnet build` for dev, `-c Release` for the zip, `-c ReleaseToMods` to drop it in your `Mods` folder (Flatpak install expected, otherwise set `VINTAGE_STORY` and `VINTAGE_STORY_DATA`), and `tools/test-instance.sh <name> [mod ...]` for a clean test game.

## Credits

The replays started from Create's Ponder for Minecraft, then i found [Ponder](https://mods.vintagestory.at/ponder) by breadUwU for VS which showed it could be done here too, its source isn't out there so this one is written from scratch on the game's own knapping and clay forming rules.
