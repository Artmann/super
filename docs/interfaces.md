# Interfaces

This page is about menus, panels, buttons and heads-up displays: everything drawn flat on top of the game.

Worlds are flat lists, redrawn every frame.
Interfaces are the opposite: they're trees, and most of a tree stays the same from one frame to the next.
So `Super.Ui` works like SwiftUI.
You describe the interface with small records, and Super works out what changed.

```csharp
using Super;
using Super.Ui;

record StatRow(string Label, string Value) : UiView
{
    public override UiView Body => new HStack(Spacing: 24f)
    {
        new Text(Label).Foreground(Color.Hex("#9FD3E0")),
        new Spacer(),
        new Text(Value).MonospacedDigit(),
    };
}

record ColonyPanel(Colony Colony) : UiView
{
    protected override UiView Build()
    {
        int workers = Use(() => Colony.Workers.Count);
        int wood = Use(() => Colony.Wood);
        return new VStack(HorizontalAlignment.Leading, Spacing: 4f)
        {
            new Text("Colony").Bold().FontSize(16f),
            new StatRow("Workers", $"{workers}"),
            new StatRow("Wood", $"{wood}"),
        }
        .Padding(12f)
        .Background(Color.Hex("#06202C", 0.72f))
        .FixedSize();
    }
}

class MyColony(Colony colony) : IGame
{
    private readonly UiView _ui = new ColonyPanel(colony)
        .Padding(16f)
        .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading);

    public UiView? Ui => _ui;

    // Update and Draw as usual.
}
```

A component is a record with a `Body`.
A short one is a property, as `StatRow`'s.
One with more to it overrides `Build()`, the same thing written as a method, as `ColonyPanel` does.
Override one of the two: a component that overrides neither throws when it's first drawn.
`ColonyPanel` and `StatRow` are components, and you use your own exactly like the built-in ones.
`Use` reads a value from the game, and Super runs `Body` again when that value changes.
You describe the whole interface, and Super finds the differences.

