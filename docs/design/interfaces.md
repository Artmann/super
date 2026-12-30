# Interface design

The reasons behind `Super.Ui`.

## Decisions

These are decided.

| Area | Choice | Why |
| --- | --- | --- |
| Virtual tree for interfaces | Yes, with SwiftUI's layout and React's hook-style state | Interfaces are trees that mostly stay the same, so skipping unchanged parts pays. They can allocate a little, and live apart from the render path. Game state is read through polled selectors, as React's `useSyncExternalStore` does, because game data is plain fields and can't announce its changes |
| Interface code | CPU only, in `Super.Ui`. Rendition only sees textured quads | Layout and text run for real in headless tests, and Rendition stays usable alone |
| Interface mouse | Two speeds: hover, press and scrolling follow the mouse each frame, while clicks and drops queue and run just before `Update` | Ticks are too slow to feel right under a cursor, but anything that changes game state has to land on a tick for a seed to replay |
| Interface clipping | Per pixel in `overlay.frag`, each quad carrying a rounded clip rectangle, not scissor rectangles | One draw call, draw order kept, and rounded corners clip what's inside them |
| Interface scale | Layout runs in units, the screen divided by `UiTree.Scale`, and `UiDrawList` multiplies each quad into pixels. `GlyphAtlas` measures and draws text at the size in pixels and hands lengths back in units, with `UiFontFace` drawing characters into the `UiGlyphSheet` image and `UiLineBreaker` wrapping lines. `UiPointer` divides the mouse by the scale | Text stays sharp instead of stretched, measuring and drawing wrap at the same words, and no view has to know about the scale |
| Layouts written by a game | `LayoutView` is a `Container` whose internal `Measure(UiNode, …)` and `Place(UiNode, …)` are sealed and hand a `LayoutChildren`, a ref struct over the node's children with the null spots counted out, to the two protected methods a game overrides. `Proposal` and `UiRect.Align` are public for it. `ZStack` is built on it, so the public step is the one the engine uses. Nothing is allocated: the ref struct is the node and a count | A game needs a container the engine didn't think of without seeing `UiNode`, which carries state, focus and the draw list and would be a large surface to promise |
| Interface box | Background, border, radius, opacity and margin written side by side merge into one box. Padding and frame go by order | It reads like CSS, where these never depend on order, and `UiNode` only sees one box |

## Interface internals

The interface code in `src/Super/Ui` splits into small parts with one job each.

### The tree and its layers

`UiTree` keeps the root node and its `UiLayers`, and runs layout when something changed.
`UiLayers` holds the two overlay nodes (the drag preview and the tooltip) and the popups open this layout.

A popup is a `PopupModifier` with a `LayerView` child node, mounted like any other child so its state lives with the view that opened it.
While the tree is placed, the modifier hands that node to `UiLayers.Open`.
Once the tree is placed, `UiLayers.Show` places each popup on the whole screen (a popup opened inside one joins the end of the list) and draws them above the tree, trapping ones first and toasts last.
`UiNode.Emit` skips `LayerView` children, so a popup isn't drawn twice.

`LayerView` answers `PassesPointer`, so the tree's own hit test passes over it.
`UiLayers.Hit` tries the toasts, then the top trapping popup through `LayerView.HitInside`, which tries the popup's content and then its backdrop (the scrim, or the clear screen round a menu, whose click dismisses it).
It only reaches the tree when nothing traps.
`UiPointerSearch.Up` stops at a `LayerView`, so a click inside a popup never runs a handler of the view it hangs off.
Toasts age in `UiLayers.Tick`, which `UiPointer` calls once a tick with the tick's length, so a run replays.

### Panels

