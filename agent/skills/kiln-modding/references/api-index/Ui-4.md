# Ui (Kiln.Ui): part 4 of 5

## UiDraw — Immediate-mode drawing inside a Kiln window or a frame handler (a small wrapper over Dear ImGui).
- `ActionButton(string label, UiButtonKind kind = UiButtonKind.Primary, UiWidgetOptions options = default(UiWidgetOptions)) -> bool` `1.0.0` — A button in the game's look: the gold-trimmed stone for the main action (`UiButtonKind.Primary`), the plain stone...
- `BeginChild(string id, float width = 0, float height = 0) -> bool` — A scrolling region (call `UiDraw.EndChild` always).
- `BeginChild(string id, float width, float height, UiChildFlags flags, UiWindowFlags windowFlags = UiWindowFlags.None) -> bool` — A child region (call `UiDraw.EndChild` always).
- `BeginControlledTab(string label, bool select) -> bool` `0.2.17` — A tab of a tab bar (`UiDraw.BeginTabBar`) that code can select: with `select` it becomes the selected tab (from this...
- `BeginGamePanel(string id, UiPanelStyle style, float width = 0, float height = 0) -> bool` `1.0.0` — A panel in the game's look (a child region: `style`'s surface, pattern and frame), `width` x `height` UI units (0...
- `BeginTab(string label) -> bool` — A tab of the tab bar; true while it is the selected one (then draw its contents and call `UiDraw.EndTab`).
- `BeginTabBar(string id) -> bool` — Starts a tab bar; true when it is shown (then add tabs with `UiDraw.BeginTab` and end it with `UiDraw.EndTabBar`).
- `BeginTable(string id, params string[] columns) -> bool` — A table; returns false when hidden (then skip the rows).
- `BeginTableWith(string id, UiTableOptions? options, params UiTableColumn[] columns) -> bool` `0.2.60` — `UiDraw.BeginTableWith` with `options` (null: the defaults), for a table without Kiln's header row...
- `BeginTableWith(string id, params UiTableColumn[] columns) -> bool` `0.2.60` — A table with described columns; returns false when hidden (then skip the rows).
- `Button(string label, float width = 0, float height = 0) -> bool` — A button; true on the frame it is clicked.
- `ButtonHeld(UiMouseButton button = UiMouseButton.Left) -> bool` `0.2.13` — `button` is held down now (pressed in an earlier frame or this one, not yet released), wherever the pointer is.
- `Capturing { get; } -> bool` — Kiln captures mouse and keyboard right now.
- `Card(string id, in UiCardContent card, UiWidgetOptions options = default(UiWidgetOptions)) -> bool` `1.0.0` — A card (an image, a small capitals caption over a title, a second line).
- `CellAlign(TextAlign align, float width) -> void` `0.2.60` — Moves the cursor so the next widget, `width` pixels wide, sits at the left, centre or right of the space left on the...
- `CharacterPreview(UiCharacterPreview preview, float width = 0, float height = 0) -> void` `0.2.35` — Draws a character preview through its kiln.ui image, or nothing before a frame exists.
- `Checkbox(string label, ref bool value) -> bool` — A check box; true on the frame `value` was toggled.
- `CheckOption(string label, ref bool value, UiWidgetOptions options = default(UiWidgetOptions)) -> bool` `1.0.0` — A check box in the game's look with `label` after it.
- `CloseScreen() -> void` — Closes the `UiScreen` being drawn (inside its draw callback).
- `CollapsingHeader(string label, bool defaultOpen = false) -> bool` — A header that folds what follows it; true while it is open.
- `ColorPicker(string id, ref Color color, ReadOnlySpan<Color> swatches = default(ReadOnlySpan<Color>), float size = 0) -> bool` `0.2.54` — A colour picker: a square to pick saturation (left to right) and brightness (top to bottom), a bar beside it to pick...
- `Combo(string label, ref int index, IReadOnlyList<string> items) -> bool` — A drop-down list; true when `index` changed.
- `CurrentScreen { get; } -> UiScreen?` — The `UiScreen` being drawn, if any.
- `Cursor { get; } -> UiCursor` — Where the next widget goes and the space left.
- `DefaultFocus() -> void` — The widget drawn last gets the gamepad / keyboard focus when its window appears.
- `DeltaSeconds { get; } -> float` — Seconds since the previous overlay frame.
- `DragSource(string kind, string payload, string? preview = null) -> bool` `0.2.13` — Makes the widget drawn last a drag source (Dear ImGui's drag and drop): press it and move, and while the button is...
- `DrawRect(UiLayer layer, float x0, float y0, float x1, float y1, Color color, float rounding = 0, float thickness = 0) -> void` — A rectangle on `layer` (screen pixels).
- `DrawRect(float x0, float y0, float x1, float y1, Color color, float rounding = 0, bool filled = true) -> void` — A rectangle between two corners in screen pixels, over everything: filled, or only its outline.
- `DrawText(UiLayer layer, float x, float y, string text, Color color, float size = 0, float wrap = 0) -> void` — Text on `layer` at (x, y) screen pixels; size 0 = the current font size; wrap > 0 wraps at that width.
- `DrawText(float x, float y, string text, Color? color = null, float size = 0) -> void` — Text at (`x`, `y`) screen pixels, over everything.
- `Dropdown(string label, ref int index, IReadOnlyList<string> choices, UiWidgetOptions options = default(UiWidgetOptions)) -> bool` `1.0.0` — A drop-down in the game's look: the chosen one of `choices` in a sunken box with a chevron; a click, A or Enter...
- `DropTarget(string kind) -> string?` `0.2.13` — Makes the widget drawn last a drop target for payloads of `kind` (Dear ImGui's drag and drop): the payload's text on...
- `EndChild() -> void` — Ends a child region begun with `BeginChild`; call it whether or not the region was shown.
- `EndGamePanel() -> void` `1.0.0` — Ends a panel `UiDraw.BeginGamePanel` returned true for.
- `EndTab() -> void` — Ends a tab that `UiDraw.BeginTab` returned true for.
- `EndTabBar() -> void` — Ends a tab bar that `UiDraw.BeginTabBar` returned true for.
- `EndTable() -> void` — Ends a table that `UiDraw.BeginTable` or `UiDraw.BeginTableWith` returned true for.
- `FocusKeyboardHere(int offset = 0) -> void` — The keyboard goes to the next widget (a text field: type into it at once).
- `FocusRing(float x0, float y0, float x1, float y1) -> void` `1.0.0` — The focus outline (gold, outside the rectangle) around (`x0`, `y0`)-(`x1`, `y1`) screen pixels, for rows a page...
- `Font(UiFont font) -> UiDraw.FontChoice` — Text drawn inside the scope uses `font` at the current size: `using (ui.Font(UiFont.GameBold)) ui.Text("MODS");`.
- `FontSize(float size) -> UiDraw.FontScope` — Text drawn inside the scope uses `size` pixels at UI scale 1 (the scale applies on top)...
- `FrameNumber { get; } -> ulong` — Overlay frames since start.
- `HasBlockWidgets { get; } -> bool` `0.2.17` — Whether this Kiln has the calls below (kiln.ui.blocks); without it they fall back to the plain ones and a tab or...
- `HasLayout { get; } -> bool` — This kiln.ui has the layout calls in this file (version 3).
- `Height { get; } -> float` — Screen height in pixels (`UiDraw.Width` is the width).
- `HeldMods { get; } -> KeyMods` — The modifier keys held now: Ctrl, Shift and Alt as Dear ImGui's io has them this frame (`KeyCtrl`, `KeyShift`...
- `HintBar(IReadOnlyList<UiHint> hints) -> int` `1.0.0` — A row of hints (the shell's footer, a dialog's foot), each the last-used device's key caps or controller glyph and...
- `Id(string id) -> UiDraw.IdScope` — Scopes widget ids (needed when the same label appears twice).
- `Image(UiImage image, float width = 0, float height = 0) -> void` — Draws an image (`Ui.LoadImage`, or an item's icon from `Ui.ItemImage`); 0 = its own size (scaled by `UiDraw.Scale`).
- `ImageButton(string id, UiImage image, float width = 0, float height = 0) -> bool` — An image as a button; true when clicked.
- `ImageButtonTrimmed(string id, UiImage image, float width, float height) -> bool` `0.2.8` — An image as a button, like `UiDraw.ImageButton`, showing only its art, fitted inside the image's box (see...
- `ImagePart(UiImage image, float width, float height, float u0, float v0, float u1, float v1) -> void` `0.2.8` — Draws part of an image (since 0.2.0-dev.29.16): the rectangle (`u0`, `v0`) to (`u1`, `v1`) in texture coordinates...
- `ImageTrimmed(UiImage image, float width, float height) -> void` `0.2.8` — Draws only an image's art (since 0.2.0-dev.29.16), otherwise like `UiDraw.Image`: the transparent margin around it...
- `InfoLine(string text, UiWidgetOptions options = default(UiWidgetOptions)) -> UiWidgetResult` `1.0.0` — The design's tooltip surface with `text` drawn in the layout at the cursor (an inspector line beside a form), not as...
- `InfoTip(string text, UiWidgetOptions options = default(UiWidgetOptions)) -> UiWidgetResult` `1.0.0` — The design's tooltip (the pop-up surface with a gold-brown edge and a tail) with `text`, over the widget drawn last...
- `InputMultiline(string label, ref string value, int maxBytes = 4096, float width = -1, float height = 0) -> bool` — A multi-line text field (at most `maxBytes` UTF-8 bytes).
- `InputText(string label, ref string value, int maxBytes = 256) -> bool` — A one-line text field editing `value` (at most `maxBytes` UTF-8 bytes).
- `ItemActive { get; } -> bool` `0.2.67` — The widget drawn last is in use right now: a button held down (by the mouse, or Space / A / Cross while it has the...
- `ItemClicked(UiMouseButton button = UiMouseButton.Left) -> bool` — True on the frame `button` went down over the widget drawn last: `if (ui.Button("Item"))` answers a left click...
- `ItemHovered { get; } -> bool` — The mouse is over the widget drawn last.
- `ItemIcon(ItemId item, float size = 0) -> void` `0.2.7` — Draws the game's own icon of `item` (since 0.2.0-dev.29.15), `size` pixels square (0: 64 times `UiDraw.Scale`), as...
- `ItemIconAsShown(ItemId item, float size = 0) -> void` `0.2.34` — Draws the icon the game shows for `item` (since 0.2.0-dev.32.1): `UiDraw.ItemIcon` of `Items.ShownAs`.
- `ItemIconTrimmed(ItemId item, float size) -> void` `0.2.8` — Draws the game's own icon of `item` like `UiDraw.ItemIcon`, but only its art (since 0.2.0-dev.29.16): the game's...
- `ItemIconTrimmedAsShown(ItemId item, float size) -> void` `0.2.34` — `UiDraw.ItemIconTrimmed` of the item the game shows for `item` (`Items.ShownAs`; since 0.2.0-dev.32.1), as...
- `ItemSlotTile(string id, UiImage? icon, Color? rarity = null, UiWidgetOptions options = default(UiWidgetOptions)) -> bool` `1.0.0` — The game's item slot with `icon` in it (an item's icon from `Ui.ItemImage`, or an image; null: empty), its shape and...
- `KeyHint(UiHintAction action, string label) -> bool` `1.0.0` — One key cap or controller glyph for `action` (the device the player used last: see `UiWidgets.Input`) and `label`...
- `KeyPressed(KeyBinding binding) -> bool` `1.0.0` — True once for every press of `binding`'s key since the last call (`KeyBinding.TakePresses`): a window key...
- `KeyPressed(UiKey key, bool repeat = false, bool claim = false) -> bool` — `key` went down this frame (only while Kiln has the input).
- `LastItem { get; } -> UiItem` — The rectangle and state of the widget drawn last.
- `LastItemState { get; } -> UiItemState` `0.2.17` — The edit state of the widget drawn last; `UiItemState.None` on a Kiln without kiln.ui.blocks.
- `LastWidget { get; } -> UiWidgetState` `1.0.0` — The game-look widget drawn last (after a `UiScrollList`: the list): what it did this frame...
- `ListCaption(string caption, string? trailing = null) -> void` `1.0.0` — A section caption: inside a `UiScrollList`, the next row's place with the divider's look at its foot (`caption` in...
- `ListRow(string id, in UiRowContent row, UiWidgetOptions options = default(UiWidgetOptions)) -> bool` `1.0.0` — A library row (82 units: the icon in a 56-unit slot, the name, a second line, a right-aligned text and a state...
- `Look(UiStyle style) -> UiDraw.LookScope` — Switches the look (the player's, the game's, Kiln's) for the windows begun inside the scope...
- `MeasureHintBar(IReadOnlyList<UiHint> hints) -> (float Width, float Height)` `1.0.0` — The size in pixels `UiDraw.HintBar` draws `hints` with at the cursor: every hint, with the key caps or controller...
- `MeasureStyledText(string text, GameTextStyle style, float size = 0) -> (float Width, float Height)` `1.0.0` — The size in pixels `UiDraw.StyledText` draws `text` at; (0, 0) outside a draw callback or without kiln.ui.theme.
- `MeasureText(string text, float size = 0) -> (float Width, float Height)` — The size in pixels of `text` at `size` (0 = the current font size).
- `MeasureText(string text, float size, float wrap) -> (float Width, float Height)` — The size of `text` in the current font (size 0 = current size), wrapped at `wrap` when > 0.
- `MenuOpen { get; } -> bool` — The Kiln menu is open (input belongs to Kiln).
- `Meter(string id, float fraction, string? label = null, UiWidgetOptions options = default(UiWidgetOptions)) -> UiWidgetResult` `1.0.0` — A progress bar in the game's look (its loading-bar art) filled to `fraction` (0 to 1) with `label` after it ("3 /...
- `ModFont(UiFontFile font) -> UiDraw.FontChoice` `0.2.8` — Text drawn inside the scope uses a mod's font at the current size.
- `NextColumn() -> bool` — Moves to the next cell of the row; false when that column is not visible.
- `NextItemWidth(float width) -> void` — The width of the next widget (pixels; negative = the rest of the line minus that much).
- `NextRow() -> void` — Starts a new table row (after `UiDraw.BeginTable` or `UiDraw.BeginTableWith`).
- `NineSlice(UiGameArt art, float x0, float y0, float x1, float y1, Color? tint = null, UiLayer layer = UiLayer.Window, UiNineSliceOptions? options = null) -> bool` `1.0.0` — Draws a piece of the game's art over (x0, y0)-(x1, y1) screen pixels on `layer`: in nine pieces with its own border...
- `NineSliceImage(UiImage image, float x0, float y0, float x1, float y1, UiNineSliceOptions options, Color? tint = null, UiLayer layer = UiLayer.Window) -> bool` `1.0.0` — `UiDraw.NineSlice` for a mod's own image (`Ui.LoadImage`): give its border in `options`.
- `Palette { get; } -> UiPalette` `0.2.8` — The colours of the look in use here (the player's outside any `UiDraw.Look`): draw your own shapes and text to match it.
- `PlaceNextWidget(float x0, float y0, float x1, float y1) -> void` `1.0.0` — The next game-look widget fills (`x0`, `y0`)-(`x1`, `y1`) screen pixels instead of going at the cursor, for a page...
- `Pointer { get; } -> Vector2?` `0.2.13` — The pointer (the mouse cursor) now, in the overlay's pixels: the space `UiDraw.DrawRect`, `UiDraw.DrawText`...
- `Progress(float fraction, string? overlay = null, float width = -1, float height = 0) -> void` — A progress bar for `fraction` (0 to 1, clamped) with optional text over it.
- `PushColor(UiColorSlot slot, Color color) -> UiDraw.PopScope` — A colour of the current look until the scope ends: `using (ui.PushColor(UiColorSlot.Text, gold)) ...`.
- `PushVar(UiStyleVar var, float x, float y = 0) -> UiDraw.PopScope` — A spacing or rounding of the current look until the scope ends (y is ignored for one-value vars).
- `RepeatButton(string label, float width = 0, float height = 0) -> bool` `0.2.67` — A button (as `UiDraw.Button`) that repeats while it is held: true on the frame it is pressed, then again as a held...
- `Row(params string[] cells) -> void` — Starts a row and fills its cells with `cells` as text.
- `SameLine(float offset = 0, float spacing = -1) -> void` — Puts the next widget on the same line.
- `Scale { get; } -> float` — UI scale: pixels per unit of the look in effect here; multiply your own pixel sizes by it.
- `ScrollHere(float ratio = 0.5) -> void` — Scrolls the current window so the cursor sits at `ratio` (0 top, 0.5 middle, 1 bottom).
- `SearchField(string id, ref string text, string placeholder = "", UiWidgetOptions options = default(UiWidgetOptions)) -> bool` `1.0.0` — A search box in the game's look: the magnifier, `placeholder` while it is empty, and an "X" inside its right end...
- `SectionDivider(string caption, string? trailing = null) -> void` `1.0.0` — A section caption in gold capitals, the diamond-tipped rule, and `trailing` in muted type at its right end; an empty...
- `Selectable(string label, bool selected = false) -> bool` — A selectable row that fills the line's width; true on the frame it is clicked.
- `Selectable(string label, bool selected, float width, float height = 0, UiSelectableFlags flags = UiSelectableFlags.None) -> bool` — A selectable row of a size (0 = the rest of the line / one text line).
- `Separator() -> void` — A horizontal line.
- `Separator(string text) -> void` — A horizontal line with `text` in it.
- `SetCursor(float x, float y) -> void` — Moves the next widget to (x, y), window-local like `UiCursor.X`.
- `SetNextItemOpen(bool open) -> void` `0.2.17` — Opens or closes the next `UiDraw.TreeNode` this frame, whatever the player did before.
- `ShowFocus() -> void` `1.0.0` — Shows the keyboard and controller focus now (the gold outline on the focused widget), as a d-pad or arrow press...
- `Slider(string label, ref float value, float min, float max) -> bool` — A slider for a float between `min` and `max`; true on the frame `value` changed.
- `Slider(string label, ref int value, int min, int max) -> bool` — A slider for an integer between `min` and `max`; true on the frame `value` changed.
- `SmallButton(string label) -> bool` — A small button (no frame padding, fits a line of text); true on the frame it is clicked.
- `Space(float width, float height) -> void` — Empty space.
- `Spacing() -> void` — A small vertical gap.
- `StateBadge(string text, UiTone tone, UiWidgetOptions options = default(UiWidgetOptions)) -> UiWidgetResult` `1.0.0` — A state badge: `tone`'s glyph and `text` in its colour on a tinted ground ("On", "Needs restart").
- `StyledText(float x, float y, string text, GameTextStyle style, float size = 0, TextAlign align = TextAlign.Left, UiLayer layer = UiLayer.Window) -> void` `1.0.0` — Text in one of the game's or Kiln's text styles (`GameTextStyle.Ui*`: the design's type scale at the UI scale and...
- `TableSort() -> UiTableSort?` `1.0.0` — A sortable table's current sort: the sorted column and its direction, and whether it is new this frame...
- `TabStrip(string id, IReadOnlyList<string> labels, ref int selected, UiWidgetOptions options = default(UiWidgetOptions)) -> bool` `1.0.0` — Tabs in the game's look: `labels` as letter-spaced capitals over a rule, the chosen one in ink with the gold rule...
- `Text(Color color, string text) -> void` — A line of text in `color`.
- `Text(string text) -> void` — A line of text.
- `TextBox(string label, ref string text, string placeholder = "", int maxBytes = 256, UiWidgetOptions options = default(UiWidgetOptions)) -> bool` `1.0.0` — A one-line text field in the game's look editing `text` (at most `maxBytes` UTF-8 bytes, 2..65536), with...
- `TextDisabled(string text) -> void` — A line of text in the look's disabled (greyed) colour.
- `TextField(string label, ref string value, int maxBytes, UiTextFieldFlags flags = UiTextFieldFlags.None, float width = 0, float height = 0) -> bool` `0.2.17` — A text field editing `value` (at most `maxBytes` UTF-8 bytes, 2..65536), with `flags` and a size in pixels (0: the...
- `TextWrapped(string text) -> void` — Text that wraps at the right edge of the window.
- `Theme(UiTheme theme) -> UiDraw.LookScope` `0.2.8` — Switches to a mod's theme for the windows begun (and the text drawn) inside the scope...
- `Toggle(string label, ref bool value, UiWidgetOptions options = default(UiWidgetOptions)) -> bool` `1.0.0` — The game's switch, with `label` after it (a label of only an id, "##sound", shows the state's word: On / Off in the...
- `TokenLook() -> UiTokenScope` `1.0.0` — Until the scope ends, plain ImGui widgets drawn here take Kiln's game look from the tokens in effect: opaque...
- `TokenOverride(UiTokenOverride changes) -> UiTokenScope` `1.0.0` — Until the scope ends, `changes` replace the tokens in effect for what this callback draws (Kiln's widgets...
- `Tooltip(string text) -> void` — Shows `text` as a tooltip while the previous widget is hovered.
- `TreeNode(string label) -> bool` — A tree node; call `UiDraw.TreePop` when it returns true.
- `TreePop() -> void` — Ends a `UiDraw.TreeNode` that returned true.
- `ValueRow(string key, string value, UiWidgetOptions options = default(UiWidgetOptions)) -> UiWidgetResult` `1.0.0` — A key and value pair over a hairline (the key in the secondary colour on the left, the value right-aligned), as a...
- `ValueSlider(string label, ref float value, UiSliderScale scale, float step = 0, string format = "", UiWidgetOptions options = default(UiWidgetOptions)) -> bool` `1.0.0` — A slider in the game's look over `scale`'s track (`UiSliderScale.Log`, `UiSliderScale.Piecewise`): the knob sits...
- `ValueSlider(string label, ref float value, float min, float max, float step = 0, string format = "", UiWidgetOptions options = default(UiWidgetOptions)) -> bool` `1.0.0` — A slider in the game's look from `min` to `max` in steps of `step` (0: continuous), with the value as text after it...
- `Width { get; } -> float` — Screen size in pixels.
- `WindowMovedByUser { get; } -> bool` `0.2.23` — The player holds the current window to drag it this frame (also while the pointer stays still), as Dear ImGui has...
- `WindowRect { get; } -> (float X, float Y, float Width, float Height)` — Position and size of the current window in pixels.
- `WindowResizedByUser { get; } -> bool` `0.2.23` — The player holds one of the current window's resize grips or borders this frame.

## UiDraw.FontChoice — The scope `UiDraw.Font` returns; dispose it to go back to the earlier font.
- `FontChoice()`
- `FontChoice(bool pushed)`
- `Dispose() -> void` — Ends the font scope, if it was pushed.
- `Pushed { get; } -> bool` — True when the font was pushed; false when it is not loaded or kiln.ui is older than v4.

## UiDraw.FontScope — The scope `UiDraw.FontSize` returns; dispose it to go back to the earlier size.
- `FontScope()`
- `FontScope(bool pushed)`
- `Dispose() -> void` — Ends the font size scope.

## UiDraw.IdScope — The scope `UiDraw.Id` returns; dispose it to leave the id scope.
- `Dispose() -> void` — Ends the id scope.

## UiDraw.LookScope — Ends a `UiDraw.Look` or `UiDraw.Theme`.
- `Dispose() -> void` — Ends the look, if it is still the one on top.

## UiDraw.PopScope — Ends a `UiDraw.PushColor` (kind 1) or `UiDraw.PushVar` (kind 2).
- `PopScope()`
- `PopScope(int kind)`
- `Dispose() -> void` — Takes the colour or spacing off again.

## UiEase `1.0.0` — An easing curve of Kiln's game look (`UiTokens.Ease`).
enum: Standard, Close, Linear, Press

## UiFace `1.0.0` — A face of the game's UI font (Harmonique Display).
enum: Regular, Bold, Italic, BoldItalic

## UiFont — A font for `UiDraw.Font` (kiln.ui v4).
enum: Default, Game, GameBold, GameItalic `1.0.0`, GameBoldItalic `1.0.0`

## UiFontFile `0.2.8` — A mod's font (`Ui.LoadFont`) for its own windows: `using (ui.ModFont(font)) ...` or a theme's `UiThemeSpec.Font`.
- `Bytes { get; } -> int` — The size of its file in bytes.
- `Dispose() -> void` — Frees the font.

## UiGameArt `1.0.0` — One of the game's UI textures, read from the player's own game files at run time (`UiGameLook.Art`, `UiGameLook.ArtAt`).
- `Border { get; } -> (float Left, float Top, float Right, float Bottom)` — The configuration's nine-slice border, left, top, right and bottom, as fractions of the texture; all 0 for a plain...
- `Height { get; } -> int` — Its height in pixels (when ready).
- `Image { get; } -> UiImage?` — The picture as an image, for every place that takes one: a list row's or a card's icon (`UiRowContent.Icon`...
- `Path { get; } -> string` — The field of the game's UI configuration it comes from.
- `State { get; } -> UiArtState` — Whether it draws now.
- `Width { get; } -> int` — Its width in pixels (when ready).

## UiGameLook `1.0.0` — The foundation of Kiln's game-look UI: tokens, the one UI scale, the game's UI art and sounds.
- `static Art(UiArt art) -> UiGameArt?` — A piece of the game's UI art by Kiln's name.
- `static ArtAt(string path) -> UiGameArt?` — Any texture field of the game's UI configuration by its path, a UiTexture or a UiNineSliceTexture...
- `static ArtPaths(string? prefix = null) -> IReadOnlyList<string>` — The dotted paths of the game's UI configuration's texture fields this build declares: the names `UiGameLook.ArtAt`...
- `static Available { get; } -> bool` — Whether kiln.ui.theme is here (a game client whose overlay draws, with this Kiln's kiln.ui).
- `static PadGlyph(UiPadFamily family, UiPadButton button) -> UiGameArt?` — The game's own picture of a controller button for a family: what its hint bars show.
- `static PlaySound(UiSound sound) -> bool` — Plays one of the game's own UI sounds on its Ui scene (the player's UI volume applies).
- `static Preload() -> void` — Starts reading the game's UI configuration, Kiln's art and sounds now (a menu's first open), so the first frames...
- `static Scale { get; } -> UiScaleInfo` — The one UI scale: the game's own pixels per UI unit times the player's Kiln size.
- `static Tokens { get; } -> UiTokens` — The tokens in effect (any thread; inside a draw callback with its `UiDraw.TokenOverride`).

## UiGlyphFamily `1.0.0` — A family of controller glyphs (`UiWidgetInput.Glyphs`).
enum: Auto, Xbox, PlayStation, Switch

## UiHint `1.0.0` — One entry of a hint bar (`UiDraw.HintBar`): "A Select", "B Back".
- `UiHint()`
- `UiHint(UiHintAction Action, string Label, string? Key = null, bool Disabled = false)`
- `Action { get; init; } -> UiHintAction` — The action whose key cap or controller glyph is drawn.
- `Deconstruct(out UiHintAction Action, out string Label, out string? Key, out bool Disabled) -> void`
- `Disabled { get; init; } -> bool` — Shown dimmed: the action is not available now.
- `Equals(UiHint other) -> bool`
- `Key { get; init; } -> string?` — The keyboard legend: "+" separates key caps ("Ctrl+F" draws [Ctrl][F]), and an arrow (U+2190 to U+2193) is drawn as...
- `Label { get; init; } -> string` — The words after it; null or empty: this hint belongs to the next one in the bar ([Q][E] Sections).
- `static operator !=(UiHint left, UiHint right) -> bool`
- `static operator ==(UiHint left, UiHint right) -> bool`

## UiHintAction `1.0.0` — What a key cap or controller glyph stands for (`UiDraw.KeyHint`, `UiHint`).
enum: Confirm, Back, Alt, Search, Previous, Next, LeftTrigger, RightTrigger, Move, Scroll, Menu, View

## UiImage — A PNG image for Kiln windows (`UiDraw.Image`); Dispose frees it (also when the owning mod unloads).
- `Dispose() -> void` — Frees the image.
- `Height { get; } -> int` — The image's height in pixels.
- `Item { get; } -> ItemId?` `0.2.7` — The item whose game icon this image draws (`Ui.ItemImage`), or null for a mod's own picture.
- `Width { get; } -> int` — The image's width in pixels.

## UiInputDevice `1.0.0` — The device the player used last (`UiWidgetInput.Device`).
enum: KeyboardMouse, Gamepad

## UiItem — The widget drawn last (`UiDraw.LastItem`), in screen pixels.
- `UiItem()`
- `UiItem(float MinX, float MinY, float MaxX, float MaxY, bool Hovered, bool Active, bool Focused, bool Clicked, bool Visible, bool Edited, bool Activated, bool Deactivated)`
- `Activated { get; init; } -> bool` — It became active this frame.
- `Active { get; init; } -> bool` — It is held: the mouse is down on it, or a text field is being edited.
- `Clicked { get; init; } -> bool` — The left button went down over it this frame.
- `Deactivated { get; init; } -> bool` — It stopped being active this frame.
- `Edited { get; init; } -> bool` — Its value changed this frame.
- `Focused { get; init; } -> bool` — It has the gamepad or keyboard navigation focus.
- `Height { get; } -> float` — The widget's height in pixels.
- `Hovered { get; init; } -> bool` — The mouse is over it.
- `MaxX { get; init; } -> float` — The widget's right edge.
- `MaxY { get; init; } -> float` — The widget's bottom edge.
- `MinX { get; init; } -> float` — The widget's left edge.
- `MinY { get; init; } -> float` — The widget's top edge.
- `Visible { get; init; } -> bool` — It is not clipped away.
- `Width { get; } -> float` — The widget's width in pixels.

## UiItemDetailLine `0.2.14` — A constructed game text line, in display order.
- `UiItemDetailLine(string Text, float? Value)`
- `Text { get; init; } -> string` — The line's text, in the language at capture time.
- `Value { get; init; } -> float?` — The computed stat number of a stat's first text row; null otherwise.

## UiItemDetailResult `0.2.14` — Ok when a game panel was captured.
- `UiItemDetailResult(bool Ok, string? Reason, UiItemDetailSnapshot? Snapshot)`
- `Ok { get; init; } -> bool` — True when a panel was captured.
- `Reason { get; init; } -> string?` — Why not; null when `UiItemDetailResult.Ok`.
- `Snapshot { get; init; } -> UiItemDetailSnapshot?` — The captured panel; null when not `UiItemDetailResult.Ok`.

## UiItemDetailSnapshot `0.2.14` — An owned copy of the last completed panel for this item/variant.
- `UiItemDetailSnapshot(ItemId Item, EntityId Entity, int Level, ItemRarity? Rarity, ulong Session, ulong Frame, ulong CaptureMs, IReadOnlyList<UiItemDetailLine> Lines)`
- `CaptureMs { get; init; } -> ulong` — When it was captured, on the `Environment.TickCount64` clock.
- `Entity { get; init; } -> EntityId` — The client entity of the item the panel was captured for.
- `Frame { get; init; } -> ulong` — The game UI frame of the capture.
- `Item { get; init; } -> ItemId` — The item's id.
- `Level { get; init; } -> int` — The item's level.
- `Lines { get; init; } -> IReadOnlyList<UiItemDetailLine>` — The panel's text lines in display order.
- `Rarity { get; init; } -> ItemRarity?` — The item's rarity, when known.
- `Session { get; init; } -> ulong` — The client session of the capture.

## UiItemPicker `1.0.0` — A searchable item picker in the game's look: a search box over a list of the game's items (and mods' new ones) with their icons and names in the player's language...
- `Count { get; } -> int` — How many items the search and the filter leave.
- `Draw(UiDraw ui, string id, string? placeholder = null, float rowUnits = 64) -> UiItemPickerResult` — Draws the picker at the cursor into the space left: the search box (`placeholder` while empty; null: "Search items"...
- `Filter { get; set; } -> Func<GameItemEntry, bool>?` — Which items it offers (null: every named item, `GameItemCatalog.Named`).
- `GroupByCategory { get; set; } -> bool` — The rows are grouped under their categories' captions (the default); false: one list by name, the category as each...
- `Picked { get; } -> ItemId` — The item picked last (`UiItemPickerResult.Picked`), `ItemId` 0 before any.
- `Search { get; set; } -> string` — The search box's text (set it to search from code).
- `Select(ItemId item) -> void` — Selects `item` (when it is listed) and scrolls it into view at the next `UiItemPicker.Draw`: the item your setting...
- `Selection { get; } -> GameItemEntry?` — The selected row's item (the keys, the d-pad and clicks move it), or null.
- `Shown { get; } -> IReadOnlyList<GameItemEntry>` — The items listed now (the search and the filter applied), in their order.

## UiItemPickerResult `1.0.0` — What `UiItemPicker.Draw` saw this frame.
enum: None, Moved, Picked

## UiItemState `0.2.17` — What the widget drawn last is doing (`UiDraw.LastItemState`).
enum: None, Active, Deactivated, DeactivatedAfterEdit, Edited

## UiItemView `0.2.3` — What the game drew the value for, copied for the callback.
- `UiItemView()`
- `UiItemView(uint Flags, EntityId LocalPlayer, EntityId ClientEntity, EntityId ServerEntity, ItemId Item, EntityId InventoryPage, byte SlotIndex, uint Fuel, uint FuelMax, uint UnitsPerCharge, uint Durability, uint DurabilityMax, uint Count, uint Level, ItemRarity Rarity, GameScreen Screen)`
- `ClientEntity { get; init; } -> EntityId` — The item's entity in the client's world (flag 1); none for a plain stack and a synthetic detail.
- `Count { get; init; } -> uint` — How many items are in the stack.
- `Durability { get; init; } -> uint` — The raw durability.
- `DurabilityMax { get; init; } -> uint` — The raw maximum durability.
- `Flags { get; init; } -> uint` — What the game drew the value for, as bit flags: 1 a client entity, 2 a proven server entity, 4 a real inventory...
- `Fuel { get; init; } -> uint` — The item's fuel in raw fuel units (for water: the water held).
- `FuelMax { get; init; } -> uint` — The most fuel the item holds, in raw fuel units.
- `InventoryPage { get; init; } -> EntityId` — The inventory page entity of the slot (flag 4: a real slot).
- `Item { get; init; } -> ItemId` — The item's id.
- `Level { get; init; } -> uint` — The item's level.
- `LocalPlayer { get; init; } -> EntityId` — The local player's entity.
- `Rarity { get; init; } -> ItemRarity` — The item's rarity.
- `Screen { get; init; } -> GameScreen` — The game screen the value was drawn on.
- `ServerEntity { get; init; } -> EntityId` — The item's server entity (flag 2) in a detail view of the local player's or the open container's items, for a...
- `SlotIndex { get; init; } -> byte` — The slot's index on its page (flag 4: a real slot).
- `UnitsPerCharge { get; init; } -> uint` — Raw fuel units per charge: the detail view's divisor, at least 1.

## UiKey — Keys for `UiDraw.KeyPressed` (keyboard and gamepad).
enum: Tab, Left, Right, Up, Down, PageUp, PageDown, Home, End, Enter, Escape, Backspace, F, GamepadLB, GamepadRB, GamepadX, GamepadY, GamepadStart, GamepadBack, GamepadLT `1.0.0`, GamepadRT `1.0.0`, GamepadB `1.0.0`, A `1.0.0`, B `1.0.0`, C `1.0.0`, D `1.0.0`, E `1.0.0`, G `1.0.0`, H `1.0.0`, I `1.0.0`, J `1.0.0`, K `1.0.0`, L `1.0.0`, M `1.0.0`, N `1.0.0`, O `1.0.0`, P `1.0.0`, Q `1.0.0`, R `1.0.0`, S `1.0.0`, T `1.0.0`, U `1.0.0`, V `1.0.0`, W `1.0.0`, X `1.0.0`, Y `1.0.0`, Z `1.0.0`, GamepadDpadUp `1.0.0`, GamepadDpadDown `1.0.0`, GamepadDpadLeft `1.0.0`, GamepadDpadRight `1.0.0`

## UiKit `1.0.0` — The drawing kit Kiln's own menu pages are made of, for a mod's window or screen that should look exactly like them: the list "book" beside a framed inspector, the...
- `UiKit()` — A kit; start it each frame with `UiKit.Begin`.
- `At(float x, float y) -> void` — The cursor at (`x`, `y`) screen pixels in the current window or child region (its scroll included): the next widget...
- `Badge(float right, float cy, string text, UiTone tone, float maxWidth = 0) -> float` — A state badge (`UiDraw.StateBadge`) whose right edge is at `right`, centred on `cy`, sized to its words at the...
- `BadgeWidth(string text) -> float` — The width in pixels `UiKit.Badge` gives a badge with `text` (its glyph, padding and words at the player's text...
- `Begin(UiDraw ui) -> UiKit` — Starts a frame in a window or screen of your own: the window's game-look scale (`UiDraw.Scale`), the tokens in...
- `Begin(UiDraw ui, UiMenuPageContext page) -> UiKit` — Starts a frame of your section in Kiln's menu (`Ui.AddMenuSection`): the shell's scale and its navigation state...
- `BeginBody(string id, float x0, float x1, float top, float bottom) -> UiBody` — Starts an inspector's scrolling body, as Kiln's Commands detail: a region from `top` to `bottom` whose text column...
- `BookFoot(UiRect foot, string? counter) -> float` — A book's foot (`UiKit.BookLayout`): the hairline over it and `counter` on its left in muted type ("12-19 of 46"...
- `BookHead(UiRect book, string title, string? counter = null, UiTone? counterTone = null) -> float` — The book's head: the screen title in capitals (46 units) and a counter on its right (a plain warm caption, or a...
- `BookLayout(UiRect book) -> (UiRect Search, UiRect List, UiRect Foot)` — The parts of a book under its `UiKit.BookHead`, as Kiln's Mods and Commands pages place them: the search line (a...
- `ButtonAt(float x, float y, string label, UiButtonKind kind = UiButtonKind.Secondary, UiWidgetOptions options = default(UiWidgetOptions), float maxWidth = 0) -> bool` — A game button (`UiDraw.ActionButton`) with its top left at (`x`, `y`) screen pixels in its own size...
- `ButtonHeight(bool compact = false) -> float` — The game button's height in pixels: the theme's (`UiMetric.ButtonHeight`), 40 units `compact`.
- `ButtonSize(string label, bool compact = false, float minUnits = 0) -> (float Width, float Height)` — The size in pixels `UiDraw.ActionButton` gives a button with `label` (the part before "##"): the label in the...
- `ContentArea { get; } -> UiRect` — The space left in the current window or child region at the cursor, in screen pixels (where your page's layout goes).
- `static CountText(long count) -> string` — A count for a slot's corner (`UiKit.ItemSlot`), short enough for a slot (five characters below 1,000 trillion), in...
- `Diamond(float cx, float cy, float size, Color fill) -> void` — The design's small diamond, `size` pixels across (the game's art, or a square).
- `Divider(float x0, float x1, float y, string caption, string? trailing = null) -> float` — A gold caption in capitals with the diamond-tipped rule across (`x0`, `x1`) at `y` and a muted note at its right end...
- `Draw { get; } -> UiDraw` — The draw callback's `UiDraw` of this frame (`UiKit.Begin`).
- `EmptyState(UiRect area, string title, string? hint = null, string? action = null, UiWidgetOptions actionOptions = default(UiWidgetOptions)) -> bool` — The empty state of a list (Kiln's Mods and Commands pages): `title` in the subsection style, a hint under it (null...
- `EndBody(float end) -> void` — Ends `UiKit.BeginBody`: the body scrolls as far as `end` (the bottom of what you drew, in the same scrolled pixels...
- `FillShown(in UiWidgetState row) -> bool` — The cream focus fill shows on this row (it has the focus and navigation shows): draw its text in `UiToken.FocusInk`...
- `Fit(string text, GameTextStyle style, float size, float width) -> string` — `text`, or its start and "..." when it is wider than `width` pixels.
- `Focus(float x0, float y0, float x1, float y1) -> void` — The focus outline (gold, outside the rectangle) around a hand-drawn control, only while keyboard or controller...
- `Hit(string id, float x0, float y0, float x1, float y1, bool focusNow = false, bool disabled = false) -> (bool Clicked, UiItem Item)` — A clickable area over (`x0`, `y0`)-(`x1`, `y1`) screen pixels that draws nothing itself (you draw the row, then...
- `Icon(string path, float x, float y, float size, Color tint) -> bool` — A white-mask icon of the game's UI art by its configuration's field path ("icons.genericIcons.settings"...
- `IconOr(string path, float x, float y, float size, Color tint) -> void` — `UiKit.Icon`, or Kiln's own emblem in its place (a diamond in a diamond, tinted) when this game build has no such...
- `InspectorFootBottom(UiRect inspector) -> float` — Where the inspector's foot buttons end (screen pixels): `UiKit.InspectorFootUnits` over its bottom.
- `static InspectorFootUnits { get; } -> float` — Units from the inspector's bottom edge to its foot buttons' bottom (`UiKit.InspectorFootBottom`): more than the...
- `InspectorTop(UiRect inspector, UiImage? picture, string caption, string heading) -> float` — `UiKit.InspectorTop` with a picture of yours in the motif instead of a game icon: an item's icon (`Ui.ItemImage`)...
- `InspectorTop(UiRect inspector, string iconPath, string caption, string heading) -> float` — The inspector's head: the motif (the game icon at `iconPath`, or Kiln's emblem, over a warm rule), a gold caption in...
- `ItemSlot(float x0, float y0, float x1, float y1, UiImage? icon, bool selected, in UiItem item, Color? rarity = null, string? corner = null, bool disabled = false) -> bool` — The game's item slot over (`x0`, `y0`)-(`x1`, `y1`) screen pixels, drawn only: `UiDraw.ItemSlotTile`'s look, from...
- `LastButton { get; } -> UiRect` — The rectangle of the last `UiKit.ButtonAt` in screen pixels.
- `LastStepper { get; } -> UiRect` — The rectangle (screen pixels) of the `UiKit.Stepper` drawn last, from its [-] button's left to its [+] button's...
- `LineHeight(GameTextStyle style, float size = 0) -> float` — The height a line of `style` at `size` units (0: the style's) takes in a stack of rows, in pixels: the face's line...
- `LinesIn(float height, GameTextStyle style, float size = 0, float lineGap = 1.3) -> int` — How many lines of a `UiKit.Paragraph` in `style` at `size` units fit in `height` pixels (0 when not one): give it as...
- `Measure(string? text, GameTextStyle style, float size = 0) -> (float Width, float Height)` — The size of styled text in pixels ((0, 0) for null or empty text).
- `ModPicture(string modId, float x, float y, float size) -> bool` — The picture of Kiln mod `modId` (`ModIcons.Of`: its icon, or the Kiln emblem), `size` pixels square at (`x`, `y`)...
- `NavVisible { get; set; } -> bool` — Keyboard or controller navigation shows: a focused row draws the cream focus fill (`UiKit.FillShown`) and...
- `Pair(float x0, float x1, float y, string key, string value, UiToken valueInk = UiToken.Ink, float height = 42) -> float` — A key on the left (secondary colour) and a value on the right over a hairline, `height` units tall (style.css...
- `Paragraph(float x, float y, float width, string? text, GameTextStyle style, float size = 0, UiToken? ink = null, int maxLines = 2147483647, float lineGap = 1.3) -> float` — A paragraph wrapped at `width` pixels from (`x`, `y`); answers its height in pixels.
- `RangeText(UiScrollList list) -> string` — The range counter of a list in the player's language, as Kiln's lists show it: "12-19 of 46" for the rows in view...
- `Rect(float x0, float y0, float x1, float y1, Color color, float thickness = 0) -> void` — A rectangle filled with `color`, or its outline `thickness` pixels wide.
- `RowInk(in UiWidgetState row, UiToken normal = UiToken.Ink) -> UiToken` — The colour token for text you draw over a row (`UiKit.FillShown`): `normal` on the plain row; on the cream focus...
- `Rule(float x0, float x1, float y, UiToken token = UiToken.Rule, float alpha = 1) -> void` — A hairline (one unit, at least one pixel) across (`x0`, `x1`) at `y`.
- `Scale { get; } -> float` — Pixels per UI unit this frame.
- `ScrollRail(float x, float y0, float y1, float scroll, float scrollMax) -> void` — The thin scroll rail with the game's gold thumb at `x` (its left) beside a region you scroll yourself, from `y0` to...
- `static SectionGapUnits { get; } -> float` — Units between an inspector's paragraph and its next `UiKit.Divider`.
- `Split(UiRect area) -> (UiRect Book, UiRect Inspector)` — Kiln's split of a work area: the list book on the left and the framed inspector on the right (1.46 : 0.87 with a...
- `Stepper(string id, float x, float y, ref long value, long min, long max, UiStepperOptions options = default(UiStepperOptions)) -> bool` — The amount stepper at (`x`, `y`) screen pixels: a [-] button, the amount on a sunken plate, a [+] button.
- `StepperWidth(string text, UiStepperOptions options = default(UiStepperOptions)) -> float` — The width in pixels a `UiKit.Stepper` takes with `text` on its plate (the amount as it will show), for laying out...
- `Text(float x, float y, string? text, GameTextStyle style, float size = 0, UiToken? ink = null, TextAlign align = TextAlign.Left, UiLayer layer = UiLayer.Window) -> void` — Styled text in the game's type (`UiDraw.StyledText`) at (`x`, `y`) screen pixels, its top; `size` in units (0: the...
- `TextGrow { get; } -> float` — How much the player's text scale grows rows that hold text: 1 at 100 % and below, 1.4 at 140 %.
- `Tile(float x0, float y0, float x1, float y1, bool selected, in UiItem item) -> bool` — A boxed record tile drawn by hand (Kiln's Conflicts and Server records): the panel ground, hover and selected...
- `Tip(float x, float y, string text, float right) -> void` — A tip with `text` whole, over everything, its top left at (`x`, `y`) and kept left of `right`: the name a row had to...
- `TokenColor(UiToken token, float alpha = 1) -> Color` — A colour token's colour, its alpha times `alpha` (0 to 1).
- `Tokens { get; } -> UiTokens` — The tokens in effect when the frame began (`UiGameLook.Tokens`).
- `U(float units) -> float` — `units` UI units in pixels.

## UiLabelEdit `0.2.3` — A label edit: `UiLabelMode.Set` needs a `Text`, the other modes take none.
- `UiLabelEdit(UiLabelMode Mode, UiText? Text = null)`
- `Mode { get; init; } -> UiLabelMode` — What to do with the label.
- `Text { get; init; } -> UiText?` — The text for `UiLabelMode.Set`; null for the other modes.

## UiLabelMode `0.2.3` — What a provider does with the label of the detail bar.
enum: Keep, Set, Clear, Game

## UiLayer — Where `UiDraw.DrawRect` draws.
enum: Window, Background, Foreground

## UiLetterBoard `1.0.0` — Text entry with a controller: the design's letter board for a search or a short text, drawn into the current window (a dialog of your own: open it when a controller...
- `UiLetterBoard(int maxBytes = 100)` — A board for texts of at most `maxBytes` UTF-8 bytes (1 to 65536; the design's search takes 100, its greeting 80).
- `Backspace() -> bool` — Takes the last character off (a whole one: an accented letter or an emoji typed on a keyboard too).
- `Capitals { get; set; } -> bool` — The letter keys type capitals (the default; Shift or LT switches).
- `Clear() -> bool` — Empties the text.
- `Close() -> void` — Closes the board without an answer (your window closed it another way): Escape and B are the window's again from the...
- `const Columns = 8 -> int` — Keys to a row.
- `Draw(UiDraw ui, string submitLabel) -> UiLetterBoardResult` — Draws the board into the current window at the cursor: the text, the keys and the actions, with `submitLabel` on the...
- `IsOpen { get; } -> bool` — The board is showing: `UiLetterBoard.Open` was called or it was drawn, and it has not answered...
- `static Letters { get; } -> string` — The board's keys in order, row by row (`UiLetterBoard.Columns` to a row): A to Z, 0 to 9, then . , ! ?.
- `MaxBytes { get; } -> int` — The longest text in UTF-8 bytes.
- `Open(string text = "") -> void` — Starts with `text`; the next `UiLetterBoard.Draw` puts the focus on the first key.
- `Press(char key) -> bool` — One of the board's keys (a letter types in the board's case, see `UiLetterBoard.Capitals`) or a space.
- `Text { get; set; } -> string` — The text.

## UiLetterBoardResult `1.0.0` — What `UiLetterBoard.Draw` saw this frame.
enum: None, Changed, Submitted, Cancelled

## UiListRange `1.0.0` — A run of rows of a `UiScrollList` (`UiScrollList.Visible`): `foreach (var i in list.Visible) ...` visits `UiListRange.First` to `UiListRange.Last`; an empty run...
- `Contains(int row) -> bool` — Whether `row` is in the run.
- `Count { get; } -> int` — How many rows: `UiListRange.Last` - `UiListRange.First` + 1, or 0.
- `First { get; } -> int` — The first row, -1 when the run is empty.
- `GetEnumerator() -> UiListRange.Enumerator` — The rows in order, for `foreach`.
- `Last { get; } -> int` — The last row (inclusive), -1 when the run is empty.

## UiListRange.Enumerator `1.0.0` — Visits the rows of a `UiListRange` (no allocation).
- `Current { get; } -> int` — The row.
- `MoveNext() -> bool` — Moves to the next row; false after the last.

## UiLook `0.2.8` — The player's choice of look for Kiln's UI (kiln.json `ui.look`).
enum: Game, Translucent, Kiln, Theme

## UiMenuPageContext `1.0.0` — What your page knows about the Kiln menu and tells it, this frame (`UiMenuSection.Draw`, `UiMenuSection.Back`).
- `Close() -> void` — Closes the Kiln menu (after this frame): a row that opens a window of your own.
- `Content { get; } -> UiRect` — The area your page draws in, in screen pixels: the work area right of the rail, inside the panel's padding when...
- `FirstShown { get; } -> bool` — True on the first frame the section shows after the menu opened on it, the player switched to it, or...
- `Focused(string key) -> void` — Tells the shell that the control `key` has the focus: remembered for this section and route, asked for again when...
- `Gamepad { get; } -> bool` — The player used a controller last (draw its glyphs, a larger focus).
- `HoldKeys() -> void` — A text field or a key capture of your page has the keyboard this frame: the shell leaves Q / E, LB / RB and Back to it.
- `ModalUp { get; } -> bool` — A confirmation of Kiln is up over your page this frame and has the input: act on no key or button you read yourself.
- `ModId { get; } -> string` — The mod the section belongs to (the id given to `Ui.AddMenuSection`).
- `NavVisible { get; } -> bool` — Keyboard or controller navigation is in use: focused rows draw their focus fill.
- `PopToRoot() -> void` — Back to your page's root route.
- `Push(string route) -> void` — Goes one level deeper in your page (a detail view); Back pops it.
- `Route { get; } -> string` — Your page's route: "" at its root, else what it pushed last (`UiMenuPageContext.Push`).
- `Scale { get; } -> float` — Pixels per UI unit (the game's pixels per unit times the player's Kiln size).
- `SectionId { get; } -> string` — The section's `UiMenuSection.Id` (`"main"` when none was given).
- `U(float units) -> float` — `units` UI units in pixels.
- `WantsDefaultFocus() -> bool` — True once when the shell wants your page's default control focused (nothing remembered, or that control is gone).
- `WantsFocus(string key) -> bool` — True once when the shell wants the control `key` focused (the one your page reported with...

## UiMenuSection `1.0.0` — A section a mod adds to the Kiln menu's rail (`Ui.AddMenuSection`): a row with your icon and `UiMenuSection.Title` under the rail's "Mods" caption, and your page in...
- `Back { get; init; } -> Func<UiMenuPageContext, bool>?` — B / Esc / the Back hint, asked before the shell's own steps: answer true when the press closed something of your...
- `Badge { get; init; } -> Func<int>?` — A small number at the rail row's end (things waiting for the player), 0 for none.
- `Draw { get; init; } -> Action<UiDraw, UiMenuPageContext>?` — Draws your page, every frame it is shown.
- `Hidden { get; init; } -> Action?` — Your page stopped being shown: another section, the menu closed, or the section was removed.
- `Hints { get; init; } -> Func<IReadOnlyList<UiHint>>?` — Your page's hints for the hint bar this frame, left to right (Search, a page action ...).
- `Icon { get; init; } -> ModIcon?` — The picture on the rail row; null: your mod's icon (`ModIcons.Of`).
- `Id { get; init; } -> string?` — Tells your sections apart (`Ui.OpenMenuSection`); never shown to the player.
- `Open { get; init; } -> Func<string, bool>?` — Shows a place in your page that `Ui.OpenMenuSection` named (its `target`): push a route, select a row.
- `Order { get; init; } -> int` — Where the row goes among the mods' sections: lower first; the same order in the order they were added.
- `Panel { get; init; } -> bool` — True (the default): Kiln draws the page's surface (the panel of Kiln's own pages) and gives your drawing its padding...
- `Title { get; init; } -> string` — The row's words on the rail, in the player's language (a word or two: the rail is narrow and a longer title is cut...

## UiMenuSectionHandle `1.0.0` — The answer of `Ui.AddMenuSection`: Dispose removes the section.
- `Added { get; } -> bool` — True when the section was added (it shows until Dispose or your mod unloads).
- `Dispose() -> void` — Removes the section (nothing when it was refused or is already gone).
- `RefusedReason { get; } -> string?` — Why the section was not added, in a sentence; null when it was.

## UiMetric `1.0.0` — A size of Kiln's game look in UI units (pixels at 1920x1080 and scale 1; times `UiScaleInfo.Scale` on screen).
enum: Space1, Space2, Space3, Space4, Space5, Space6, PanelPadding, Gutter, RailGap, OuterInset, SidebarWidth, SidebarRow, LibraryRow, PropertyRow, HeaderHeight, FooterHeight, ControlHeight, ButtonHeight, FocusWidth, FocusOffset, KeycapRadius, CornerRadius, ScrollMinThumb, CutFade, ListIcon, ScrollbarWidth, FrameEdge, ButtonEdge, SelectedBar, WorkMaxWidth, Hairline

## UiMotion `1.0.0` — A motion token: durations in milliseconds, travel in UI units.
enum: OpenMs, CloseMs, SectionMs, HoverMs, PressMs, NoticeInMs, NoticeHoldMs, NoticeOutMs, HoverSoundMs, OpenTravel, SectionTravel, PressTravel, NoticeTravel

## UiMouseButton — A mouse button for `UiDraw.ItemClicked`.
enum: Left, Right, Middle

## UiNineSliceOptions `1.0.0` — How `UiDraw.NineSlice` and `UiDraw.NineSliceImage` cut and draw an image.
- `Border { get; init; } -> (float Left, float Top, float Right, float Bottom)` — Where the source is cut, as fractions of the source: left, top, right, bottom.
- `Edge { get; init; } -> (float Left, float Top, float Right, float Bottom)` — How thick each border is drawn, in pixels.
- `FlipX { get; init; } -> bool` — Mirrored left to right.
- `FlipY { get; init; } -> bool` — Mirrored top to bottom.
- `NoCenter { get; init; } -> bool` — Only the border: a frame over something else.
- `Scale { get; init; } -> float` — With no `UiNineSliceOptions.Edge`: drawn pixels per source pixel (0 = 1).
- `Source { get; init; } -> (float U0, float V0, float U1, float V1)` — The source rectangle in the image, 0 to 1 (all 0: the whole image).
- `Stretch { get; init; } -> bool` — One piece, ignoring any border: a tinted mask, a gradient, a glow.

## UiPadButton `1.0.0` — A controller button by its position, as the game names them (`UiGameLook.PadGlyph`).
enum: FaceBottom, FaceRight, FaceLeft, FaceTop, ShoulderLeft, ShoulderRight, TriggerLeft, TriggerRight, View, Menu, Dpad, DpadUp, DpadDown, DpadLeft, DpadRight, DpadVertical, DpadHorizontal, LeftStick, LeftStickPress, LeftStickVertical, LeftStickHorizontal, RightStick, RightStickPress, RightStickVertical, RightStickHorizontal

## UiPadFamily `1.0.0` — A controller family whose button pictures `UiGameLook.PadGlyph` draws.
enum: Current, Xbox, PlayStation, Switch

## UiPalette `0.2.8` — The colours of a look by role (`UiDraw.Palette`): draw your own shapes and text in the look in use.
- `UiPalette()`
- `UiPalette(Color Text, Color TextMuted, Color WindowBackground, Color PanelBackground, Color FrameBackground, Color Border, Color Accent, Color Button, Color Header, Color Attention, Color Warning, Color Ok)`
- `Accent { get; init; } -> Color` — Check marks, slider grabs, the chosen tab's line, the focus outline, a held button (`UiThemeRole.Accent`).
- `Attention { get; init; } -> Color` — A status colour for your own drawing (`UiThemeRole.Attention`).
- `Border { get; init; } -> Color` — Outlines, separators, table lines (`UiThemeRole.Border`).
- `Button { get; init; } -> Color` — Buttons (`UiThemeRole.Button`).
- `FrameBackground { get; init; } -> Color` — Text fields, check boxes, slider tracks, idle tabs (`UiThemeRole.FrameBackground`).
- `Header { get; init; } -> Color` — Chosen and hovered rows, collapsing headers (`UiThemeRole.Header`).
- `Ok { get; init; } -> Color` — A status colour: fine (`UiThemeRole.Ok`).
- `PanelBackground { get; init; } -> Color` — Child regions and tiles, the chosen tab, table headers (`UiThemeRole.PanelBackground`).
- `Text { get; init; } -> Color` — Text (`UiThemeRole.Text`).
- `TextMuted { get; init; } -> Color` — Disabled and secondary text (`UiThemeRole.TextMuted`).
- `this[UiThemeRole role] { get; } -> Color` — The colour of `role`.
- `Warning { get; init; } -> Color` — A status colour: a problem (`UiThemeRole.Warning`).
- `WindowBackground { get; init; } -> Color` — Windows, title bars and pop-ups (`UiThemeRole.WindowBackground`).

## UiPanelStyle `1.0.0` — How a panel is drawn (`UiDraw.BeginGamePanel`).
enum: Plain, Framed, Book

## UiPlacement `0.2.20` — Where a Kiln screen or window was drawn last (`UiScreen.Placement`, `UiWindow.Placement`).
- `Bottom { get; init; } -> float` — The bottom edge, as a fraction of the viewport's height.
- `Equals(UiPlacement other) -> bool`
- `Height { get; init; } -> float` — The height in pixels at UI scale 1.
- `Left { get; init; } -> float` — The left edge, as a fraction of the viewport's width.
- `static operator !=(UiPlacement left, UiPlacement right) -> bool`
- `static operator ==(UiPlacement left, UiPlacement right) -> bool`
- `Right { get; init; } -> float` — The right edge, as a fraction of the viewport's width.
- `Top { get; init; } -> float` — The top edge, as a fraction of the viewport's height.
- `Width { get; init; } -> float` — The width in pixels at UI scale 1.
- `X { get; init; } -> float` — The centre, as a fraction of the viewport's width.
- `Y { get; init; } -> float` — The centre, as a fraction of the viewport's height.

## UiPlayerLook `0.2.8` — The player's look setting (`Themes.Player`; read only: the player chooses).
- `UiPlayerLook()`
- `UiPlayerLook(UiLook Look, string? ThemeId, float Background, float Opacity, float Scale)`
- `Background { get; init; } -> float` — The translucent look's window background opacity (0.1 to 1).
- `Look { get; init; } -> UiLook` — The look.
- `Opacity { get; init; } -> float` — Kiln's whole overlay, text included (0.3 to 1).
- `Scale { get; init; } -> float` — The overlay's size on top of the display's scale (0.75 to 1.5).
- `ThemeId { get; init; } -> string?` — With `UiLook.Theme`: the theme's `UiTheme.Id`, else null.

## UiProviderDecision `0.2.3` — A provider's answer.
- `UiProviderDecision(bool Ok, string? Reason, UiBarEdit Edit)`
- `Edit { get; init; } -> UiBarEdit` — What to change; `UiBarEdit.None` changes nothing.
- `Ok { get; init; } -> bool` — True to commit the edit (or pass the value on with `UiBarEdit.None`); false to refuse.
- `static readonly Pass -> UiProviderDecision` — Change nothing.
- `Reason { get; init; } -> string?` — Why it refused; null when `UiProviderDecision.Ok`.
- `static Refuse(string reason) -> UiProviderDecision` — Refuse, saying why (for the log and the event).
- `static Replace(UiBarEdit edit) -> UiProviderDecision` — Commit `edit`.

## UiRect `0.2.3` — A rectangle (game UI units or pixels, as the property says).
- `UiRect()`
- `UiRect(float X, float Y, float Width, float Height)`
- `Height { get; init; } -> float` — The height.
- `Width { get; init; } -> float` — The width.
- `X { get; init; } -> float` — The left edge.
- `Y { get; init; } -> float` — The top edge.

## UiRowContent `1.0.0` — A library row's content (`UiDraw.ListRow`): an icon, the name, a second line, a right-aligned text and a state badge.
- `Badge { get; init; } -> string?` — The state badge's words (On, Off, Error, Needs restart); null or empty: no badge.
- `Chevron { get; init; } -> bool` — A ">" at the right end: the row opens something.
- `Height { get; init; } -> float` — The row's height in UI units; 0: the list's row height (outside a list: the library row, 82 units).
- `Icon { get; init; } -> UiImage?` — The icon: a mod's icon, an image of the mod's own (`Ui.LoadImage`) or an item's icon (`Ui.ItemImage`); null: none.
- `SmallIcon { get; init; } -> bool` — The icon at text height (a compact list), not in the 56-unit slot.
- `Subtitle { get; init; } -> string?` — The second line (author and engine); null or empty: one line.
- `Title { get; init; } -> string?` — The name.
- `Tone { get; init; } -> UiTone` — The badge's tone.
- `Trailing { get; init; } -> string?` — Right-aligned text (the installed version); null or empty: none.

## UiScaleInfo `1.0.0` — The one UI scale of Kiln's game look (`UiGameLook.Scale`).
- `UiScaleInfo()`
- `UiScaleInfo(float Scale, float PixelsPerUnit, float GameScale, float PlayerScale, float TextScale, float CanvasWidth, float CanvasHeight, bool FromGame)`
- `CanvasHeight { get; init; } -> float` — The game's canvas height in UI units.
- `CanvasWidth { get; init; } -> float` — The game's canvas width in UI units.
- `FromGame { get; init; } -> bool` — True when read from the game's UI this second; false: min(width / 1920, height / 1080).
- `GameScale { get; init; } -> float` — The game's UI-scale setting as a factor (above 1: the game draws its UI larger).
- `PixelsPerUnit { get; init; } -> float` — The game's own pixels per UI unit (its 1920x1080 canvas and UI-scale setting).
- `PlayerScale { get; init; } -> float` — Kiln's own size setting.
- `Scale { get; init; } -> float` — Pixels per UI unit: the game's pixels per unit times the player's Kiln size.
- `TextScale { get; init; } -> float` — The player's text-scale step.

## UiScreen — A full screen of a mod: a menu with lists, buttons, sliders, text fields and images.
- `Close() -> void` — Closes the screen, if it is open.
- `Closed -> Action?` — Runs (as the owning mod, on the thread that closed it) when the screen closes.
- `Dispose() -> void` — Removes the screen (also done when the owning mod unloads).
- `IsOpen { get; } -> bool` — The screen is open now.
- `MoveTo(float x, float y, float pivotX = 0.5, float pivotY = 0.5) -> void` `0.2.20` — Moves the screen: the point (`pivotX`, `pivotY`) of the screen (0.5, 0.5 = its centre; 0, 0 = its top left corner)...
- `Open() -> void` — Opens the screen (does nothing when it is open, removed, or the overlay does not draw).
- `Opened -> Action?` — Runs when the screen opens.
- `Options { get; } -> UiScreenOptions` — The options the screen was created with.
- `Placement { get; } -> UiPlacement?` `0.2.20` — Where the screen was drawn last (fractions of the viewport, sizes at UI scale 1); null before its first frame, and...
- `Resize(float width, float height) -> void` `0.2.20` — Resizes the screen to `width` x `height` pixels at UI scale 1 (the units of `UiScreenOptions.Width`), at most the...
- `Title { get; set; } -> UiText` — The title shown in the title bar.
- `Toggle() -> void` — Opens the screen if it is closed, closes it if it is open.

## UiScreenKey `0.2.3` — The part of the game screen a presentation identity names: no frame number, language or thread.
- `UiScreenKey()`
- `UiScreenKey(GameUiState State, HudScreen Hud, byte Crafting, uint Station)`
- `Crafting { get; init; } -> byte` — The game's crafting state byte of the screen; 0 when no crafting menu is open.
- `Hud { get; init; } -> HudScreen` — The open game screen (see `GameScreen.Hud`).
- `State { get; init; } -> GameUiState` — The game's top-level UI state.
- `Station { get; init; } -> uint` — The `keen::WorkshopId` of the crafting menu's station; 0 for the player's own crafting.

## UiScreenOptions — Options of a `UiScreen`.
- `ClassicLook { get; init; } -> bool` `1.0.0` — Draws the screen as Kiln drew screens before 0.2.0-dev.32.2, as it still draws those of mods made for an older mod...
- `CloseButton { get; init; } -> bool` — A close button (X) in the title bar.
- `CloseOnEscape { get; init; } -> bool` — Escape closes the screen (the top one first).
- `DimBackground { get; init; } -> bool` — Darken the game behind the screen.
- `FullScreen { get; init; } -> bool` — The whole display: no title bar, not movable or resizable, no frame (Width and Height are ignored).
- `Height { get; init; } -> float` — Size in pixels at UI scale 1, centred on the screen (or at `UiScreenOptions.Position`).
- `PlacementId { get; init; } -> string?` `0.2.20` — The id the remembered placement is kept under, unique among your mod's screens; null = the title in English...
- `Position { get; init; } -> (float X, float Y)?` `0.2.20` — Where the screen opens: its centre, as a fraction of the viewport (0..1, as `UiWindowOptions.Position`); null = the...
- `RememberPlacement { get; init; } -> bool` `0.2.20` — Kiln remembers where the player left the screen (and its size, when `UiScreenOptions.Resizable`), per mod and...
- `Resizable { get; init; } -> bool` — Whether the player can resize the screen.
- `Style { get; init; } -> UiStyle` — The screen's look; `UiStyle.Player` by default (the game's look unless the player chose another; before...
- `Theme { get; init; } -> UiTheme?` `0.2.8` — Your own theme for the screen (`Themes.Define`), over `UiScreenOptions.Style`.
- `TitleBar { get; init; } -> bool` — Whether the screen has a title bar.
- `TitleMark { get; init; } -> UiTitleMark?` `1.0.0` — The picture at the start of the title row when the window wears the game look's frame: `UiTitleMark.OwnerIcon` (the...
- `Width { get; init; } -> float` — Size in pixels at UI scale 1, centred on the screen (or at `UiScreenOptions.Position`).

## UiScrollList `1.0.0` — A virtualised scroll list in Kiln's game look (the Mods library, the Settings directory): the game's gold thumb on its dark rail, fades at a cut edge, the wheel and...
- `UiScrollList()` — A list with nothing selected.
- `AtBottom { get; } -> bool` — The last row's bottom is in view (no fade at the bottom).
- `AtTop { get; } -> bool` — The first row's top is in view (no fade at the top).
- `Begin(UiDraw ui, string id, int count, float rowUnits) -> bool` — Starts the list: `count` rows of `rowUnits` UI units each (82: the library row) in the space left in the current...
- `Captions { get; } -> IReadOnlyList<int>` — The caption rows, ascending.
- `Count { get; } -> int` — The row count the last `UiScrollList.Begin` had.
- `End() -> void` — Ends a list `UiScrollList.Begin` returned true for (the rail, the fades, the selection's keys).
- `Fits { get; } -> bool` — Every row fits: no rail.
- `Focused { get; } -> bool` — The list has keyboard or controller focus.
- `FullyVisible { get; } -> UiListRange` — The rows fully in view.
- `IsCaption(int row) -> bool` — Whether `row` is a section caption (`UiScrollList.SetCaptions`).
- `Reveal() -> void` — The next `UiScrollList.Begin` scrolls `UiScrollList.Selected` fully into view.
- `RowHeight { get; } -> float` — One row's height in pixels.
- `Scroll { get; } -> float` — The scroll offset in UI units (kept per id across frames and sections).
- `Scrolled { get; } -> bool` — The list moved this frame.
- `ScrollMax { get; } -> float` — The largest scroll offset in UI units.
- `ScrollToTop() -> void` — The next `UiScrollList.Begin` starts at the first row and selects it (the search or a filter changed).
- `Selected { get; set; } -> int` — The selected row, -1 for none.
- `SelectionMoved { get; } -> bool` — `UiScrollList.Selected` changed this frame (keys, a click, free scrolling): refresh what shows the selection.
- `SetCaptions(IEnumerable<int>? rows) -> void` — Names the rows that are section captions (`UiDraw.ListCaption`): the arrows, the d-pad, free scrolling and...
- `Visible { get; } -> UiListRange` — The rows in view, partly visible ones included: draw these.

## UiSelectableFlags — Flags of the sized `UiDraw.Selectable`.
enum: None, SpanAllColumns, AllowDoubleClick, Disabled, AllowOverlap, Highlight

## UiSettingsAction `1.0.0` — One button of a mod's action row in Settings (`UiSettingsActions`).
- `UiSettingsAction(string label, Action onClick)` — A button with `label` that runs `onClick`.
- `Enabled { get; init; } -> Func<bool>?` — Asked each frame the row is drawn: false shows the button disabled (nothing to restore yet).
- `Kind { get; init; } -> UiButtonKind` — Which stone: `UiButtonKind.Primary` (gold) for the row's main action, the plain stone (`UiButtonKind.Secondary`, the...
- `Label { get; } -> string` — The button's words.
- `OnClick { get; } -> Action` — What the button does (see the constructor).

## UiSettingsActions `1.0.0` — A mod's row of action buttons under its settings in the Kiln menu (`Ui.AddSettingsActions`; plate 17 of the design)...
- `Buttons { get; init; } -> IReadOnlyList<UiSettingsAction>` — The buttons, left to right.
- `Caption { get; init; } -> string?` — The row's caption; null: "\<mod name> actions".
- `Description { get; init; } -> string?` — One line saying what the buttons do; null: none.
- `Status { get; init; } -> Func<string?>?` — Asked each frame the row is drawn: a short status line under the buttons ("Nearby lanterns .

## UiSliderScale `1.0.0` — How a `UiDraw.ValueSlider`'s track maps to its values: linear, logarithmic (each tenfold the same length of track: 1, 10, 100, 1,000 at quarters), or piecewise...
- `DisplayName { get; } -> string` — The scale's kind in words ("Linear", "Logarithmic", "Piecewise"), for a log line or a tip.
- `static Linear(float min, float max) -> UiSliderScale` — The ordinary slider from `min` to `max`.
- `static Log(float min, float max) -> UiSliderScale` — A logarithmic track from `min` to `max` (both above 0): every tenfold takes the same length of track, so 1..100,000...
- `Max { get; } -> float` — The value at the track's right end.
- `Min { get; } -> float` — The value at the track's left end.
- `static Piecewise(IReadOnlyList<(float Position, float Value)> points) -> UiSliderScale` — A track through `points`: each a place of the track (0 to 1) and the value shown there, linear between two.
- `Points { get; } -> IReadOnlyList<(float Position, float Value)>` — The points of the scale: each place of the track (0 at the left end, 1 at the right) and the value shown there, both...
- `ToPosition(float value) -> float` — The place of the track (0 to 1) that shows `value` (0 below `UiSliderScale.Min` or NaN, 1 above `UiSliderScale.Max`...
- `ToValue(float position) -> float` — The value the track shows at `position` (0 to 1; outside: the end's value).