Layout and text work in headless runs too, so [a test can check](testing.md#checking-the-screen) what text is shown and where.

## Reading game state

`Use(() => ...)` in `Body` reads a value from your game.
The function you give it is called a selector.
`Body` runs again only when the value it returns changes, so a panel that shows the wood count does no work while the count stays the same.

```csharp
int wood = Use(() => Colony.Wood);
bool hungry = Use(() => Colony.Food < Colony.Workers.Count);
```

Super runs the selector of every view in the tree each frame to see whether its value changed, so keep it a plain read: a number, a bool, an id.
That includes views you can't see, such as a tab that's hidden.
Turn the value into text in `Body`, which only runs when there's something new to show.
Don't change anything in a selector.
Call `Use` the same number of times and in the same order on each run, as with [`UseState`](#state).

A selector that returns a new list or a new object each time never looks equal to the last one, so that view runs every frame.
It still shows the right thing, it only isn't cheaper.
Strings, records and record structs compare by what's in them, so a selector can return one of those.
A selector that builds a string makes garbage every frame though, so return the number and build the string in `Body`.

A selector can outlive what it reads by a moment: Super checks it before it takes the frame's new views, so a row's selector runs once more after its unit was removed.
If it throws then, Super counts it as changed and carries on, and the row goes with the new views.
If the view is still there, `Body` runs again, and the error you get names the view.

Super still reads `Ui` every frame.
Return one component, or keep the view in a field as `MyColony` does, and let the components inside read what they need.
Then Super is handed the same view each frame, and only the components whose values changed run.

A game can also own a `State<T>` and hand it to its views.
Setting its `Value` runs the views that read it, with nothing checked in between:

```csharp
class MyColony(Colony colony) : IGame
{
    private readonly State<string> _notice = new("");

    public UiView? Ui => new NoticeBar(_notice);

    public void Update(GameTime time)
    {
        if (colony.Starving)
        {
            _notice.Value = "The colony is out of food";
        }
    }
}

record NoticeBar(State<string> Notice) : UiView
{
    public override UiView Body => new Text(Notice.Value);
}
```

Views built from plain values in `Ui`, such as `new Hud(player.Gold, player.Lives)`, work as they always have.
Super compares the new record with the last one and skips it when they're equal.
A selector saves building those records in the first place.

## Views

| View | What it does |
| --- | --- |
| `Text("Hello")` | Text. It wraps at spaces when it's offered too little width. See [Text that doesn't fit](#text-that-doesnt-fit) |
| `VStack`, `HStack` | Children top to bottom, or left to right |
| `ZStack` | Children on top of each other, the last one in front |
| `Spacer()` | Pushes its neighbours apart along the stack |
| `Image(content.UiImages.Image("icon.png"), ImageFit.Contain)` | An image, stretched, fitted (`Contain`) or filling (`Cover`), with an optional tint. With `Slices` it's a 9-slice; see [Art panels](#art-panels) |
| `ScrollView()` | Scrolls what's inside it with the wheel or a draggable bar. Give it a height, or it grows to fit. `ScrollView(Offset: 120f)` starts that far along, and goes there again when the number changes. `ScrollView(Pans: true)` is dragged like a map too: the middle button from anywhere inside it, the left button from where there's nothing to click, slide, carry or type in. One inside another moves both |
| `ListView<T>(items, row, selected, onSelect)` | A scrolling list of rows you can hover and pick, one or several. See [Lists and tables](#lists-and-tables) |
| `Table<T>(items, columns)` | Rows in columns under titles that sort them. See [Lists and tables](#lists-and-tables) |
| `Grid { new GridRow { ... } }`, `Grid(Columns: 6)` | A table whose columns line up, or equal columns filled left to right. See [Grids](#grids) |
| `FlowStack(spacing, lineSpacing)` | Children in a row that wraps onto new lines, like words |
| `ViewThatFits { ... }` | Shows the first child that fits the room |
| `Guarded(content, error => view)` | Shows something else when describing its content throws. See [A part that may fail](#a-part-that-may-fail) |
| `LazyVStack<T>(items, row, rowHeight)` | A column that only makes the rows near the screen, for very long lists. See [Lazy lists](#lazy-lists) |
| `Pressable(look => view, onClick)` | Anything clickable, drawn from whether it's hovered or pressed |
| `Holdable(state => view, onHold, seconds)` | Anything that has to be held, drawn from whether it's hovered or pressed and how full it is |
| `Hoverable(over => view)` | Drawn from whether the mouse is over it or anything inside it, such as a panel whose controls show under the mouse |
| `Button("Craft", onClick, Disabled: true)` | A ready-made `Pressable` with a label. See [Controls](#controls) |
| `Toggle("Music", on, set)` | A switch, or a checkbox with `Style = ToggleStyle.Checkbox` |
| `Slider(value, set, min, max)` | Picks a number by dragging, smoothly or in `Step`s |
| `Stepper("Players", count, set, min, max)` | A whole number with minus and plus buttons |
| `Picker<T>("Difficulty", picked, options, set)` | One of a few `PickerOption`s, segmented or as radio buttons |
| `ProgressView("Loading", done, total)` | How far along something is, as a bar or a ring |
| `Gauge("Health", value, min, max)` | A reading on a scale, as a ring open at the bottom or a bar |
| `CountingText(value)` | A number that counts to a new value. See [Game feel](#game-feel) |
| `Presence(shown, content)` | A view that eases in, and out again before it goes. See [Game feel](#game-feel) |
| `Rectangle`, `RoundedRectangle(radius)`, `Capsule`, `Circle`, `Ellipse` | A shape that fills the space it's offered. See [Shapes](#shapes) |
| `Arc(start, sweep, thickness)` | Part of a ring, for progress rings, cooldowns and gauges |
| `new Icon(IconName.Search)` | A line icon, sized and coloured like the text around it |
| `Divider()` | A thin line across a stack, either way |
| `Badge("Rare", BadgeStyle.Secondary)` | A short tag for a count, a status or a rarity |
| `Label("Settings", new Icon(IconName.Menu))` | Text with an icon before it |
| `KeyHint("E")` | A keycap, for prompts such as "Press E to open" |
| `Card { ... }` | A raised panel for views that belong together. See [Containers](#containers) |
| `LabeledContent("Gold", "1,250")` | A label with a value or a control at the end of the row |
| `Form { new Section("Audio") { ... } }` | A settings screen of sections, with a line between each row |
| `DisclosureGroup("Advanced") { ... }` | A heading with a chevron that shows or hides what's under it |
| `TabView { new Tab("Video", page) }` | Pages a bar of tabs switches between |
| `NavigationStack<T>(path, title, root, destination)` | Pages that go deeper, with a bar and a way back |

## Modifiers

Modifiers wrap a view, so their order usually matters.

| Modifier | What it does |
| --- | --- |
| `.Padding(all)`, `.Padding(horizontal, vertical)`, `.Padding(top, trailing, bottom, leading)` | Adds room around the view |
| `.Margin(...)` | The same, but outside the view's background |
| `.Frame(width, height, maxWidth, maxHeight, alignment, minWidth, minHeight)` | Fixes the size, or lets the view stretch |
| `.FixedSize()` | Uses the size the view would like, whatever it's offered |
| `.Background(color)`, `.Background(Paint.Linear(...))` | Fills the view's area with a colour or a [gradient](#gradients) |
| `.Background(view, alignment)`, `.Overlay(view, alignment)` | Puts a view behind or in front, at the size of this one. Neither changes the size |
| `.Offset(x, y)` | Moves where the view is drawn and clicked, and leaves its neighbours where they were |
| `.Scale(factor)` | Draws the view bigger or smaller round its middle, without changing the layout or where it's clicked |
| `.Hidden()` | Hides the view but keeps its room. It can't be clicked or focused, and tests don't see it |
| `.LayoutPriority(priority)` | Lets a stack serve this view first when it's short of room |
| `.AspectRatio(ratio, ContentMode.Fit)` | Keeps the view at one width to height, the biggest that fits or, with `Fill`, the smallest that covers |
| `.Border(width, color)` | Draws a line inside the view's edge, following its corners |
| `.CornerRadius(radius)`, `.CornerRadius(new CornerRadii(...))` | Rounds the background, border and image, and clips what's inside. `CornerRadii` rounds each corner on its own |
| `.Shadow(ShadowSize.Medium)`, `.Shadow(color, blur, x, y, spread)` | Casts a soft [shadow](#shadows) under the box |
| `.Opacity(value)` | Fades the view and everything inside it |
| `.Foreground(color)`, `.Foreground(Tone.Muted)`, `.FontSize(pixels)`, `.Font(font)` | Styles text here and everywhere inside. A `Tone` takes its colour from the theme |
| `.TextStyle(TextStyle.Headline)` | Sets the size and weight from the theme's [text styles](#text-styles) |
| `.Bold()`, `.Weight(FontWeight.Medium)`, `.Italic()` | Sets how heavy text is, or slants it |
| `.TextAlign(TextAlignment.Center)` | Lines up each line of text inside its frame |
| `.Theme(theme)` | Gives everything inside [a theme](#themes) |
| `.Disabled()` | Turns off every control inside: they fade and ignore clicks. `.Disabled(false)` further in can't turn them back on |
| `.ControlSize(ControlSize.Small)` | Makes the controls inside smaller or larger |
| `.WheelStep(96f)` | Sets how far one notch of the wheel moves the scroll views inside, 48 unless set. Put it round the whole interface for a scroll speed setting: a `.Theme(...)` further in doesn't change it |
| `.MonospacedDigit()` | Gives digits one width, so changing numbers don't jiggle |
| `.LineLimit(lines)` | Keeps text here and everywhere inside to that many lines, ending cut text in "…" |
| `.Id(key)` | Names a view among its siblings, and lets a test or script [find it on screen](testing.md#finding-a-view) |
| `.OnClick(action)` | Runs on a left click |
| `.OnRightClick(action)` | Runs on a right press, or a finger held still for half a second, as a `.ContextMenu(...)` opens |
| `.Tooltip(view)` | Shows a view near the cursor after a short hover |
| `.Tooltip(view, delay)` | The same after `delay` seconds of hover; `0` shows it at once, as an inventory's item does |
| `.Draggable(payload, preview)`, `.DropTarget<T>(onDrop, canDrop)` | Lets the mouse carry a value from one view to another. See [The mouse](#the-mouse) |
| `.IgnoresPointer()` | Lets the mouse through, like CSS's `pointer-events: none` |
| `.OnSlide(fraction => ..., inset)` | Follows the left button held on the view, with how far across it the cursor is, for [controls of your own](#controls-of-your-own) |
| `.Semantics(role, label, value, isChecked)` | Says what a view of your own means, so tests [read it like a built-in control](testing.md#reading-controls) |

### The box

Five modifiers written next to each other make one box, in any order, as in CSS:

| Written | Result |
| --- | --- |
| `.Background(c).Margin(8f)` or `.Margin(8f).Background(c)` | Same thing: the margin is never filled |
| `.Border(1f, c).CornerRadius(6f)` or the reverse | Same thing: the border follows the corners |
| `.Margin(4f).Margin(4f)` | Margins in one box add up, to 8 |
| `.Padding(12f).Background(c)` | Padding comes first, so the background fills it |
| `.Background(c).Padding(12f)` | Padding comes after, so it stays outside the background |
| `.Background(c).Padding(1f).CornerRadius(8f)` | Padding ends the box, so that background stays square |

`Background`, `Border`, `CornerRadius`, `Opacity` and `Margin` are the five.
`Padding` and `Frame` go by order and end the box.
Gaps between children are the `Spacing` on a stack and the gaps on a `Grid`.

## Colors

`Color` takes whichever notation you like, and each one takes an optional alpha:

```csharp
Color.Hex("#06202C", 0.72f);        // also #RGB, #RGBA and #RRGGBBAA
Color.Rgb(6, 32, 44);               // 0 to 255
Color.Hsl(198f, 0.76f, 0.1f);       // hue in degrees, the rest 0 to 1
Color.Oklch(0.72f, 0.12f, 210f);    // lightness 0 to 1, chroma 0 to about 0.4, hue in degrees
Color.White with { A = 0.5f };      // change just the opacity
```

Oklch is the best one for building a palette, because colours with the same lightness look equally bright.

`Color` is for interfaces.
3D colours and lights stay as `Vector3`, because they're linear and a bright light can go well past 1.

## Themes

The built-in views take their look from a `Theme`: its colours, corners, shadows, text styles and control sizes.
`Theme.Dark` is the default and `Theme.Light` is the other.
Both are neutral greys, so they fit most games.
Change what you need with `with` and put it on any view, and everything inside takes it:

```csharp
var theme = Theme.Dark with
{
    Colors = Theme.Dark.Colors with { Primary = Color.Hex("#3B82F6") },
    Radius = 2f,
};

new VStack(new Text("Paused"), new Button("Resume", Resume)).Theme(theme);
```

The colours are in `theme.Colors`, and the shadows in `theme.Shadows`:

| Colour | Used for |
| --- | --- |
| `Background`, `Foreground` | Behind everything, and the text on it |
| `Surface`, `Raised` | Panels and cards, and what floats above them, such as menus |
| `Muted`, `MutedForeground` | Quiet fills such as a slider's track, and text that matters less |
| `Hover` | A row or quiet button under the pointer |
| `Primary`, `Secondary`, `Destructive`, each with a `...Foreground` | Buttons and badges, and the text on them. `Primary` also fills a switch that's on, the filled part of a slider, and progress |
| `Success`, `Warning` | Statuses |
| `Border`, `Input`, `Ring` | Lines between things, the edge and tint of a field, and the focus highlight's edge and glow |
| `Scrim` | Laid over the game behind a dialog |

Your own views can use the same colours through a `Tone`, so they change with the theme: `.Foreground(Tone.Muted)` is the theme's `Colors.MutedForeground`.
Corners are `RadiusSmall` (4), `Radius` (6) and `RadiusLarge` (10).

`ControlSize.Small`, `Regular` and `Large` set how tall controls are, their padding and their text size, from the theme's `Small`, `Regular` and `Large` metrics.
The theme also holds the sounds the controls make, in `Sounds`; see [Sounds](#sounds).
`Focus` says how the focused control shows: `FocusLook.Highlight`, the default, or `FocusLook.Ring`; see [Focus](#focus-the-keyboard-and-the-gamepad).

### Text styles

`.TextStyle(...)` sets text's size and weight by what it is, as SwiftUI does, from the theme's `Typography`:

| Style | Size | Weight |
| --- | --- | --- |
| `LargeTitle` | 30 | Bold |
| `Title` | 24 | SemiBold |
| `Title2` | 20 | SemiBold |
| `Title3` | 17 | SemiBold |
| `Headline` | 14 | SemiBold |
| `Body` | 14 | Regular |
| `Callout` | 13 | Regular |
| `Subheadline` | 13 | Medium |
| `Footnote` | 12 | Regular |
| `Caption` | 11 | Medium |

Change one with `Theme.Dark with { Typography = Typography.Default with { Title = new(28f, FontWeight.Bold) } }`.

### Gradients

`.Background(...)` and a shape's `.Fill(...)` take a `Paint`, which is a colour or a gradient.
A colour turns into a `Paint` by itself.

```csharp
Paint.Linear(top, bottom);                                       // top to bottom
Paint.Linear(from, to, angle: 90f);                              // left to right, as CSS's angles go
Paint.Linear(from, to, Alignment.TopLeading, Alignment.BottomTrailing);
Paint.Radial(center, edge, at: Alignment.Top, radius: 200f);     // the radius reaches the farthest corner unless given
```

Gradients mix in sRGB, as CSS does, and fade into a clear colour without turning grey.

### Shadows

`.Shadow(ShadowSize.Small)`, `Medium` and `Large` cast the theme's shadows.
For one of your own, give its colour, blur and offset: `.Shadow(Color.Black with { A = 0.4f }, blur: 16f, y: 6f)`.
A shadow follows the box's corners and isn't seen through a see-through background.

### Shapes

Shapes fill the space they're offered, so give one a size with `.Frame(...)` or let a stack stretch it.
A shape takes the text colour around it unless it's given `.Fill(paint)`, and `.Stroke(color, width)` draws its outline inside the edge:

```csharp
new Circle().Fill(Color.Hex("#22C55E")).Frame(width: 10f, height: 10f);
new RoundedRectangle(8f).Stroke(Color.White, 2f).Frame(width: 120f, height: 40f);
new Arc(Start: 0f, Sweep: cooldown, Thickness: 3f).Frame(width: 32f, height: 32f);
```

An `Arc` runs clockwise from the top.
Its start and sweep are fractions of a turn, so `new Arc(0f, 0.25f)` is the top right quarter.
Its ends are round.
With `FlatEnds` they're cut straight towards the middle, so arcs side by side make the slices of a wheel; keep each under half a turn.

### Canvas

Use `Canvas` to draw graphics of your own in a view, such as a graph or the connections in a skill tree.
Its callback reads the arranged `Size` and draws with coordinates from the top left of the canvas.
It can draw lines, polylines, filled rectangles and circles, images and text, clipped to its frame.

```csharp
new Canvas(static draw =>
{
    var mid = new Vector2(draw.Size.Width / 2f, draw.Size.Height / 2f);
    draw.Line(Vector2.Zero, mid, Color.White, width: 2f);
    draw.Circle(mid, 5f, Color.White);
}).Frame(200f, 100f)
```

The whole interface can draw 8,192 pieces a frame, and each line segment, filled shape, image or character in a canvas is one of them.
To avoid allocating, pass points you already have as a span and keep the callback in a field or make it `static`.
A canvas is drawn again only when the interface changes.
Set `Redraws = true` on one that draws something outside it, such as marks that follow a world camera or a value read live, and it draws again on every update.
Nothing is measured or placed again for it, as long as the canvas stays equal: keep its callback in a field or make it `static`, so a fresh lambda doesn't make the whole tree lay out every frame.
The Storybook's Canvas page has a line graph and a skill tree.

![The Canvas page showing a line graph and skill tree](media/ui-canvas.webp)

### Art panels

A game's panels are often pictures: a leather card with rivets, a stone frame round a dialog, a bevelled button.
Give the theme those pictures in `Panels`, and cards, popups and buttons are drawn on them instead of their boxes:

```csharp
var theme = Theme.Dark with
{
    Panels = new ThemePanels
    {
        Card = new PanelArt(content.UiImages.Image("ui/card.png"), 16f),
        Popup = new PanelArt(content.UiImages.Image("ui/frame.png"), new ImageSlices(24f, 20f, 24f, 20f)),
        Button = new PanelArt(content.UiImages.Image("ui/button.png"), 10f) { Tinted = true },
    },
};
```

Each picture is drawn as a 9-slice, so one small image fits a panel of any size.
The second argument says how far in from each edge the corners reach, in the image's pixels: the corners keep their size, the edges stretch along, and the middle stretches both ways.
`Scale` draws the corners bigger or smaller, for art made at another size.

`Card` is behind every `Card`.
`Popup` is behind dialogs, sheets, popovers, menus and toasts.
`Button` is behind the filled buttons, `Default`, `Secondary` and `Destructive`; outline, ghost, link and menu buttons keep their look.
Art is drawn in its own colours, but a `Tinted` picture takes the colour the box would have had.
So one pale button picture makes the primary, secondary and destructive buttons, and they lighten and darken under the pointer as boxes do.
Leave a panel null to keep its box.
`ThemePanels.None`, the default, keeps them all.

A theme's `Scrollbar` sets how scroll views draw their bar: its `Thickness`, the `MinThumb` length, its colours, and pictures for the track and thumb:

```csharp
var theme = Theme.Dark with
{
    Scrollbar = ThemeScrollbar.Default with
    {
        Thickness = 16f,
        TrackArt = new PanelArt(content.UiImages.Image("ui/scroll-track.png"), 4f) { Scale = 2f },
        ThumbArt = new PanelArt(content.UiImages.Image("ui/scroll-thumb.png"), 3f) { Scale = 2f },
    },
};
```

The content gives up `Thickness` for the bar, and the bar takes presses across all of it.
The bar takes at most half the view's width, so the content can still be reached.
A part without a picture is a box with round ends in `Track`, `Thumb` or `ThumbHover`.
The default is slim and see-through, like the bars on a Mac: a pale thumb with no track, which lets the panel behind it show.
`ThemeScrollbar.Light` is the same with a dark thumb, and `Theme.Light` uses it.
A thumb without a picture keeps `ThumbInset` in from each side of the bar, so it's thinner than the lane it sits in, and `ThumbHoverInset` while the pointer is over the bar, so it widens there.
A clear `Track` isn't drawn; give it a colour to show the lane.
A `Tinted` picture takes those colours, so its thumb lights under the pointer.
`ThumbHoverArt` is the thumb's picture while the pointer is over the bar; without it, an untinted thumb doesn't change.

A theme's `Caret` sets how text fields draw their caret: its `Width`, and its `Color` when it shouldn't take the text's.
`Snapped` moves its edges to whole pixels, so it's drawn hard-edged beside pixel art:

```csharp
var theme = Theme.Dark with
{
    Caret = new ThemeCaret { Width = 2f, Color = Color.Hex("#A5A1C9"), Snapped = true },
};
```

Any `Image` can be drawn the same way, without a theme:

```csharp
new Image(frame) { Slices = 12f, SliceScale = 2f }.Frame(width: 300f, height: 120f);
```

A sliced image fills the room it's offered instead of keeping its own shape.

![The art panels story in the dark theme, with boxes, and the textured one, with art](media/ui-art-panels.webp)

## Controls

Controls show the value you give them and tell you when the player changes it, like React's controlled inputs.
Keep the value in your game, pass it in, and store what `OnChange` hands back.
The change runs on the next tick, just before `Update`, like a click:

```csharp
new VStack(HorizontalAlignment.Leading, 12f)
{
    new Toggle("Subtitles", settings.Subtitles, on => settings.Subtitles = on),
    new Slider(settings.Volume, volume => settings.Volume = volume) { Label = "Volume" },
    new Slider(settings.Fov, fov => settings.Fov = fov, 60f, 120f) { Step = 5f, Label = "Field of view" },
    new Stepper("Players", lobby.Players, players => lobby.Players = players, 1, 4),
    new Picker<Difficulty>("Difficulty", game.Difficulty, Difficulties, picked => game.Difficulty = picked),
}
```

A control without an `OnChange` only shows its value.
Every control fades and ignores the pointer when it's `Disabled` or inside `.Disabled()`, and follows the `.ControlSize(...)` around it.

| Control | Choices |
| --- | --- |
| `Button` | `Style`: `Default` (filled with the primary colour, for the main action), `Secondary`, `Outline`, `Ghost`, `Destructive`, `Link` and `Menu`, a row as wide as its menu with the label at the start and nothing behind it until it's hovered or focused. `Icon` puts an icon before the label, and with an empty label it's a square icon button. `FullWidth` stretches it across its row with the label in the middle |
| `Toggle` | `Style`: `Switch`, which fills its row with the label at the start, or `Checkbox`, a box before the label. Clicking the label toggles it too |
| `Slider` | `Min`, `Max` and `Step`. A press on the track jumps there, and dragging follows the cursor even off the track. `Label` names it for tests |
| `Stepper` | `Min`, `Max` and `Step`. Each button turns off at its end of the range |
| `Picker<T>` | `Style`: `Segmented`, side by side with the picked one raised, `Radio`, one under the other, `Menu`, a button showing the picked one that opens a menu with it checked, or `Arrows`, the picked one between two arrows with a dot for each choice under it, which goes round at the ends |
| `ProgressView` | `Style`: `Linear` or `Circular`. A bar with a label shows the percentage beside it, and a ring shows it inside. Made with only a label, `new ProgressView("Connecting")`, it doesn't know how far along it is, so a ring spins and a piece of the bar sweeps across |
| `Gauge` | `Style`: `Circular` or `Linear`, `Tint` for its own colour, and `ValueLabel` for the reading shown in place of the number |

![Button styles, toggles, sliders and pickers in the storybook](media/ui-controls.webp)

A `Button` without a `Style` is the main action, filled with the theme's primary colour.
Give the buttons beside it `ButtonStyle.Secondary` or `Outline`:

![The Crafting example's Craft button, grey before and filled with the primary colour after](media/ui-button-default.webp)

### Game controls

Four controls are made for games rather than apps:

```csharp
new Picker<Quality>("Shadows", settings.Shadows, Qualities, picked => settings.Shadows = picked) { Style = PickerStyle.Arrows },
new HoldButton("Hold to delete save", () => saves.Delete(slot), Seconds: 1.5f),
new KeyBinder("Jump", actions.Jump, binding => actions.Jump = binding) { Default = Key.Space, Clash = ClashWith(actions.Jump) },
new RadialMenu("Quick items", [new RadialItem("Potion", Drink) { Icon = IconName.Circle }, new RadialItem("Torch", Light)]),
```

The arrow picker is the console settings row: left and right step through the choices and go round at the ends.

A `HoldButton` fills a ring while the mouse, a finger, Enter, Space or South is held on it, and acts once it's full.
Let go early and it empties.
To draw a hold your own way, such as a bar filling across a button, use `Holdable`, which hands its view a `HoldState` with the progress from 0 to 1.
Give either one a `Key`, such as `Key = Key.Delete`, and holding that key fills it too, without focus.
The key holds the one inside the focused control, or else the first in focus's layer: the top popup that traps focus, such as a dialog, or else the screen.
A focused text field still gets the key.
The hold takes the key before focus does, so with Escape, Tab or an arrow as its key, that key no longer closes popups or moves focus.
The game doesn't see the key go down or repeat while it holds, though a letter key still sends its character as text.
One press holds one hold: keep the key down after the hold has run, or after a popup opens over it, and nothing else fills.
Use it for actions that are hard to undo, such as deleting a save or skipping a cutscene, where a stray press shouldn't count.

A `KeyBinder` is one row of a controls screen.
A click, Enter or South sets it listening, and the next key or mouse button (or gamepad button, with `Device = InputDevice.Gamepad`) goes to `OnBind` on the next tick, without reaching the game.
Escape stops listening and changes nothing.
With a `Default`, a Reset button shows while the binding is something else.
`Clash` is for you to work out from your other bindings, and shows as a warning beside it.

A `RadialMenu` is a wheel of choices with the first at the top.
The mouse aims at the slice it's over, and the left stick aims the way it's pushed and keeps its aim when it springs back.
Left and right step round, and a click, Enter or South picks the slice aimed at, running its `Action` on the next tick.
It takes focus as it appears, so show it in a popup or while a button is held.
Set `TakeFocus = false` for a wheel that sits among other controls.

![Arrow pickers, hold buttons, key binders and a radial menu in the storybook](media/ui-game-controls.webp)

### Controls of your own

The built-in controls are made with `.OnSlide(...)` and `.Semantics(...)`, and a volume knob or a colour wheel of your own can use them too:

```csharp
new Knob(level)
    .OnSlide(across => SetLevel(across), inset: 8f)
    .Semantics(UiRole.Slider, "Level", UiSemantics.Number(level));
```

`OnSlide` hands over how far across the view the cursor is, from 0 to 1, once a tick for as long as the left button stays down.
`inset` keeps that much of each end out of the range, for a thumb whose middle stops short of the edge.

### A part that may fail

`Guarded` shows its content, and something else in its place when describing the content fails: when the `Body` of a component in it throws.
The rest of the interface is drawn as usual.
Use it round a part that comes from somewhere your game can't vouch for, such as a mod.

```csharp
sealed record ModPanel(Mod Mod) : UiView
{
    protected override UiView Build() => Mod.Panel();
}

new Guarded(new ModPanel(mod), error =>
{
    log.Add($"The mod's panel failed: {error.Message}");
    return new Text("This panel can't be shown.");
}).Id(mod.Version)
```

Ask the mod for its view inside a component, as `ModPanel` does, so that call is caught too.
A `Body` that gives no view counts as one that throws.

The function gets what was thrown and runs once for a failure, as a component's `Body` does, so it can read the theme and keep state.
Content that failed stays failed, so a mistake that's still there isn't thrown every frame.
To try the content again, give the view another `Id`, as when the mod was loaded again.
The Storybook's Guards story shows a panel that fails beside one that works, with a button that tries again.

What it doesn't catch:

- What the function itself throws.
- What a click handler throws, or a function given to `Use` when it's run again between descriptions.
- What's thrown while the content is laid out and drawn, such as by a `Canvas`.
- A tooltip or a drag preview of the content, which is described on its own.

## Focus, the keyboard and the gamepad

Every built-in control can take focus, so a menu works without a mouse.
The focused control is highlighted with a soft glow, and the highlight slides from one control to the next as focus moves.
A theme with `Focus = FocusLook.Ring` shows a thin ring round the control instead, as a web page does.
A text field shows focus the same way in either look: its edge turns the theme's `Ring` colour, with a soft band of it just outside and no glow over the box you type in.
Here's what moves focus:

| Input | What it does |
| --- | --- |
| Tab, Shift+Tab, once the game turns it on | The next or the previous control, in the order they're laid out, round to the start again |
| The arrows, the d-pad, the left stick | The nearest control that way. On a slider, stepper or picker, left and right change its value instead |
| Enter, Space, the gamepad's South button | Presses the focused control |
| Escape, the gamepad's East button | Leaves a text field |

A control that's turned off, hidden or gone is skipped.
A click anywhere but a text field clears focus, and the highlight stays hidden while the mouse is in use.

![Focus on a level button, passing the locked one by, and typing into a secure field](media/ui-focus-and-text-fields.webp)

Keys and buttons the interface uses are taken from the game.
While a control has focus, `input.Pressed(Key.Enter)` stays false for the press that pressed it, and the game sees no part of it, not even the release.
The same goes for gamepad buttons, and the left stick reads as centred while it steers.
With nothing focused, every key and button goes to the game.

`.DefaultFocus()` gives focus to the first control inside it as soon as it appears.
A main menu wants that, so the gamepad's South button starts the game straight away:

```csharp
new VStack(Spacing: 12f)
{
    new Button("Play", game.Start),
    new Button("Options", () => screen = Screen.Options) { Style = ButtonStyle.Secondary },
    new Button("Quit", game.Quit) { Style = ButtonStyle.Ghost },
}.DefaultFocus()
```

Without one, the arrows stay with the game until something has focus.

Tab reaches the game unless it turns Tab focus on, say in its constructor:

```csharp
input.TabMovesFocus = true;
```

Tab and Shift+Tab then move focus, and with nothing focused Tab starts on the first control.
While it's off, a focused text field still keeps them, unless it [shares its keys](#text-fields).

`.Focusable(...)` makes a view of your own a focus stop.
It takes what Enter does and, for a control with a value, what left and right do, as -1 or 1.
Leave the first out to press the click inside the view.
A focusable view holds whatever can take focus inside it, so a stepper's two buttons are one stop:

```csharp
new Card(chest)
    .Focusable(() => chest.Open(), step => chest.Turn(step))
    .Semantics(UiRole.Button, "Old chest");
```

A focused control inside a `ScrollView` is scrolled into view.

A game's menu usually wraps round: down from the last row goes to the first.
Put `.FocusWraps()` on it, and arrows that would leave it go round to the far end instead.
With `ButtonStyle.Menu` rows it looks like a main menu or a pause menu:

```csharp
new VStack(Spacing: 2f)
{
    new Button("Continue", game.Continue) { Style = ButtonStyle.Menu },
    new Button("Options", () => screen = Screen.Options) { Style = ButtonStyle.Menu },
    new Button("Quit", game.Quit) { Style = ButtonStyle.Menu },
}
.FocusWraps()
.DefaultFocus()
.Frame(width: 260f)
```

In tests, `run.FocusMarker` is where the highlight was last drawn, or null when it's hidden, and `run.Animating` stays true while it slides.

### Button prompts

A hint such as "Press E to open" should show the button in the player's hand.
`ActionPrompt` reads it from your [bindings](input.md#bindings): the first key or mouse binding while the player uses the keyboard and mouse, and the first gamepad binding once they pick up a pad.
It switches as soon as they do, and after a rebind it shows the new key:

```csharp
new HStack(Spacing: 24f)
{
    new ActionPrompt<Control>(actions, Control.Jump, "Jump"),
    new ActionPrompt<Control>(actions, Control.Interact, "Open"),
}
```

A key is drawn as a keycap with the short name keyboards print, such as Esc, Shift or PgUp.
A mouse button is a mouse with that button filled in.
A gamepad button is drawn the way its pad marks it: coloured A, B, X and Y on an Xbox pad, the four shapes on a PlayStation one, and on a Nintendo pad B at the bottom and A on the right.
On a touch screen `ActionPrompt` shows nothing, as there's no button to point at.

`ButtonPrompt` draws one binding, whatever the device, for a key list or a tutorial.
`Family` draws it for a given pad instead of the one plugged in:

```csharp
new ButtonPrompt(GamepadButton.South) { Family = GamepadFamily.PlayStation }
```

Both take the text's size, so `.FontSize(24f)` makes them bigger.
In tests each key or button reads as a `UiRole.Prompt` element, with its name as the label and its device as the value, such as `Cross (PlayStation)`.
Views of your own can read `Environment.Device` and `Environment.Gamepad` to change with the player too.

![Button prompts for each family of pad, and keys and the mouse](media/ui-prompts.webp)

## Text fields

`TextField` is a line of editable text.
It's a control like the others: give it the text and store what `OnChange` hands back.
The prompt shows in a muted colour while it's empty.
The box is a light tint of the theme's `Input` colour, edged in `Input`, so it stands out a little from the panel it sits on.
`SecureField` shows a dot for each character and won't copy or cut:

```csharp
new TextField("Player name", profile.Name, name => profile.Name = name),
new SecureField("Password", login.Password, password => login.Password = password)
{
    OnSubmit = _ => login.SignIn(),
},
```

A click focuses a field, and so does Tab once it [moves focus](#focus-the-keyboard-and-the-gamepad).
A focused field takes every key except the modifiers and the function keys, so typing a W doesn't walk the player.
Set `SharesKeys` on a field whose keys the game reads too, such as a console that completes on Tab and steps through its history with the arrows.
The field edits with them as before and `input.Pressed` still sees them, and Up and Down stay in the field instead of moving focus.
Holding a key such as Backspace goes on editing, and the game sees that as one long press.
Tab reaches the game from it only while Tab doesn't [move focus](#focus-the-keyboard-and-the-gamepad).
When the game passes a field text it didn't type, such as a completed command, the caret goes to the end of it.
Up, Down, Enter, Escape and a Tab that moves focus leave it, and Enter calls `OnSubmit` first.
Set `ClearsOnEscape` on a search box: Escape then empties it and keeps focus, and leaves it only once it's empty.
Set `SelectsOnFocus` on a field whose value is more often replaced than edited, such as a number in a form: all of its text is selected when it takes focus, by a click, Tab or any other way, so typing takes its place.
A click in it once it has focus puts the caret there.
Set `Filter` to limit what can be typed or pasted, such as `Filter = text => string.Concat(text.Where(char.IsAsciiDigit))` for a field of digits.
It runs before the text shows, while taking characters out in `OnChange` shows them for a moment first.
Typing or pasting something it takes out entirely changes nothing, and keeps the selection.
Inside the field:

| Keys | What they do |
| --- | --- |
| Left, Right, Home, End | Move the caret. With Ctrl (Command on a Mac) Left and Right go a word at a time |
| Shift with any of those | Selects |
| Backspace, Delete | Delete a character, the selection, or with Ctrl (Command) a word |
| Ctrl+A, C, X, V (Command on a Mac) | Select all, copy, cut and paste |

`OnChange` runs at most once a tick, with the text as it ends up.

Set `Lines` to two or more for notes or descriptions.
Text wraps to the field's width, Enter starts a new line, and Up and Down move between rows.
Text with more rows than that scrolls, by the wheel or the theme's scrollbar, and moving the caret or typing brings the caret back into view.

```csharp
new TextField("Notes", notes, value => notes = value) { Lines = 4 }
```

`SearchField` is a text field with a magnifier before the text, and a button after it that clears the text once there is some.
The clear button calls `OnChange` with `""`.
Its `Prompt` is "Search" unless you give another.
It filters nothing itself: filter your items with the text, as in [Lists and tables](#lists-and-tables).

```csharp
new SearchField(search, text => search = text) { Prompt = "Search servers" }
```

## Popups

Menus, popovers, sheets, alerts and confirmation dialogs open over everything else.
Each is declared on the view it belongs to, so it reads the state round it and takes its theme.
Keep whether it's open in your game, as with a control's value, and set it back when it closes:

```csharp
new Button("Delete save", () => asking = true) { Style = ButtonStyle.Destructive }
    .Alert(asking, () => asking = false, new Dialog("Delete this save?", "You can't undo this.")
    {
        Buttons =
        [
            new DialogButton("Cancel", null, DialogRole.Cancel),
            new DialogButton("Delete", () => saves.Delete(slot), DialogRole.Destructive),
        ],
    })
```

| Popup | What it is | Closes with |
| --- | --- | --- |
| `Menu` | A button that opens a list of `MenuItem`s under it | Picking a row, a click outside, Escape or East |
| `.ContextMenu(items)` | The same list, where the player right-clicks the view or holds a finger on it | The same |
| `.Popover(open, onDismiss, content)` | A small card under the view, or above it when there's no room below | A click outside, Escape or East |
| `.Sheet(open, onDismiss, content)` | A card in the middle of the screen over a scrim, for a form | A click on the scrim, Escape or East |
| `.Alert(open, onDismiss, dialog)` | A question in the middle of the screen, with its buttons in a row | Only its buttons. Escape and East press Cancel, or the only button |
| `.ConfirmationDialog(open, onDismiss, dialog)` | A choice of actions at the bottom of the screen, one under the other, with Cancel apart | Its buttons, and a click outside, Escape and East press Cancel |

A `MenuItem` has an `Icon`, a `Shortcut` shown at its trailing edge (the game still handles the key), and can be `Destructive`, `Disabled` or `Checked`.
`MenuItem.Divider` draws a line between groups.
A `DialogButton` is `Default`, `Cancel` or `Destructive`, and an alert with no buttons has an OK.
Picking a row or a button runs its action and then `onDismiss`, on the next tick like a click.

While a popup is open, it takes the pointer: a click outside it closes it, or does nothing for an alert, and never reaches what's under it.
Tab, the arrows and the d-pad stay inside it.
When it closes, focus goes back to the control that opened it.

Toasts are short notes in the bottom corner that leave on their own.
Make one `Toasts`, put it on the root of the interface, and show a toast from anywhere in the game:

```csharp
var toasts = new Toasts();

UiView Ui => new GameScreen(world).Toasts(toasts);

void Saved(int slot) => toasts.Show(new Toast("Game saved", $"Slot {slot}") { Icon = IconName.Check });
```

Each shows for four seconds, or the seconds you pass, and a click or tap takes it away sooner.
`MaxShown`, three by default, is how many show at once.
Toasts don't take the pointer or focus, so the game under them keeps working.

Tests find popups in `run.Elements` like any control: a menu's rows have `UiRole.MenuItem`, a dialog `UiRole.Dialog` with its message as its `Value`, and a toast `UiRole.Toast`.
A `Menu` is `Checked` while it's open.

![The storybook's menu, open under its button](media/ui-popups.webp)

## The storybook

The [Storybook example](../examples/Storybook) shows every view on its own and in its variations, in each theme.
Run it to see what's there, or open one page with `--story badges --theme light`.
The control stories keep their values, so you can try each control.
Some stories have an input script that plays them for a shot, such as `--story focus --script focus`.
`--theme textured` uses a theme drawn from [art panels](#art-panels).

The showcases, `title-screen`, `loading-screen`, `settings`, `inventory`, `main-menu`, `hud` and `character-creator`, are whole screens a game would have, built only from these views, and each one works.

![The storybook's shapes page in the dark theme](media/storybook.webp)

![The main menu, heads-up display, inventory and character creator showcases](media/ui-showcases.webp)

The settings screen uses arrow pickers, key binders on its Controls tab, and a held reset:

![The settings showcase before, with a dropdown, a segmented picker and a plain reset, and after, with arrow pickers and a hold-to-reset button](media/showcase-settings.webp)

![The settings showcase's Controls tab with key binders, beside its Video tab](media/showcase-settings-tabs.webp)

The main menu sits on a dusk sky over hills, with menu choices in a column that wraps and the title dropping in:

![The main menu showcase before, with filled buttons on a plain gradient, and after, on a starry dusk sky with menu-style choices](media/showcase-main-menu.webp)

The heads-up display has bars whose losses trail, gold that counts up, a compass, a minimap, subtitles and an achievement when the chest is opened:

![The heads-up display showcase before, with bars, a quest and a hotbar, and after, adding a compass, a minimap, gold and a subtitle](media/showcase-hud.webp)

![The title screen, with the game's name and "Press any button", and the loading screen, with a tip, a spinner and a filling bar](media/showcase-openings.webp)

## Layout

Layout works like SwiftUI's, and does what flexbox does:

1. A parent offers its child some space.
2. The child picks its own size. The parent has to accept the answer.
3. The parent places the child, using its alignment.

Stacks share their space out starting with the least flexible child, and spacers go last.
When there's room for every child at its ideal size, each gets at least that, so nothing wraps in a row that fits.
To make something grow like `flex-grow`, give it `.Frame(maxWidth: UiExtensions.Infinity)`.
To pin something to a corner, wrap it in a frame that fills the screen, as `MyColony` does above.
Otherwise the top of the tree is centred.

![Overlays, offsets, hiding, grids, flow stacks, views that fit and a lazy list in the storybook](media/ui-layout.webp)

When a row is short of room, `.LayoutPriority(1f)` on one child makes the stack serve it first, so the name you'd rather not wrap gets its line and the rest wrap round it.

`.Hidden()` keeps a view's room, so nothing moves when it comes back.
To take the room away too, leave the view out with `null`, which a stack skips.

### Grids

A `Grid` of `GridRow`s lines its columns up, as a settings screen does with its labels.
Each column is as wide as its widest cell.
A column with a cell that stretches, such as a `Slider`, takes the room left over.
A child that isn't a row, such as a `Divider`, spans every column.

```csharp
new Grid(ColumnGap: 16f, RowGap: 12f)
{
    new GridRow { new Text("Music"), new Slider(music, setMusic), new Text($"{music:P0}") },
    new Divider(),
    new GridRow { new Text("Voice chat"), new Slider(voice, setVoice), new Text($"{voice:P0}") },
}
```

Give `Columns` and no rows for equal columns, filled left to right and then down, as an inventory is.
A `null` child leaves its cell empty.

### Flows and views that fit

A `FlowStack` puts its children in a row and starts a new line when the next one doesn't fit, for tags, chips and keywords.
Its `Alignment` sets where each line sits.

A `ViewThatFits` shows the first of its children that fits the room it's offered, so a label can shorten to a word and then to an icon as its room shrinks.
`new ViewThatFits(Axis.Horizontal)` only checks the width.

### A layout of your own

When no stack, grid or flow puts things where you want them, write the container yourself with a `LayoutView`.
It's the step the stacks stand on: `ZStack` is one.
Say how big the whole is in `Measure` and where each child goes in `Place`, and children are added with collection syntax as in any stack:

```csharp
/// A row of cards that rise towards the middle, as cards held in a hand do.
sealed record Hand(float Spacing = 8f, float Rise = 28f) : LayoutView
{
    protected override UiSize Measure(LayoutChildren children, Proposal proposal)
    {
        float width = 0f;
        float height = 0f;
        for (int i = 0; i < children.Count; i++)
        {
            var size = children.Measure(i, new Proposal(null, null));
            width += size.Width + (i > 0 ? Spacing : 0f);
            height = Math.Max(height, size.Height);
        }

        return new UiSize(width, height + Rise);
    }

    protected override void Place(LayoutChildren children, UiRect frame)
    {
        float x = frame.X;
        for (int i = 0; i < children.Count; i++)
        {
            var size = children.Measure(i, new Proposal(null, null));
            float lift = Rise * MathF.Sin(MathF.PI * (i + 0.5f) / children.Count);
            children.Place(i, new UiRect(x, frame.Y + Rise - lift, size.Width, size.Height));
            x += size.Width + Spacing;
        }
    }
}

new Hand { Card("Strike"), Card("Guard"), Card("Fireball") }
```

A `Proposal` is the room on offer: a width and a height, where null asks a child how big it would like to be and `UiExtensions.Infinity` how far it can stretch.
`children.Measure(i, proposal)` asks a child, and asking twice with the same offer costs nothing.
`children.Place(i, frame)` puts it in a `UiRect`, in the same units as the frame `Place` was given, and `frame.Align(size, alignment)` works out a rectangle of that size inside another.
Empty spots, the nulls a container was given, aren't among the children.

`Measure` can run several times in a frame, so it should only measure.
An index past the last child throws an `ArgumentOutOfRangeException` that says how many there are.

- A layout can't draw anything itself or change what its children look like; wrap it in a modifier or give it a background for that.
- It can't keep state between frames. Work the layout out from the children and the frame each time.

The storybook's Flows page has the hand of cards.

### Lazy lists

A `LazyVStack` in a `ScrollView` makes only the rows near the screen, so a leaderboard of 10,000 players costs what a short one does:

```csharp
new ScrollView
{
    new LazyVStack<Player>(players, player => new PlayerRow(player), RowHeight: 36f, Spacing: 2f),
}.Frame(height: 300f)
```

Every row is `RowHeight` tall, so the stack knows its length without making them.
Items name their rows, so they should differ from each other.
Hand it a new list when the items change, since a list changed in place looks the same as the last.
Outside a scroll view it makes every row.

### Lists and tables

A `ListView` picks one row with `OnSelect`.
Give it `OnSelectItems` instead and it picks several, with a box at the start of each row.
A click turns a row on or off, and Shift with a click picks every row from the last one clicked.
Enter, Space or the gamepad's South button picks the row that has focus.
The game keeps the picked rows and passes them back as `SelectedItems`:

```csharp
new ListView<Hero>(heroes, hero => new Text(hero.Name))
{
    SelectedItems = party,
    OnSelectItems = picked => party = picked,
}
```

A `Table` shows its items in rows, under titles that stay put while the rows scroll, such as a server browser or a unit roster.
Each `TableColumn` has a title and the cell it shows for an item.
Give it `SortBy` and a click on its title sorts the table by it, and another click turns the order round.
A column with a `Width` keeps it, and the columns without one share the room left.
Set `Alignment` to `Trailing` for numbers, so they line up at the end of the column.

![A server browser in the storybook: a search field over a table sorted by ping](media/ui-tables.webp)

```csharp
TableColumn<Server>[] columns =
[
    new("Server", server => new Text(server.Name)) { SortBy = server => server.Name },
    new("Ping", server => new Text($"{server.Ping} ms"))
    {
        SortBy = server => server.Ping,
        Width = 70f,
        Alignment = HorizontalAlignment.Trailing,
    },
];

var shown = servers.Where(server => server.Name.Contains(search, StringComparison.OrdinalIgnoreCase)).ToArray();

new VStack
{
    new SearchField(search, text => search = text),
    new Table<Server>(shown, columns)
    {
        Sort = new TableSort("Ping"),
        Selected = joining,
        OnSelect = server => joining = server,
    }.Frame(height: 300f),
}
```

`Sort` is where the table starts, and it keeps the sort the player clicks.
Give it `OnSort` too when the game keeps the sort, such as to save it: then the table shows `Sort` and calls `OnSort` with a click.
A table picks rows as a `ListView` does, with `OnSelect` or `OnSelectItems`.
With `OnSelectItems` the box over the boxes picks every row shown, or lets them all go.
Picked rows the table doesn't show, such as ones a search hides, stay picked.

Like a lazy list, a table only makes the rows near the screen, and every row is `RowHeight` tall.
It fills the room it's offered, so give it a height.
It sorts again only when the items, the sort or an item's sort key change, so filtering into a new array each frame, or a unit losing health, costs a look down the list and not a sort.
Titles name the columns for sorting, so give each column its own.

### Pan and zoom

Wrap a diagram, map or tree in `PanZoom` and give it a frame.
The middle mouse button pans and the wheel zooms round the pointer.
Keep the `PanZoomState` to read or set the pan and zoom from game code.
`LimitPan(minimum, maximum)` keeps the pan within limits per axis, at once and live while dragging, so no out-of-range pan is ever drawn.
`OnMiddleClick` runs on the next tick for a middle press and release that didn't move far enough to pan.
`OnWheel` takes the wheel instead: it runs on the next tick with the notches (positive up), and the zoom stays as it was, so the game can zoom its own way.

```csharp
new PanZoom(graph.Frame(1200f, 800f), state).Frame(500f, 300f)
```

## Containers

Containers hold other views and give them a shape a game screen often needs.
You fill each one with collection syntax, as you would a stack, and `null` leaves a spot empty.

![A card, a form with a disclosure group, a tab view and a navigation stack in the storybook](media/ui-containers.webp)

A `Card` is a raised panel on the theme's surface colour, for a quest, a character's stats or a shop item.
Its views stack down the leading edge, `Spacing` apart, `Inset` from its edge.
A `LabeledContent` puts a label at the start of a row and a value or a control at the end, and text given as the value is muted:

```csharp
new Card
{
    new Text("Arin, the ranger").TextStyle(TextStyle.Headline),
    new LabeledContent("Health", $"{health} / {maxHealth}"),
    new LabeledContent("Difficulty", new Badge("Hard", BadgeStyle.Destructive)),
}
```

### Forms

A `Form` is a settings screen made of `Section`s, one under the other, filling the width it's offered.
A section draws its rows on a rounded panel with a line between each, under an optional header and over an optional note.
Put the form in a `ScrollView` when it may be taller than the screen.

```csharp
new Form
{
    new Section("Display")
    {
        new Toggle("Fullscreen", fullscreen, setFullscreen),
        new LabeledContent("Resolution", "2560 × 1440"),
    },
    new Section("Audio", "Music fades out in menus.")
    {
        new LabeledContent("Music", new Slider(music, setMusic).Frame(width: 180f)),
        new DisclosureGroup("Advanced") { new Toggle("Mono", mono, setMono) },
    },
}
```

A `DisclosureGroup` is a heading with a chevron that shows or hides the views under it.
Left alone it keeps track of whether it's open, starting closed.
Give it `IsExpanded` and `OnChange` to keep that in the game instead.
Tests find its heading as `UiRole.Disclosure`, `Checked` while it's open.

### Tab views

A `TabView` shows one of its `Tab`s under a bar of tabs.
Left alone it keeps track of the picked tab, or give it `Selection` and `OnChange` to keep it in the game.
The gamepad's bumpers switch tabs from anywhere on the screen, without the game seeing the press.
Tests find each tab as `UiRole.Tab`, `Checked` when it's shown.

```csharp
new TabView
{
    new Tab("Video", videoSettings) { Icon = IconName.Info },
    new Tab("Audio", audioSettings),
}
```

### Navigation stacks

A `NavigationStack<T>` shows the page on top of a `NavigationPath<T>`, or its root when the path is empty, under a bar with the page's title and a back button.
Escape and the gamepad's East button go back too, and at the root they're left to the game.
Keep the path in a field or a state so it lives across frames:

```csharp
private readonly NavigationPath<SettingsPage> _path = new();

new NavigationStack<SettingsPage>(_path, "Settings", mainMenu, page => page switch
{
    SettingsPage.Graphics => graphicsPage,
    _ => audioPage,
})
```

`Push` opens a page, `Back` goes back one and says whether there was one, and `BackToRoot` empties the path.
A page's title is its `ToString`, or what `TitleOf` gives.
Tests find the stack as `UiRole.Navigation`, with the title as its `Label` and the depth as its `Value`.
A new page slides in over a quarter of a second, so a test should tick past that before checking the page underneath is gone.

### Text that doesn't fit

A stack offers each piece of text the width it would like when there's room.
When there isn't, text wraps at its spaces and gets taller, so a short label such as "Thatch 8" can end up split from its number.
Wrapping is the default because paragraphs need it.
For labels, choose what happens instead:

| Write | What happens when it doesn't fit |
| --- | --- |
| nothing | Wraps onto more lines, and grows taller than it was offered |
| `.LineLimit(1)` | Stays on one line inside its frame, cut with "…" at the end |
| `.LineLimit(n)` | Wraps onto at most `n` lines, the last cut with "…" |
| `.FixedSize()` | Stays whole on one line and spills past its frame, overlapping its neighbours |

`.LineLimit` reaches every text inside it, so one on a row covers all its labels:

```csharp
new HStack { new Text("Wood 16"), new Text("Stone 6"), new Text("Thatch 8") }.LineLimit(1)
```

`run.ShownText` reports cut text as it shows, such as `"Thatc…"`, so a test sees the cut too.

## State

Most interfaces only show game state.
For anything the interface owns itself, such as which tab is selected, use `UseState`.
Super keeps the value for as long as that view stays in the tree:

```csharp
record Tabs : UiView
{
    protected override UiView Build()
    {
        var selected = UseState(0);
        return new HStack(Spacing: 8f)
        {
            new Button("Items", () => selected.Value = 0),
            new Button("Recipes", () => selected.Value = 1),
            new Text($"Tab {selected.Value}"),
        };
    }
}
```

Reading `Value` during `Body` signs that component up for changes, and setting it reruns only the components that read it.
Call `UseState` the same number of times and in the same order on each run, as with React's hooks.
Hand a `State<T>` to a child to let the child use it too.

The rule is the same as for views: if gameplay cares, it's game state, and it belongs in your own classes, not in `UseState`.

## Animation

The built-in controls move on their own.
A switch's knob slides across, menus drop from their buttons, sheets rise, and dialogs fade in.
The value a control reports changes at once, so a test or a game reading it never waits for the motion.

`UseAnimation` eases a number of your own towards a target.
Give it the target every frame, and it returns where the number is on its way there.
Change the target and it sets off from where it is, so a change halfway turns round smoothly:

```csharp
record HealthBar(float Health) : UiView
{
    protected override UiView Build()
    {
        float shown = UseAnimation(Health / 100f, 0.4f);
        return new ZStack(Alignment.Leading)
        {
            new Capsule().Fill(Color.Hex("#EF4444", 0.2f)),
            new Capsule().Fill(Color.Hex("#EF4444")).Frame(width: 320f * shown),
        }.Frame(320f, 10f);
    }
}
```

It takes the seconds, 0.2 by default, an `Easing`, `Easing.Out` by default, and `from:` for where it starts the first time the view shows.
`UseTime()` is the interface's time in seconds, for something that never stops, like a spinner.
A view that reads it is rebuilt every frame, even under `.Hidden()`, so leave a spinner out of the tree when nothing is loading.

`.Transition(...)` eases a view in when it appears: `Entrance.Fade`, `Rise` or `Drop`, over the seconds you pass.
It takes its full room from the first frame, so nothing around it jumps.
To play it again, give the view a new `.Id(...)`.

```csharp
new Text("Quest complete").Transition(Entrance.Rise, 0.4f)
```

`.Animations(false)` turns motion off for everything inside, for players who want less of it.
Controls jump straight to where they're going, `UseAnimation` returns its target, and `UseTime()` stays at zero.
Read `Environment.Animates` in a view of your own to do the same.

In a headless run, the interface's clock moves on with each tick.
Tick past the motion to see where things end up, and `run.Animating` says whether anything is still moving:

```csharp
run.Input.Click("music");
run.Ticks(1);
Assert.True(run.Element("music").Checked);   // at once
Assert.True(run.Animating);                  // the knob is on its way
run.Ticks(10);
Assert.False(run.Animating);
```

### Game feel

Game menus move more than an app's do, so the controls add a little motion of their own.
Every button shrinks a little while it's held and springs back when it's let go.
A `Gauge` that drops leaves what it lost behind as a pale piece that drains away after it, so a big hit reads as big.
A navigation stack slides a pushed page in from the side, and going back slides the other way.
Each one has a switch on the theme's `Motion`:

```csharp
var calm = Theme.Dark with { Motion = Theme.Dark.Motion with { PressScale = 0.98f, SlidesPages = false } };
```

`PressScale` is how big a held button is drawn, where 1 doesn't squash it.
`TrailsLoss` and `SlidesPages` turn the trail and the slide on and off.
`ThemeMotion.None` turns all three off, and `.Animations(false)` turns them off along with everything else.

`.Scale(factor)` draws a view bigger or smaller round its middle.
Unlike `.Offset`, it only changes where the view is drawn: the layout and the mouse still see it at its full size.
Text inside is drawn at the scaled size, so it stays sharp.
`Easing.Spring` goes a little past its end and settles, which suits something popping into place:

```csharp
record PopIn(UiView Content) : UiView
{
    public override UiView Body => Content.Scale(UseAnimation(1f, 0.5f, Easing.Spring, from: 0f));
}
```

`CountingText(value)` is a number that counts to a new value over `Seconds`, 0.6 by default, instead of jumping there, for a score, gold or experience.
Its digits are all the same width, so it doesn't shake as it counts.
`Format` says how it reads:

```csharp
new CountingText(gold) { Format = n => $"{n:0} gold" }.FontSize(22f)
```

`Presence(shown, content)` lets a view leave as well as arrive.
It eases `content` in the way its `Entrance` says while `shown` is true, and when `shown` turns false it plays that backwards before the view goes.
While it leaves, the mouse goes through it.
Keep the `Presence` in the tree all the time and change `shown`; leaving it out removes the view at once.

```csharp
new Presence(paused, pauseMenu) { Entrance = Entrance.Rise, Seconds = 0.3f }
```

![Presses, springs, counting gold, a gauge's trail, a leaving quest card and a sliding navigation stack in the Storybook's Game feel story](media/ui-motion.webp)

## Over the world

`.AtWorld(point)` places a view over a point in the world, such as a health bar over a head or a name plate over a door.
It follows the point as the camera and the point move.
The anchor is the part of the view that sits on the point; the default, `Alignment.Bottom`, puts the view above it.

```csharp
public UiView? Ui => new ZStack
{
    new HealthBar(enemy.Health).AtWorld(enemy.Head),
    new Text("Blacksmith").AtWorld(door, Alignment.Center, OffScreen.Edge),
    new Hud(player.Gold),
};
```

A view over the world takes no room where it's laid out.
Put it in a full-screen layer such as the `ZStack` above, not in a scroll view or under an `.Offset`.
With `OffScreen.Hide`, the default, it goes off the edge with its point, and it's left out when the point is behind the camera.
`OffScreen.Edge` keeps it on screen at the edge nearest its point, with a short arc pointing the way, which suits a quest marker.

`FloatingText` pops in, rises and fades, for damage numbers, pickups and points.
It runs once when it appears, so each one needs its own id.
`FloatingTexts` keeps them for you: add one where something is hit, age them each update, and show its `View` in a full-screen layer.

```csharp
private readonly FloatingTexts _numbers = new() { Seconds = 1f };

public void Update(GameTime time) => _numbers.Update(time.DeltaSeconds);

public void Hit(Vector3 where, int damage) => _numbers.Add($"{damage}", where, Color.Hex("#F2C14E"));
```

`Compass` is a strip that shows which way the player faces, with the points of the compass and `CompassMark`s for what's around.
Headings and bearings are in radians clockwise from north, which is -Z, so east is +X.
`Compass.HeadingOf(camera)` and `Compass.BearingTo(from, to)` work them out.

```csharp
new Compass(Compass.HeadingOf(camera))
{
    Marks = [new CompassMark(Compass.BearingTo(player, quest), Color.Hex("#F2C14E"), "Quest")],
}
```

`MinimapFrame` is a round frame for a map the game draws.
It clips the map to a circle and adds a ring, north at the top, and the player in the middle facing `Heading`.
`MinimapMark`s go from -1 to 1 across and down, and a mark past the rim waits on it.
Pan the map with `.Offset` to follow the player.
The Storybook's Compass and map story shows all three.

![Outpost before and after health bars over the enemies that have been hit, placed with AtWorld](media/ui-world-health-bars.webp)

## Telling a story

A few views carry the story between the playing: someone talking, a title as a level starts, an achievement, the words being said, and a pause that sets the game aside.

### Dialogue

A `DialogueBox` shows who's speaking, an optional portrait, and the line, which types itself out at `CharactersPerSecond`, 45 by default.
The first press of Enter, Space, the gamepad's South button or a click shows the rest of the line at once, and the next press runs `OnNext`, where you move to the next line:

```csharp
new DialogueBox("Mira", lines[at])
{
    Portrait = new Image(mira),
    OnNext = () => at++,
    OnSkip = () => at = lines.Length,
}
```

Give it `Choices` and they show under the line once it's out, so the player picks with the arrows or the d-pad and Enter, or a click.
Each `DialogueChoice` runs its own action.
`OnSkip` puts a hold button over the box that skips the whole conversation, so a press meant for the line doesn't skip by accident.

![A dialogue box with a portrait, the speaker, the line and a hold to skip button](media/ui-dialogue.webp)

### Title cards and achievements

A `TitleCard` is a big title in the middle of the screen, such as a level's name or "Victory", with an optional `Subtitle`.
It rises and fades in, and with `Seconds` set it fades away again after that long; without it, it stays.

An `Achievement` says the player earned something: "Achievement unlocked", or your own `Caption`, over its title and `Description`, with an icon or a `Picture` in a round badge.
It drops in from above and lifts away after `Seconds`, 5 by default.

Take either off the interface once it's gone, and give it a new `.Id` to play it again.

![A title card for The Old Mill, Chapter 2, and an achievement for fixing the mill wheel](media/ui-title-cards.webp)

### Subtitles

`Subtitles` shows a `SubtitleLine` centred at the bottom of the screen, on a dark backing so it reads over anything, with the speaker's name before it in their colour.
Null shows nothing.
A `SubtitleTrack` holds a scene's lines and finds the one being said at a time, so start a clock with the speech and pass it `track.At(seconds)`:

```csharp
var track = new SubtitleTrack(
[
    new SubtitleLine("Did you hear that?", 0.5f, 2.5f) { Speaker = "Mira" },
    new SubtitleLine("[water rushing]", 2.8f, 4.2f),
]);

new Subtitles(track.At(seconds)) { Size = 24f }
```

Give players a setting for `Size`, 22 by default, and `Backing`, 0.6, since subtitles that are too small or too faint are no use to the players who need them.

![Oswin's line as a subtitle at the bottom of a dusky screen](media/ui-subtitles.webp)

### A pause backdrop

A `Backdrop` goes first in a `ZStack` under a pause menu or a conversation.
It dims the game by `Dim`, 0.45, and blurs it by `Blur`, 0.8, fading both in over `Seconds`.
The blur is applied to the game's picture only, so the interface over it stays sharp.
A `Blur` of 0 leaves the game sharp, and the `Picture.ScreenEffects` [graphics switch](rendering.md#graphics-settings) turns the blur off.
The [Forest](../examples/Forest) example pauses with P behind one:

```csharp
new ZStack
{
    new Backdrop(),
    new TitleCard("Paused") { Subtitle = "P to carry on" },
}
```

![Forest playing, sharp, and paused behind a backdrop, dimmed and blurred under the title](media/ui-pause-backdrop.webp)

### Press any button

A title screen waits for any key, mouse button or gamepad button.
`.OnAnyPress(...)` calls its action on the tick after one goes down, wherever the mouse is:

```csharp
var started = UseState(false);
return started.Value
    ? new MainMenu()
    : new Text("Press any button").OnAnyPress(() => started.Value = true);
```

The press goes nowhere else, so the menu that takes its place doesn't pick its first choice with the same Enter.
While it shows, the interface and the game get no keys or buttons at all.
The storybook's `title-screen` and `loading-screen` showcases use it.

## Sounds

The interface is silent until the game turns its sounds on, say in its constructor:

```csharp
audio.PlaysInterfaceSounds = true;
```

The controls then make small sounds, as game menus do: a tick when the pointer comes onto a button or focus moves, a click when something is pressed, a softer one going back, a step as a slider or picker changes, and a low buzz for a press on something disabled.
The stock sounds are made in code, so a game has them before it has any audio files.

They come from the theme's `Sounds`, one for each of `Hover`, `Focus`, `Press`, `Back`, `Open`, `Denied`, `Step` and `Confirm`.
`UiSounds.None` is silent.
Give a sound of your own with `UiSound.File`, and set one to null to keep it quiet:

```csharp
var theme = Theme.Dark with
{
    Sounds = UiSounds.Default with
    {
        Press = UiSound.File("sounds/click.wav") with { Volume = 0.6f },
        Hover = null,
    },
};
```

They play on the `Interface` channel, so `Audio.Volume(Channel.Interface, 0.5f)` sets how loud all of them are, and a settings screen can offer that as its own slider.
Each sound's pitch varies a little each time, by `PitchVariation`, so one heard over and over doesn't tire.
In a headless run they show in `run.Sounds` with names such as `interface/press`.

## The mouse

Clicks, drops and list picks run just before `Update`, on the tick they happened, so they can change game state and replay with a seed.
Hover, press and scrolling follow the mouse every frame, however slowly the game ticks.
Only the button nearest the mouse looks hovered, so a `Pressable` round other buttons isn't hovered while the mouse is on one of them.
To show something while the mouse is anywhere over a view, such as a panel's controls, use `Hoverable`: it stays hovered over the buttons inside it, and they look hovered too.

```csharp
new Button("Craft", () => bag.Craft(recipe), Disabled: !bag.Has(recipe));

new Pressable(look => Slot(stack).Background(look.Hovered ? hover : fill))
    .Draggable(slotNumber, new Image(icon).Frame(56f, 56f))
    .DropTarget<int>(from => bag.Move(from, slotNumber));
```

`.Draggable(payload)` drags with the left button.
To let other buttons drag, or carry something different for each, hand it a function instead.
It's told how the drag began (`DragStart`: the button, and whether Shift, Control or Alt was held) and returns what to carry, or null when that press shouldn't drag.
On a Mac, Cmd counts as Control.
It runs at the press, so it only chooses; the drop is where the game changes:

```csharp
new Pressable(look => Cell(stack))
    .Draggable(start => start.Button switch
    {
        MouseButton.Middle => new Carry(cell, stack.Count / 2),
        MouseButton.Left => new Carry(cell, start.Shift ? 1 : stack.Count),
        _ => null,
    }, carry => Icon(carry))
    .DropTarget<Carry>(carry => bag.Move(carry, cell));
```

With `cancelOnInput: true`, another mouse button, a key or the wheel cancels the drag once it's moving, so releasing the button later drops nothing. Escape cancels it too, and the game doesn't see that press.

In a tick, the order is: clicks, then `Update`, then the next `Draw`.
So `Update` already sees what a click changed, and the press the button took never reaches `Input`, so `Pressed(MouseButton.Left)` stays false.
When a button and a key do the same thing, have both call one method, rather than comparing state against last tick in `Update` to find out what a click did:

```csharp
new Button("Harvest", () => tools.TakeOut(harvest));      // the button

if (actions.Pressed(Control.Harvest))                     // the key, in Update
{
    tools.TakeOut(harvest);
}
```

A press that moves off a button and lets go there doesn't click.
While the mouse is over the interface, `input.Mouse.OverUi` is true, so a game can leave those clicks alone.
To have a panel let clicks through to the game, as a stats readout should, use `.IgnoresPointer()`.

A `ListView` compares its list by reference, so hand it a new one when the items change.

[The crafting bench](../examples/Crafting/CraftingGame.cs) uses all of this.

## Touch

On a touch screen, the interface works with a finger as it does with the mouse, with nothing to change:

| Finger | What it does |
| --- | --- |
| A tap | Clicks what's under it. A text field it lands on takes focus |
| A drag on a `ScrollView` | Moves it with the finger, and a quick one flings it on until it slows |
| A drag on a slider | Follows the finger |
| Holding still for half a second | Runs `.OnLongPress(...)`, or opens a `.ContextMenu(...)` where the finger is, or runs `.OnRightClick(...)` |

A drag goes to the nearest scroll view that runs the way the finger mostly moved, so a strip that scrolls sideways inside a list that scrolls down takes sideways drags and leaves the rest to the list.
A drag never taps.
A finger never hovers, so tooltips stay with the mouse.

`.OnLongPress(...)` is for what a right click does with the mouse, such as pinning a quest or showing more about an item.
It runs on the tick the half second is up, while the finger is still down:

```csharp
new QuestRow(quest)
    .OnClick(() => journal.Pick(quest))
    .OnLongPress(() => journal.Pin(quest));
```

The interface takes the first finger that lands on it.
Fingers that land elsewhere, and a second finger while the first holds a control, go to the game in `input.Touches`.
Each one has an `Id` that stays the same until it lifts, where it is, how far it moved this tick, and whether it came down or lifted since the last tick.
A finger that lifted is in the list once more, marked `Released`:

```csharp
foreach (var touch in input.Touches)
{
    if (touch.Pressed)
    {
        aim.Start(touch.Id, touch.Position);
    }
    else if (touch.Released)
    {
        aim.Fire(touch.Id);
    }
    else
    {
        aim.Move(touch.Id, touch.Delta);
    }
}
```

![Quests flung down the list, one picked with a tap and one pinned with a long press](media/ui-touch.webp)

Touch screens are read on Windows.
Scripts and tests can touch on any system, with `TouchDown`, `TouchMove`, `TouchUp`, `Tap` and `Swipe`, as [Testing](testing.md) shows.

## Scale

Sizes in an interface are pixels, until you scale it.
At a scale of 2, one unit covers two pixels, so text, padding, borders and corners are all twice as big.
That's what an interface made for a desktop window needs to be readable in a video watched on a phone:

```
dotnet run -c Release --project MyColony -- --size 1080x1920 --ui-scale 2.5 --record clip.mp4 --seconds 15
```

`--ui-scale` overrides `GameOptions.UiScale`, which is 1 unless the game sets it.
The interface lays itself out in the screen's size divided by the scale, so a 1080 pixel wide screen at 2.5 is 432 units wide.
Text is drawn at its real size in pixels, not stretched, so it stays sharp.
`FrameOf`, `ShownText` and everything else the interface reports are in units, and the mouse is turned into units for you.
`InputScript.MoveMouse(position)` and `input.Mouse.Position` stay in pixels.
A headless test sets the scale with `run.UiScale`.

To change the scale while the game runs, ask for `GameDisplay` in your constructor and set its `UiScale`.
The interface lays itself out again for the next frame, and the mouse follows.
An options screen can offer an interface size this way.
A game with a pixel font can keep each unit a whole number of pixels as the window is resized, since `input.ScreenSize` stays in pixels:

```csharp
display.UiScale = MathF.Max(1f, MathF.Round(input.ScreenSize.Y / 1080f)) / display.PixelsPerPoint;
```

A scale set in the constructor is the one the game starts with, in place of `GameOptions.UiScale`.
`--ui-scale` still overrides both at the start.
The starting scale is applied once the game is made, so read `UiScale` from the first tick on: in the constructor and in `Load` it is still 1.

On a Mac's Retina screen the scale is doubled for you, so the interface looks the same size as on any other screen.
`display.PixelsPerPoint` is that 2, and 1 elsewhere.

## How it stays cheap

This is a virtual tree, like React's and SwiftUI's.
The records are cheap descriptions that live for moments.
Behind them sits a tree of long-lived nodes, which hold state and layout.
Each frame, Super compares the new description with those nodes:

- A record that equals the last one is skipped, with everything inside it.
- If nothing changed, there's no layout and no drawing work.
- Super's own work on a frame, comparing, laying out and drawing, makes no garbage once the interface has been shown. What's left is the records your code builds.
- A view keeps its state while it stays in the same place with the same type. A different type in that place starts fresh.
- `show ? view : null` keeps its slot when it's null, so what follows doesn't move.
- In a list that changes, use `.Id(item.Id)`, like a `key` in React, so rows keep their state as they move.
- A view that reads the game through [`Use`](#reading-game-state) only runs when what it reads changes. For something always on screen in a tight budget, return the same view from `Ui` and read through selectors, and a frame where nothing changed builds no records at all.
- A lambda that captures a variable is a new object each run, so a record holding one never equals the last, and that view is measured again every frame. That's fine for a screen of a few hundred views. Under a view that reads through selectors it stops mattering, since the lambda is only made when that view runs.

## Fonts

The default font is [Inter](https://rsms.me/inter/), built into `Super.dll`, so text works with no files around.
A game's own font is cooked from a `.ttf` or `.otf` file and named through [`content.Fonts`](content.md#fonts), and `.Font(font)` puts it on text here and everywhere inside, as `.Bold()` does:

```csharp
GameFont heading = content.Fonts.Font("fonts/pirata-one.ttf");
GameFont body = content.Fonts.Font("fonts/figtree.ttf", bold: "fonts/figtree-bold.ttf");

new VStack(
    new Text("The Drowned Bell").Font(heading).FontSize(28f),
    new Text("+3 Armor").Bold(),
    new Text("Found on the third floor")
).Font(body);
```

The built-in Inter has Regular, Medium, SemiBold and Bold weights, and an italic.
A font of your own has a regular and a bold file: `.Bold()`, `SemiBold` and the text styles that use them draw in the bold file, and `Medium` in the regular one.
A font named without a bold file draws bold text in the regular weight.
Italic is only built in.

For a pixel font, load it with `content.Fonts.PixelFont(path, nativeSize)`, giving the height it was drawn at.
It stays crisp because its size snaps to a whole multiple of that height, so a 16-pixel font asked for at 24 pixels is drawn at 32.

Every font and size shares one sheet of characters.
It starts at 1024 by 1024 pixels and doubles when it's full, up to 4096 by 4096, and characters that don't fit then aren't drawn.
A sheet of 4096 takes 64 MB, and each new character sends the whole sheet to the GPU again, so keep to a few fonts and sizes, above all for very large text.

## Showing how the game runs

Every game has a stats panel built in.
Press F3 in the window to show or hide it (a game can [pick another key or none](#the-stats-key)), or start with it on with `--stats` from [the command line](command-line.md), which works with `--screenshot` and `--record` too.
It sits in the top right corner over the game's interface and never takes the mouse.

![The Courtyard without the panel and with it](media/render-stats.webp)

From the top, the panel shows:

- The frame rate and how long a frame takes.
- CPU: how long a frame kept the game's thread busy, not counting time spent waiting for the GPU and the display.
- Waiting: how long a frame's thread waited for the GPU and the display, which the frame time includes.
- GPU: how long a frame kept the GPU busy, with the five slowest passes under it, when the GPU can time them.
- Draw calls: the models drawn in the newest frame, over every pass, shadows included.
- Triangles: what the camera drew, and under it what the shadows drew.
- Shadow tiles: the point and spot light shadows drawn this frame and those kept from earlier ones, when the scene has any.
- GPU memory: what the renderer uses of what it has taken from the device.
  Under it, where the GPU can tell, what the game holds in the GPU's memory, what the system lets it hold, and how much the GPU has.
  It says "crowded" when other programs hold so much that the game's budget is under three quarters of the GPU's memory: the game's memory may then be in system memory, and the GPU times are slower than they should be.
- Heap: the size of the garbage collected heap and the bytes allocated a frame on the game's thread.
- Collections: garbage collections since the game started.
- The frame's size, and the GPU's name.
- Backend: the GPU backend the game draws with, `Vulkan`, `Direct3D 12` or `WebGPU`.

The times are averages over half a second, and the counts are the newest frame's.
The renderer is only timed while the panel is shown, because timing it costs a little.

### The stats key

The key is `GameStats.ToggleKey`, F3 unless the game picks another.
The game never sees that key.
Set it to null to turn the key off, as a shipped game might; `Shown` and `--stats` still work then.
A game can also show the panel from a menu of its own by setting `Shown`:

```csharp
class DebugMenu
{
    private readonly GameStats _stats;

    public DebugMenu(GameStats stats)
    {
        _stats = stats;
        _stats.ToggleKey = Key.F10;
    }

    public void ShowStats(bool on) => _stats.Shown = on;

    public void LockForRelease() => _stats.ToggleKey = null;
}
```

### Your own panel

To draw your own panel instead, ask for `GameStats` in your constructor and read `Latest`, which updates twice a second.
Read it with `Use(() => stats.Latest)` and the panel only runs when the numbers change.
It holds the frame rate, frame time, bytes allocated per frame, heap size and garbage collections, and in `Render` the renderer's figures above, while `Shown` is on.
Reef's panel is in [StatsPanel.cs](../examples/Reef/StatsPanel.cs).

These numbers come from the real clock, so only show them.
If they reach `Update`, a seed stops repeating.

### Keys for a demo

A demo or a test scene often has a few keys that switch things, and a panel that says which.
`DemoKeys` is both: add the keys once, pass it the input each tick, and show its panel.

```csharp
public sealed class MyGame(Input input, Graphics graphics, DebugDraw debug) : IGame
{
    private readonly DemoKeys _keys = new();
    private float _speed = 1f;

    public void Setup()
    {
        _keys
            .Toggle(Key.V, "Volumetric fog", () => graphics.Atmosphere.VolumetricFog, on => graphics.Atmosphere.VolumetricFog = on)
            .Toggle(Key.F4, "Paths", () => debug.Shows("ai"), _ => debug.Toggle("ai"))
            .Cycle(Key.S, "Speed", [1f, 2f, 4f], () => _speed, speed => _speed = speed);
    }

    public void Update(GameTime time) => _keys.Update(input);

    public UiView? Ui => _keys.Panel;
}
```

The panel sits in the bottom-left corner with a row for each key, in the order you added them.

- `Toggle` switches something on and off, and its row is bold while it's on.
- `Cycle` steps through a list and back to the start, and its row shows the current one after the label. Pass a function last to say how a choice is written.
- `Choice` picks one value, and its row is bold while that is the value. A few of them with the same `get` and `set` make a choice of one, with a key each.
- `Lighting(graphics)` adds keys 1, 2 and 3 for a scene with a [bake](rendering.md#baked-lighting): live lighting, the bake, and direct light only.

Each takes a function that reads the value and one that sets it, so the keys hold no state of their own and the panel is right whatever else changes the value.
The panel is a view like any other, so put it in a `ZStack` with the rest of your interface.
For a key that isn't a switch, such as one that restarts the level, read `input.Pressed` yourself.
[Hamlet](../examples/Hamlet/HamletGame.cs) uses `Lighting`, `Toggle` and `Cycle`, and [Forest](../examples/Forest/ForestGame.cs) steps its volumes with `Cycle`.

## Not yet

- Touch is read on Windows only, and has only been tried with scripts, not on a real touch screen.
- A finger can't drag and drop.
- There's no pinch or rotate.
- A long press is for fingers only.
- Menus have no submenus.
- A `DemoKeys` panel is always in the bottom-left corner, in its own colours and not the theme's.
- A context menu has no key to open it from the keyboard or the gamepad.
- Toasts have no buttons of their own.
- Only a `Presence` plays an exit: popups and toasts go at once.
- A view on its way out of a `Presence` keeps focus if it had it.
- A stack still puts its spacing beside a `Presence` that's gone.
- Animations ease numbers and come in fixed entrances; there are no keyframes.
- `Easing.Spring` is a fixed curve, not a spring that keeps its speed when its target changes.
- A lazy stack's rows all have one height, and there's no lazy row or lazy grid.
- A table's columns can't be resized or moved by the player.
- A table sorts by one column at a time.
- A list or table that picks several has no Ctrl+A, and Shift with the arrows doesn't pick.
- Escape leaves a search field without clearing it.
- When a lazy list scrolls far in one frame, the new rows show a frame later.
- Going back in a navigation stack forgets the state of the page that was under it.
- A tab view or a navigation stack under `.Hidden()` still takes the bumpers and Escape.
- There's no keyboard key that switches tabs from anywhere, as the bumpers do.
- A key binder keeps listening when focus moves away.
- A player with only a gamepad can't stop a key binder listening without binding a button.
- A radial menu has no inner ring of sub-choices.
- Button prompts know the first gamepad only, and read its family from the name the system gives it.
- Button prompts have no glyphs for a Steam Deck's back buttons or a touchpad.
- A panel drawn from art has no shadow.
- Sections, tab bars, fields and menu buttons have no art of their own yet.
- A 9-slice stretches its edges rather than repeating them.
- A view over the world points the way with an arc, not an arrow of art.
- A view over the world ignores the offsets and scroll views around it, and isn't hidden behind walls.
- The minimap frame doesn't turn the map with the player.
- A dialogue box types a line in one style, with no bold or coloured words inside it and no pauses at full stops.
- The scrim behind a popup dims without blurring; use a `Backdrop` for that.