Art panels go through `ThemePanel.On`, which puts a `PanelArt` behind the content as a `.Background(Image)` when the theme has one and builds the usual box when not.
So `Card`, `PopupCard` and the toast card share one choice, and `Button.Panel` does the same for the filled styles.
A sliced `Image` draws through `NineSlice.Draw`, which works out the four x and y edges and their UVs in `stackalloc` spans and emits up to nine image quads, skipping any with no width or height, so it allocates nothing a frame.
`NineSlice.Fit` shrinks both corners by the same share when they don't fit across the frame.

### Views over the world

Views over the world go through `UiTree.World`, a `UiWorld` that holds the frame's camera and the screen size.
`LoopDraw` hands it the camera with `Look` before the interface updates.
Each layout counts the `AtWorldModifier`s it places in `Anchored`, and `Look` asks for layout when the camera changed and that count isn't zero, so a still interface with no world views never lays out again.

`WorldSpots.Find` places a point with `Camera.Pixel`.
A view that clings goes to the edge along a line from the middle of the screen through its point.
For a point behind the camera, that line comes from the point's offset along the camera's right and up.
The modifier measures as zero and draws its arc in `EmitAfter`.
The debug labels use the same camera through `UiWorld.Present`.

### Nodes, state and measuring

`UiNode` is one place in the tree.
`UiChildren` pairs a node's new child views with its old children.
A primitive hands its children over by count and index (`ChildCount` and `ChildAt`), not as a list, and the node's own list is filled again in place, so pairing makes no garbage when the same children come back.
The old children wait in a spare list while they're paired, which each level of the tree borrows and gives back.
Pairing can be left by an exception: a child is in the node's list before it's updated, and the old children not yet paired are unmounted on the way out.
That's what lets a `Guarded` view's node (`UiGuard`) unmount everything below it and show a `GuardFallback` in its place, with what was thrown kept in the node's hooks so the content isn't described again.
On a steady frame, pairing, layout and drawing allocate nothing, and `UiAllocationTests` holds that at zero bytes.
What layout needs for a moment, such as a flow stack's lines (`UiFlow`) or a grid's column widths (`UiGridRows`), comes from `UiSpare<T>`, a stack of spares per thread: take one, use it, clear it and give it back.
Layout code loops over `node.Children` and skips nulls itself, since LINQ and `foreach` over an interface both allocate.
Test a flag with `&`, not `Enum.HasFlag`, which boxes until the JIT's second tier.
`UiNode` only calls `Body`.
`UiView.Body` is virtual and calls `Build()`, so a component overrides either one, and one that overrides neither throws from `Build` when it's first drawn.
`BuildTests` checks every view in Super overrides one.
`UiBodyHooks` holds a component's states and the states its last Body read: a `State<T>` tells each reader's hooks when it changes.
`Use(() => ...)` is a hook slot too, a `UiSelection<T>` holding the selector from the last run of Body and the value it gave.
The first `Use` signs the component's hooks up with the tree's `UiClock`, and `UiClock.Advance` asks every watched component at the start of each update whether a selector's value is no longer equal to the one Body got.
The watched components are a plain list, `UiSelectors`, which the clock holds, and a component leaves it when its node leaves the tree.
The poll comes before the clock's check for an unchanged time, since game state can change between two updates at one time.
One that changed marks its node, so only its Body runs again, and each run swaps in the new selector, so it reads what the component holds now.
Only the selectors the last run of Body reached are asked, so one behind an early return stops costing anything.
A selector that throws in the poll counts as changed and the exception is dropped: the poll runs before `UiLayers.Mount`, so the view may be about to leave along with what it read, and a root that's being replaced, as by hot reload's stopped panel, must not throw again.
If the view stays, Body runs again and `Select` throws with the component's name.
`Poll` compares and doesn't keep the new value: the run of Body that follows reads it again, and the slot's value stays the one that Body last showed.
A component stops at its first changed selector, so a poll costs one call and one compare per selector while nothing changes, and no garbage unless the selector makes some.
It's polled, not pushed, so game state stays plain fields with nothing to raise.
A scroll view's position is a `UiScrollState` on its node.

