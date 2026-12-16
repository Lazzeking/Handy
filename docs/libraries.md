# DrifterUI and Handywork

Two parts of this mod could one day go out on their own as libraries, for now they live here but they're easy to swap out, and neither knows the guide exists, why should they?

**DrifterUI** (`src/DrifterUI/`, `Handy.DrifterUI`) is small GUI pieces that look like vanilla: dividers, links that don't get their last letter chopped off, buttons and crossed out text in rich text, item icons that open the handbook, recipe rows like the handbook's, a glow for slots, recipes faded into the crafting grid made of your own items, windows that pause like the handbook (sharing its setting), a dropdown that sits in the title bar instead of the title, vertical tabs that actually fit their names, the shared text styles and hotkeys that fire once per press (that was a nightmare)

**Handywork** (`src/Handywork/`, `Handy.Handywork`) is knapping and clay forming (atleast for now): the replays and lighting up the right recipe in the game's picker, it uses DriferUI so in future that's a dependency

Handy plugs in from `Core` with `SlotGlow.Start`/`ShouldGlow`/`Log` (plus applying `SlotGlow.InventorySlots` with Harmony), `HotkeyPress`, the picker's recipe function and `Handywork.Text.Domain` for the lang file, and the step glue lives in `Gui/SceneLibrary.cs` and `Gui/GuiDialogReplay.cs`, so that's all i'd touch to pull them out.

Every name they borrow from the game (block codes, texture keys, sounds, settings, the picker's private field) sits in their own `Vanilla.cs`, with a `Check` that lists what's gone, Handy runs those at every world load and logs whatever's missing. After a game update that's the file to look at. Nothing in them subclasses the game's GUI components or reaches into their protected bits, so a game update can only make a feature fall back, not crash.
