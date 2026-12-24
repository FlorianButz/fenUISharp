using FenUISharp.AnimatedVectors;
using FenUISharp.Behavior;
using FenUISharp.Mathematics;
using FenUISharp.Objects.Menus;
using FenUISharp.Objects.Text;
using FenUISharp.Objects.Text.Model;
using SkiaSharp;

namespace FenUISharp.Objects
{
    /// <summary>
    /// Demo section showing off <see cref="FContextMenu"/>
    /// </summary>
    internal static class ContextMenuDemo
    {
        // viewBox is twice the path coordinate space, like all FAVs (see docs/favs)
        private const string StarFav = """
            <fav id="demo-star">
                <symbol fill="#00000000" stroke="#ffffffff" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" viewBox="0 0 48 48">
                    <path d="M12 2.8 L14.75 8.55 L21 9.35 L16.4 13.65 L17.6 19.9 L12 16.85 L6.4 19.9 L7.6 13.65 L3 9.35 L9.25 8.55 Z" />
                </symbol>
                <animations>
                    <animation affected-paths="*" id="in" duration="0.6" easing="snap-spring(1, 0.6)">
                        <keyframe time="0"><scale-x value="0" /><scale-y value="0" /><rotate value="-90" /></keyframe>
                        <keyframe time="1"><scale-x value="1" /><scale-y value="1" /><rotate value="0" /></keyframe>
                    </animation>
                    <animation affected-paths="*" id="action" duration="0.7" easing="snap-spring(1, 0.45)">
                        <keyframe time="0"><rotate value="0" /><scale-x value="1" /><scale-y value="1" /></keyframe>
                        <keyframe time="0.35"><rotate value="72" /><scale-x value="1.25" /><scale-y value="1.25" /></keyframe>
                        <keyframe time="1"><rotate value="0" /><scale-x value="1" /><scale-y value="1" /></keyframe>
                    </animation>
                </animations>
            </fav>
            """;

        private const string TrashFav = """
            <fav id="demo-trash">
                <symbol fill="#00000000" stroke="#ffffffff" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" viewBox="0 0 48 48">
                    <path d="M4 6.5 H20 M9.5 6.5 V4.5 H14.5 V6.5" />
                    <path d="M6 6.5 L7 20.5 H17 L18 6.5 M10 10.5 V16.5 M14 10.5 V16.5" />
                </symbol>
                <animations>
                    <animation affected-paths="0" id="action" duration="0.6" easing="snap-spring(1, 0.5)">
                        <keyframe time="0"><translate-y value="0" /><rotate value="0" /></keyframe>
                        <keyframe time="0.4"><translate-y value="-0.6" /><rotate value="-14" /></keyframe>
                        <keyframe time="1"><translate-y value="0" /><rotate value="0" /></keyframe>
                    </animation>
                </animations>
            </fav>
            """;

        private static FMenuIcon TagDot(SKColor color) => FMenuIcon.FromDrawing((canvas, rect, _) =>
        {
            using var fill = new SKPaint { IsAntialias = true, Color = color };
            using var ring = new SKPaint { IsAntialias = true, IsStroke = true, StrokeWidth = 1f, Color = new SKColor(0, 0, 0, 40) };
            float r = rect.Width * 0.32f;
            canvas.DrawCircle(rect.MidX, rect.MidY, r, fill);
            canvas.DrawCircle(rect.MidX, rect.MidY, r, ring);
        });

        private static bool _showGrid = true;
        private static bool _snapToGrid = false;
        private static string _sort = "Name";