`UiSizeMemo` keeps a node's last six measurements, oldest out.
A stack asks each child about four proposals (none, zero, infinity and its share), and a wrapping text in a row is asked about two more widths as the row is placed.
The measurements outlast a layout.
`UiNode.Update` clears them on a node that changed and on every node with a change below it, so the next layout measures only those again, and a row of buttons whose lambdas are new each frame doesn't measure their labels again.
Only a new `UiTree.Scale`, which changes how text measures everywhere, clears them all.
What moves without a new description, such as scrolling, focus and hover, asks for layout with `RequestLayout`, which places and draws again but keeps the sizes, since none of them change one.

### Measuring

`tools/Super.UiBench` measures what an interface costs per frame, in microseconds and in bytes of garbage.
Run it with `dotnet run --project tools/Super.UiBench -c Release`, and with a scenario's name after it to run only that one.
It measures `BenchHud`, a sample side panel of about 400 views: a stockpile line, 40 unit rows with a health number and bar, and 8 buttons.
The tests use the same sample, so a test and the bench measure the same thing.

Each scenario warms up for 200 frames and then averages 2000:

- `idle-same` hands the tree the same view every frame.
- `idle-rebuilt` builds the interface again every frame from state that didn't change.
- `one-change` builds it again after the last unit's health changed.
- `relayout` hands it the same view while the screen's height changes, so only layout and drawing run.
- `idle-selectors` hands it the same view, whose parts read the game through `Use`, while nothing changes.
- `one-change-selectors` does the same after the last unit's health changed, so one row's Body runs.

The build columns are the game's side: making the views.
The update columns are Super's side, `UiTree.Update`: comparing the views with last frame's, laying out and drawing.
Bytes in the update column are garbage Super itself makes, except in `one-change-selectors`, where they're the records the row's Body builds, since Body runs inside the update there.

### Stacks, grids and lazy rows

Stacks share their room by flexibility, least flexible first.
`Stack.Share` also asks each child its ideal size, and while the ideal sizes of the children left still fit in the room left, each is offered at least its ideal.
Without that floor, a row placed at the width it measured would offer a wrapping text only an even share and wrap it.
When children have `LayoutPriority`, `AllotByPriority` serves them a priority at a time, highest first: each group gets the room left after keeping back the lower groups' smallest sizes, and shares it by flexibility as above.

This runs for every stack on every layout, and LINQ and new arrays are slow in the browser's interpreter.
So it works in a `StackLine`, arrays a stack takes from a per-thread free list for one measure or place and gives back after, with an insertion sort that keeps equals in order.

`Grid` with `GridRow`s builds a `UiGridRows` for the width offered: each column's ideal width, which columns stretch (a cell measured wider when offered infinity), then `Fit` hands out the room left or shrinks the columns alike.
`GridRow` measures to nothing, since only the grid knows its columns.
`FlowStack` breaks its children into `UiFlowLine`s with `UiFlow`.

`LazyVStack` keeps a `UiLazyWindow` (the first row made and how many) in its state and makes only those rows, under a `UiLazyRows` that measures the whole column from the row height and places each made row at its index.
After placing, `UiLazyRows` finds the scroll view round it and works out which rows it shows.
When some aren't made, it sets the window to them plus a screen either side.
Setting state during layout re-runs the Body next update, so rows scrolled into view far past the window appear a frame late.
With no scroll view round it, the window grows to every row.

`Table` is a `UiTableFrame` holding its title row, a line, and a scroll view round a `LazyVStack` of rows.
`UiTableFrame` narrows the title row by the scroll bar's lane when the rows overflow, since `ScrollView` gives its bar a lane of its own and the rows would otherwise end short of their titles.
Every title row and row is a `UiTableRow`, a container that puts each child in the next column of a shared `UiTableColumns`: the fixed widths, with the rest sharing the room left.
The columns compare by value, so a table built again keeps its rows.
`UiTableOrder` sorts the items with a stable `OrderBy` and keeps a copy of the items it sorted, so a list filtered again into a new array with the same items costs a look down it, and a list changed in place still sorts again.
It keeps each item's sort key too and sorts again when one changes, since items such as units are often changed rather than replaced.

### Showing and hiding

`UiView.Shows(node, child)` says whether a child node takes part this frame.
`IsShown` walks that up the tree, and drawing, hit tests, focus stops and `UiElements.Collect` all ask it.
So a hidden view, or a `ViewThatFits` child that wasn't picked, stays mounted and keeps its state, but is never drawn, clicked, focused or seen by tests.
`HiddenModifier` answers no, and `ViewThatFits` answers yes only for its `Chosen` child, the first whose ideal size fits the proposal along its axes, or the last when none does.

### Environment

`UiEnvironment` carries the text style (`TextLook`), the `Theme`, `Disabled` and the `ControlSize` down the tree.
`StyleModifier` and `EnvironmentModifier` change them for everything inside.
A `Tone` becomes a colour where `.Foreground(tone)` is, from the theme in force there, so a `.Theme(...)` further in doesn't recolour it.

### Drawing

Views draw into a `UiDrawList`, which holds the quads, the shown text and which quads are images.
Its `UiDrawNesting` keeps the clips and opacities that wrap what's drawn now, and a scale.
`.Scale` pushes a zoom about a centre, and `Place` turns each laid-out rect into the drawn one before it's clipped, so text is drawn at the scaled size and the layout never knows.
The shapes (`AddBox`, `AddEllipse`, `AddArc`, `AddSegment`, `AddShadow`) are extensions in `UiShapeDrawing`, which build one `OverlayQuad` each and hand it to `UiDrawList.Add`.

Rendition's `OverlayQuad` is one shape.
`Kind` picks a box (rounded, a character or an image), an ellipse, an arc, a line (`Segment`) or a shadow, and `Gradient` fills it with a linear or radial gradient from `Color` to `Color2` along `GradientPoints`.
Each corner has its own radius in `Radii`, and the clip's in `ClipRadii`.
`overlay.frag` draws every kind from a signed distance with one pixel of antialiasing, so the whole interface stays one draw call.
A shadow is a rounded box blurred through the error function, with its caster cut out a pixel inside the caster's edge, so a caster that only partly covers a pixel doesn't leave a dark seam.
Text blends in linear light, which draws dark text on a light ground thin, so `glyphCoverage` gives dark text the coverage sRGB blending would.

### Text

`GlyphAtlas` measures and draws text.
`UiFontFace` is one font at one size and draws its characters into the shared `UiGlyphSheet`.
The sheet doubles from 1024 up to 4096 pixels across when a character doesn't fit.
Characters keep their place in pixels, and `UiDrawList.ScaleSheet` moves the quads drawn before it grew, since their UVs are shares of the sheet.
Faces are kept by font, weight and size, the built-in Inter's under a null `GameFont`, so a game's fonts and Inter share the sheet.
`UiLineBreaker` wraps lines and cuts them at a line limit.
Inter's Medium, SemiBold and Italic files are read the first time text asks for them.
A game's font has only regular and bold, so its weights fold onto those two.

`UiFontFace.Kerning` reads each pair of characters from the font once and keeps it: basic Latin in a table, other pairs in a dictionary.
stb_truetype searches the font's tables for every pair, which is slow.
Inter's kerning is in a form stb doesn't read, so with the built-in font every pair is zero.

### The mouse