        private static FMenu BuildMenu(Action<string> report)
        {
            var star = FMenuIcon.FromFAV(AnimatedVectorParser.ParseFAV(StarFav));
            var trash = FMenuIcon.FromFAV(AnimatedVectorParser.ParseFAV(TrashFav), openAnimation: null);

            var sortBy = new FMenu();
            foreach (var option in new[] { "Name", "Kind", "Date Modified", "Size" })
                sortBy.Toggle(option, _sort == option, _ => { _sort = option; report($"Sort by {option}"); });

            var longMenu = new FMenu();
            for (int i = 1; i <= 60; i++)
            {
                int n = i;
                if (i % 12 == 1) longMenu.Header($"Group {(i / 12) + 1}");
                longMenu.Item($"Item number {n}", onClick: () => report($"Long menu item {n}"));
            }

            return new FMenu()
                .Header("Document")
                .Item("Open", onClick: () => report("Open"))
                .Submenu("Open With", sub => sub
                    .Item("Preview", onClick: () => report("Open with Preview"))
                    .Item("Text Editor", onClick: () => report("Open with Text Editor"))
                    .Item("Image Viewer", enabled: false)
                    .Separator()
                    .Header("Other")
                    .Item("Choose Application\u2026", onClick: () => report("Choose application")))
                .Separator()
                .Item("Copy", FMenuIcon.FromImage("fenui-builtin-copy"), shortcut: "Ctrl+C", onClick: () => report("Copy"))
                .Item("Paste", FMenuIcon.FromImage("fenui-builtin-paste"), shortcut: "Ctrl+V", onClick: () => report("Paste"))
                .Item("Duplicate", shortcut: "Ctrl+D", onClick: () => report("Duplicate"))
                .Item("Make Alias", enabled: false)
                .Separator()
                .Item("Add to Favorites", star, shortcut: "Ctrl+F", onClick: () => report("Add to favorites"))
                .Toggle("Show Grid", _showGrid, on => { _showGrid = on; report($"Show grid: {on}"); })
                .Toggle("Snap to Grid", _snapToGrid, on => { _snapToGrid = on; report($"Snap to grid: {on}"); })
                .Submenu("Sort By", sortBy)
                .Separator()
                .Submenu("Tags", sub => sub
                    .Item("Red", TagDot(new SKColor(255, 69, 58)), onClick: () => report("Tag red"))
                    .Item("Orange", TagDot(new SKColor(255, 159, 10)), onClick: () => report("Tag orange"))
                    .Item("Yellow", TagDot(new SKColor(255, 214, 10)), onClick: () => report("Tag yellow"))
                    .Item("Green", TagDot(new SKColor(48, 209, 88)), onClick: () => report("Tag green"))
                    .Item("Blue", TagDot(new SKColor(10, 132, 255)), onClick: () => report("Tag blue"))
                    .Item("Purple", TagDot(new SKColor(191, 90, 242)), onClick: () => report("Tag purple"))
                    .Separator()
                    .Item("Tags\u2026", onClick: () => report("Edit tags")))
                .Submenu("Share", sub => sub
                    .Item("Mail", onClick: () => report("Share via mail"))
                    .Item("Messages", onClick: () => report("Share via messages"))
                    .Submenu("More", more => more
                        .Item("Copy Link", onClick: () => report("Copy link"))
                        .Submenu("Even More", deeper => deeper
                            .Item("You found the bottom", onClick: () => report("Deepest item")))))
                .Submenu("Long Menu", longMenu)
                .Separator()
                .Item("Move to Trash", trash, shortcut: "Del", destructive: true, onClick: () => report("Move to trash"));
        }

        public static void AddSection(UIObject parent)
        {
            FText title = new(TextModelFactory.CreateBasic("Context Menus", 20, bold: true), size: () => new Vector2(200, 75));
            title.SetParent(parent);

            FPanel subpanel = new();
            subpanel.Transform.Size.SetStaticState(new(500, 0));
            subpanel.SetParent(parent);

            StackContentComponent sublayout = new(subpanel, StackContentComponent.ContentStackType.Vertical, StackContentComponent.ContentStackBehavior.SizeToFit);
            sublayout.Pad.SetStaticState(20);
            sublayout.Gap.SetStaticState(15);

            // The area to right-click
            FPanel target = new(size: () => new Vector2(440, 120), cornerRadius: 18);
            target.SetParent(subpanel);
            target.InteractiveSurface.EnableMouseActions.SetStaticState(true);

            FText hint = new(TextModelFactory.CreateBasic("Right-click in here", 15, align: new() { HorizontalAlign = Text.Layout.TextAlign.AlignType.Middle, VerticalAlign = Text.Layout.TextAlign.AlignType.Middle }), size: () => new Vector2(400, 40));
            hint.SetParent(target);

            FText status = new(TextModelFactory.CreateBasic("Nothing selected yet", 13, align: new() { HorizontalAlign = Text.Layout.TextAlign.AlignType.Middle, VerticalAlign = Text.Layout.TextAlign.AlignType.Middle }), size: () => new Vector2(400, 30));
            status.Transform.LocalPosition.SetStaticState(new Vector2(0, 30));
            status.SetParent(target);

            void Report(string message) => status.Model = TextModelFactory.CopyBasicNew($"Selected: {message}", status.Model);

            // Opening on mouse down like macOS allows press, drag and release to select an item
            target.InteractiveSurface.OnMouseAction += code =>
            {
                if (code.button != MouseInputButton.Right || code.state != MouseInputState.Down) return;

                FContextMenu.Show(BuildMenu(Report), result =>
                {
                    if (result.WasDismissed) status.Model = TextModelFactory.CopyBasicNew("Menu dismissed", status.Model);
                });
            };

            // Backdrop selection
            FSegmentedControl backdrops = new(new(new()
            {
                [TextModelFactory.CreateBasic("Acrylic")] = _ => FContextMenu.DefaultStyle.Backdrop = FMenuBackdrop.Acrylic,
                [TextModelFactory.CreateBasic("Mica")] = _ => FContextMenu.DefaultStyle.Backdrop = FMenuBackdrop.Mica,
                [TextModelFactory.CreateBasic("Mica Alt")] = _ => FContextMenu.DefaultStyle.Backdrop = FMenuBackdrop.MicaAlt,
                [TextModelFactory.CreateBasic("Solid")] = _ => FContextMenu.DefaultStyle.Backdrop = FMenuBackdrop.Solid,
                [TextModelFactory.CreateBasic("Composition")] = _ => FContextMenu.DefaultStyle.Backdrop = FMenuBackdrop.Composition
            }), (int)FContextMenu.DefaultStyle.Backdrop);
            backdrops.SetParent(subpanel);

            sublayout.FullUpdateLayout();
        }
    }
}