`UiPointer` routes mouse events between the interface and the game.
`UiGestures` keeps what the buttons hold and drag, `UiHover` how things under the cursor look, and `UiScrolling` moves scroll views.
`UiScrollBar` is where a scroll view's bar and thumb are, sized by the theme's `ThemeScrollbar`, which the view reads from its node's environment.
The bar's lane is always the full `Thickness`, for presses and for the content's room; only the drawn thumb is inset across it, so a slim thumb is still easy to grab.
`UiScrolling` moves a view by its environment's `WheelStep` for each notch of the wheel, which `WheelStepModifier` sets apart from the theme, so a theme set further in keeps the step.
`UiHover` shows only the nearest clickable under the cursor as hovered, so a `Pressable` round other buttons loses its hover to them.
A `Hoverable` is shown hovered whenever the node under the cursor is at or inside it, so any number of them, nested, are hovered at once, beside the one clickable.
A press on a `SlideModifier` starts a `SlideHold`.
Moves only note where the cursor went, and `Deliver` hands the slide over with `TakeSlide` before the clicks, once a tick with the latest place, so a fast drag doesn't call `OnChange` once per mouse event.

### Controls

The controls (`Toggle`, `Slider`, `Stepper`, `Picker`, `ProgressView`, `Gauge`) are plain views made of the parts above.
`MeterBar` draws a track with a filled part and an optional thumb, and `MeterRing` a ring with something inside it.
Each control wraps itself in a `SemanticsModifier`, and `UiElements.Collect` turns those into the `UiElement`s that `UiTree.Elements` lists, folding in the `Disabled` around them.
An element's id is the first `.Id` on it or on the views around it that hold only it.
`UiIdSearch` is the walk `FrameOf` uses to find a view by id.

A `ClickModifier` can have a `Keyed` click instead of a plain one, which is told the modifier keys held as `ClickKeys`.
The mouse and the focus keys read them from the `KeyFeed` when they take the click, and a tap has none.
`ListView` and `Table` use it through `UiPicks`, which turns a click into one pick or into a set of picks, and keeps in state the row a Shift click stretches from.
The new set keeps the comparer of the game's set when that is a `HashSet`, so picks made by id stay picked.

### Focus

Focus lives in `UiFocus`, which `UiPointer` owns.
A stop is a `FocusModifier` with its `FocusKeys` (what Enter does, what left and right do, and a `UiTextInput` for a text field).
Every control wraps itself in one, and `.Focusable(...)` adds one.
`UiFocusStops` lists the ones that are mounted, turned on and of some size, in layout order, skipping stops inside a stop.
While a popup traps, the list holds only the stops inside it.

`UiFocusTrap` notes which node had focus when each trapping popup opened, and moves focus into the popup, onto its `DefaultFocus` (which a dialog puts on its Cancel button) or else its first stop.
It hands focus back to that node when the popup closes, if it's still there.
Escape and East go to `UiFocusTrap.Back`, which first goes back in a navigation stack and otherwise runs the top popup's dismiss.

A `NavigationStack` with pages to go back through, and a `TabView`, wrap their view in a `SignUpModifier`.
It signs the way back or the tab switch up with `UiLayers.CanGoBack` and `UiLayers.SwitchesTabs` while the tree is placed.
Parents place before their children, so the innermost one wins.
`UiLayers.Clear` forgets both before each layout, and `GoBack` and `SwitchTab` only hand one out when its node is mounted and, while a popup traps, inside that popup.
So a stack in a sheet goes back first, but a menu over a stack closes first.
`TabKeys.Bumpers` takes the gamepad's bumpers for the tab switch at the end of `UiFocus.Pad`, so the game doesn't see them.

`UiFocusMark` holds the focused node and whether its marker shows: always for a text field, and otherwise once a key has moved focus.
`UiTree.Layout` calls `StartDraw`, which keeps the last layout's marker as where a slide starts.
`FocusModifier` asks `Place` for the marker while drawing: the highlight's glow and fill in `Emit`, behind the control, and the edge or ring in `EmitAfter`.
A text field still places the marker in `Emit`, so its edge slides in from the last control, but draws no glow or fill there; `FieldEdge` draws a 1-unit edge in `Ring` and a 3-unit band of it at 35% just outside, in either look.
A new node starts a 0.14-second ease-out from the old marker only when the old node is still mounted and in the same layer (the same root above it, which stops at a popup's `LayerView`), and the environment isn't still.
Until it lands, `Landed` is false and `UiTree.Update` lays out every tick, as it does while the clock moves.

Tab walks the list.
`UiFocusStops.Toward` picks an arrow's stop, one whose middle lies that way.
Stops in line, overlapping it sideways, always win over the rest, so an arrow follows a row past a locked control rather than stepping into the next row.
Among them it scores the gap plus twice how far a stop misses sideways, with a hundredth of the sideways drift to break ties.
Inside a `FocusWrapModifier`, when the nearest stop that way is outside it or there's none, it searches again among the stops inside, from a copy of the focused rect moved past the far edge, so the stop furthest back wins.

### Keys and the gamepad

Keys reach the game through `KeyFeed`.
`GameLoop` turns `Routes` on, so the window's key downs, ups, repeats and typed characters wait in `Events` in order.
Once a tick, before the clicks, `UiFocus.PumpKeys` reads them.
A key it uses is taken, and the key's up is taken with it, so the game sees no part of a press; everything else is applied to the `ButtonSet` as it would have been without routing.
Repeats only ever re-press a taken key, or one that a field with `SharesKeys` used.

The gamepad can't be queued that way, as it's polled.
So `UiFocus` reads its buttons before the tick rolls and calls `ButtonSet.Take` on the ones it uses, which hides the press until the button is let go.
The left stick and d-pad go through `UiPadRepeat`, which moves at once, after 0.4 s and then every 0.1 s, counted in ticks so it replays exactly.
`GamepadInput.LeftStickTaken` centres the stick for the game while focus is on.

### The device in use

The device in use is set by the feeds, not read from the tick, so input the interface takes still counts.
`KeyFeed`, `MouseFeed` and `TouchFeed` set `InputTick.PendingDevice` as events arrive.
For the mouse that's a button, the wheel, or 4 pixels of travel added up while another device is in use, so a slow move counts and shaking doesn't.
`GamepadInput.Polled` sets it on a newly pressed button or a stick or trigger newly past half (a trigger 0.1 past it), so a button or stick held from before doesn't steal it back.
`Input.Roll` copies it into the tick-gated `Input.Device`.
The pad's family comes from its name in `Devices.FamilyOf`.

`UiPointer.Pump` hands the pending device and family to `UiLayers.Root`, the `UiEnvironment` every layer starts from, so prompts switch in the frame the player does.
`PromptGlyphs` and `PadGlyphs` turn a `Binding` into the glyphs `ButtonPrompt` draws.
`ActionPrompt` copies its bindings when it's made, so a rebind makes it compare unequal and draw again.

### Game controls

The game controls hang their state on modifiers that the input code looks for.

A `Holdable` is a `HoldModifier` holding its progress `State<float>`, and a `HoldButton` is a `Holdable` with a ring.
Once a tick `UiPointer.BeforeRoll` hands `UiFocus.Tick` the node held down: the finger's, else the mouse's (`UiGestures.Pressing`, while the press is still over the node it started on).
When neither holds one, `UiTakenKeys.Holding` gives the focused stop while Enter, Space or South is still down after activating it, and `UiHolds.Tick` gets the result.
Failing that, it gives the hold a `Key` took: on a key going down, unless a text field has focus, `UiFocus.Press` asks `HoldModifier.ForKey` for the hold with that key inside the focused stop, or else the first in the trapping layer, takes the key and notes the hold with `UiTakenKeys.HoldsWith`, which holds while the key stays down.
`UiTakenKeys.Remove` forgets the hold when its key comes up, so a later press of that key in a text field doesn't find it again.
Until then the key holds nothing else: `UiTakenKeys.Holds` keeps its repeats from pressing again once the hold has run, and a layer change in `UiFocus.Tick` drops the hold with `DropKeyedHold` but keeps the key.
`UiHolds` counts ticks on that node, so a hold replays exactly, empties the progress when the node changes, and queues the action and the `Confirm` cue on the tick it fills.
A focus repeat doesn't press a hold button again.

A listening `KeyBinder` wraps itself in a `CaptureModifier` for its device, and `.OnAnyPress` wraps its view in one with no device, which takes a press from any.
`UiListening.In` searches the top popup, or the tree, for one only when a key, a mouse button or a pad button goes down, or the stick is held.
`UiListening.Key` (from `UiFocus.Take`), `UiListening.Mouse` (from `UiFocus.Pointed`, which `UiPointer.Down` asks first) and `UiListening.Pad` (at the start of `UiFocus.Pad`) hand it the press before anything else sees it, and swallow presses from a device it doesn't take.

A `RadialMenu` is a `RadialModifier` holding its aim.
`UiPointer.Moved` aims it from the angle to the middle of its frame through `UiRadial.Point`, and `UiFocus.Pad` asks `UiRadial.Steer` next.
While the focused stop holds a wheel, the stick aims it instead of moving focus, and the aim stays when the stick springs back.
Its slices are `Arc`s with `FlatEnds`, which `overlay.frag` cuts along the lines from the middle.

### Touch

Fingers come in through `TouchFeed`, routed the same way: with `Routes` on, downs, moves, ups and cancels wait in `Events`, and `UiPointer.Pump` hands each to `UiTouch`.
A finger the interface doesn't take is applied to the feed's own fingers, which `TouchInput` rolls into the tick's `Touch` list, keeping a lifted finger for one more tick marked `Released`.

`UiTouch` takes the first finger that lands on a view and keeps its gesture.
It's a `Press` until it moves 10 units, then a `Panning` of the nearest scroll view along the way it mostly moved, or a `Slide` on a slider from the start.
A pan's speed is smoothed each tick and set to nothing after a tick at rest, so a drag that stops doesn't fling.
Past 20 units a second the lift starts a `Fling`, which keeps a tenth of its speed per second and stops at an edge.
A press counts ticks towards its long press, so it replays, and the long press turns the gesture `Spent` so the lift doesn't tap.

GLFW has no touch, so on Windows `WindowTouch` subclasses the window with `SetWindowLongPtrW` and reads `WM_POINTERDOWN`, `UPDATE`, `UP` and `CAPTURECHANGED` for pointers of the touch type.
It answers them so Windows doesn't turn them into mouse messages.
Pen and mouse pass on to GLFW.

### Window focus on Windows

On Windows, GLFW checks focus with `GetActiveWindow`, which looks only at the window's own thread.
A window that opened behind another app is active there, so GLFW reports it focused, and a disabled cursor gets a `ClipCursor` that holds the player's cursor in the game while they use another app.
So `OsWindow.HasFocus` also asks that the window be `GetForegroundWindow`.
`WindowCursor.ModeFor` locks only while it has focus, and `WindowInputFeed.PollFocus` feeds `input.Window` each frame from that answer, since clicking into such a window sends no focus event.

### Text fields

A text field keeps a `UiTextEdit` (the text, caret and anchor, in UTF-16 indexes kept off the middle of a surrogate pair) in its `TextFieldMemory` state.
`UiTextKeys` turns a key into a new edit, and `UiTextInput.Apply` queues one `OnChange` a tick with the text as it ends up.
`Apply` runs the field's `Filter` first, so the draft it shows until the game passes the text back is already filtered; the caret goes after what the filter keeps of the text before it.
Typing or pasting that the filter keeps nothing of is dropped, so it doesn't delete the selection.
`UiTextInput.Type` joins the two halves of a typed surrogate pair into one edit, so a filter never sees half a character.
The memory also keeps the text the caret was last placed in (`Held`): when the game describes the field with another text, the edit has its caret at the end until the player moves it.
`UiFocus.Focus` puts the caret at the end of a field that takes focus, or selects all of its text when it has `SelectsOnFocus`.
`UiFocus.Pointed` then puts the caret where the click was, except on the click that gave such a field focus, which would undo the selection.
`UiFocus` takes a key the field used away from the game, unless the field has `SharesKeys`: then the press is used and still not added to the taken keys.
Instead `UiTakenKeys.Share` notes it with the field, so its repeats go on editing while that field has focus, except for a key that leaves the field, such as Enter, which does it once.
Each repeat checks that again, as a field that has changed since the press, to one line for example, may no longer edit with the key.
An Escape that clears a field is spent (`UiTakenKeys.Spend`): its repeats do nothing until it's let go, or holding it would also let go of the field and close the popup round it.
The caret is drawn by the theme's `ThemeCaret`, which the input views read from their node's environment, and which also sets the room they leave after the text and how far in the prompt starts.
A field with several `Lines` puts its `MultilineInputView`, which is as tall as all of its text, in a `ScrollView` inside a `MultilineViewport`.
The viewport is as tall as the rows asked for, and scrolls to the caret only when the text or the caret changed since it last did (`UiScrollState.Followed`), so the wheel can move away from it.
A press on that scroll view's bar leaves focus and the caret alone.
Copy and paste go through `KeyFeed.Clipboard`, which only holds the text in a headless run, so tests never touch the system's clipboard.
`SearchField` is a `TextField` with `Searches` set, which puts the magnifier and the clear button inside the field's box beside the text.
The clear button can't take focus, so Tab goes from the field to the next control.

### Motion

Motion runs on `UiClock`, which `UiTree` owns.
`LoopDraw` passes the frame's clock to `UiTree.Update`, so a headless run moves on exactly with its ticks.
A tree updated without a time moves a 60th of a second each update, and a second update at the same time, as after the pointer moves, wakes nothing.
An unmounted node takes its hooks off the clock.

A `UseAnimation` slot is a `UiAnimation` in the component's `UiBodyHooks`.
It keeps where it set off from, when, the target, the seconds and the easing, and `At(now)` works out where it is.
A new target retargets from where it is now, so a change halfway turns round.
While one hasn't arrived, the hooks call `UiClock.NextFrame`, and at the start of the next update `Advance` marks those components changed, so only they run again; they ask again for as long as they're moving.
`UseTime` asks every frame.
`UiClock.Moving` (`HeadlessRun.Animating` in tests) is whether anything asked.
Inside `.Animations(false)`, `UiEnvironment.Still` is set: animations retarget with no seconds and `UseTime` returns zero without asking for a frame, so a still interface does no work between changes.
A `Pressable` also skips its squash there, as one that landed at once would still make it jump.

`.Transition(...)` is a `TransitionView`, a component that animates its own alpha and offset in from zero the first time it mounts, so it takes its full room at once; popups wrap their content and scrim in one.
The reconciler drops a removed child at once, so an exit lives in a component that stays.
`Presence` animates towards 0 and only turns into an empty `NothingView` once it gets there.
A `NavigationStack` keeps the page it left in a `PageSlide` and draws both pages under their own ids until the slide ends, so each keeps its state while it moves.

### Sounds

Interface sounds are asked for where the thing happens:

- a click let go on its button (`UiPointerSearch.Clicked`, which the mouse and touch share, and which asks for `Denied` on a disabled one);
- the look changing to hover in `UiHover`;
- focus moving, stepping or activating in `UiFocus`;
- popups opening or going back in `UiFocusTrap`.

Each goes to the tree's `UiCues` as the sound from that node's theme.
`UiCues` keeps a sound once however often it was asked for, and drops an `Open` within a quarter second of a `Press`, so a button that opens a sheet is heard once.
`InterfaceSounds`, a draw hook, takes the queue each frame from the tree the frame before drew and plays it flat on the `Interface` channel, so a sound comes one frame after what made it.
The built-in sounds are samples that `UiSynth` makes the first time one plays, short gliding tones with a fast decay, added to the content as clips named `interface/...`, so they need no files and go through the same mixer as any other sound.
