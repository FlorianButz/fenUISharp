using FenUISharp.Objects.Text.Rendering;
using FenUISharp.Objects.Text;
using System.Text;
using SkiaSharp;

namespace FenUISharp.Objects.Menus
{
    /// <summary>
    /// Resolved colors of a menu session
    /// </summary>
    internal sealed class FMenuPalette
    {
        public bool IsDark { get; init; }
        public SKColor Accent { get; init; }
        public SKColor Text { get; init; }
        public SKColor SecondaryText { get; init; }
        public SKColor DisabledText { get; init; }
        public SKColor HighlightText { get; init; }
        public SKColor HighlightSecondaryText { get; init; }
        public SKColor Destructive { get; init; }
        public SKColor Separator { get; init; }
        public SKColor HeaderText { get; init; }

        /// <summary>
        /// Laid over the backdrop. For Solid this is opaque
        /// </summary>
        public SKColor Fill { get; init; }
        /// <summary>
        /// Replaces the fill if there's no blur
        /// </summary>
        public SKColor SolidFill { get; init; }
        public SKColor BorderInner { get; init; }
        public SKColor BorderOuter { get; init; }
        public SKColor Shadow { get; init; }

        public static FMenuPalette Resolve(FContextMenuStyle style, FMenuBackdrop effectiveBackdrop)
        {
            bool dark = style.Appearance switch
            {
                FMenuAppearance.Dark => true,
                FMenuAppearance.Light => false,
                _ => FMenuNative.SystemUsesDarkTheme()
            };

            var accent = style.AccentColor ?? FMenuNative.GetAccentColor();

            var solidFill = dark ? new SKColor(43, 43, 45) : new SKColor(246, 246, 246);
            var blurFill = dark ? new SKColor(38, 38, 40, 150) : new SKColor(250, 250, 250, 165);

            return new FMenuPalette
            {
                IsDark = dark,
                Accent = accent,
                Text = dark ? new SKColor(255, 255, 255, 230) : new SKColor(0, 0, 0, 222),
                SecondaryText = dark ? new SKColor(255, 255, 255, 125) : new SKColor(0, 0, 0, 120),
                DisabledText = dark ? new SKColor(255, 255, 255, 70) : new SKColor(0, 0, 0, 66),
                HeaderText = dark ? new SKColor(255, 255, 255, 120) : new SKColor(0, 0, 0, 118),
                HighlightText = SKColors.White,
                HighlightSecondaryText = new SKColor(255, 255, 255, 200),
                Destructive = dark ? new SKColor(255, 69, 58) : new SKColor(232, 42, 35),
                Separator = dark ? new SKColor(255, 255, 255, 30) : new SKColor(0, 0, 0, 28),
                Fill = style.BackgroundTint ?? (effectiveBackdrop == FMenuBackdrop.Solid ? solidFill : blurFill),
                SolidFill = solidFill,
                BorderInner = dark ? new SKColor(255, 255, 255, 34) : new SKColor(255, 255, 255, 120),
                BorderOuter = dark ? new SKColor(0, 0, 0, 140) : new SKColor(0, 0, 0, 46),
                Shadow = dark ? new SKColor(0, 0, 0, 120) : new SKColor(0, 0, 0, 60)
            };
        }
    }

    /// <summary>
    /// Text measuring and drawing with per character font fallback (CJK, emoji, symbols...).
    /// Deliberately independent from FText so menus can be measured before any window exists.
    /// </summary>
    internal static class FMenuText
    {
        private record struct Run(string Text, SKTypeface Typeface);

        private static readonly object _cacheLock = new();
        private static readonly Dictionary<(string, int, string), List<Run>> _runCache = new();

        private static List<Run> GetRuns(string text, FContextMenuStyle style, SKFontStyleWeight weight)
        {
            var key = (text, (int)weight, style.Typeface.FamilyName ?? "");

            // Everything under one lock: FTypeface keeps a non thread safe cache and menus measure / draw from several threads
            lock (_cacheLock)
            {
                if (_runCache.TryGetValue(key, out var cached)) return cached;

                var runs = new List<Run>();
                var builder = new StringBuilder();
                SKTypeface? current = null;

                foreach (var rune in text.EnumerateRunes())
                {
                    string s = rune.ToString();
                    SKTypeface tf = style.Typeface.CreateSKTypeface(s[0], weight);

                    if (!tf.ContainsGlyph(rune.Value))
                    {
                        var fallback = SKFontManager.Default.MatchCharacter(null, weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, null, rune.Value);
                        if (fallback != null) tf = fallback;
                    }

                    if (current != null && tf != current)
                    {
                        runs.Add(new Run(builder.ToString(), current));
                        builder.Clear();
                    }

                    current = tf;
                    builder.Append(s);
                }

                if (current != null && builder.Length > 0)
                    runs.Add(new Run(builder.ToString(), current));

                if (_runCache.Count > 512) _runCache.Clear();
                _runCache[key] = runs;
                return runs;
            }
        }

        private static SKFont CreateFont(SKTypeface tf, float size)
            => new(tf, size) { Subpixel = true, Edging = SKFontEdging.Antialias, Hinting = SKFontHinting.Slight };

        // Kerned positions of all glyphs, and the total width
        private static (ushort[] glyphs, SKPoint[] positions, float width) Place(string text, SKFont font)
        {
            var glyphs = font.GetGlyphs(text);
            var positions = font.GetGlyphPositions(glyphs);
            float width = font.MeasureText(glyphs);

            // Not possible with surrogate pairs, those are emojis most of the time anyway
            if (glyphs.Length != text.Length) return (glyphs, positions, width);

            float offset = 0;
            for (int i = 1; i < glyphs.Length; i++)
            {
                offset += FontKerning.Get(font.Typeface, text[i - 1], text[i], font.Size);
                positions[i].X += offset;
            }
            return (glyphs, positions, width + offset);
        }

        public static float Measure(string text, FContextMenuStyle style, float size, SKFontStyleWeight weight = SKFontStyleWeight.Normal)
        {
            if (string.IsNullOrEmpty(text)) return 0;

            float width = 0;
            foreach (var run in GetRuns(text, style, weight))
            {
                using var font = CreateFont(run.Typeface, size);
                width += Place(run.Text, font).width;
            }
            return width;
        }

        /// <summary>
        /// Returns the text shortened with an ellipsis so it fits into maxWidth
        /// </summary>
        public static string Truncate(string text, FContextMenuStyle style, float size, float maxWidth, SKFontStyleWeight weight = SKFontStyleWeight.Normal)
        {
            if (Measure(text, style, size, weight) <= maxWidth) return text;

            const string ellipsis = "\u2026";
            int lo = 0, hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (Measure(text[..mid].TrimEnd() + ellipsis, style, size, weight) <= maxWidth) lo = mid;
                else hi = mid - 1;
            }
            return text[..lo].TrimEnd() + ellipsis;
        }

        /// <summary>
        /// Draws the text vertically centered on centerY
        /// </summary>
        public static void Draw(SKCanvas canvas, string text, float x, float centerY, FContextMenuStyle style, float size, SKColor color, SKFontStyleWeight weight = SKFontStyleWeight.Normal)
        {
            if (string.IsNullOrEmpty(text)) return;

            var runs = GetRuns(text, style, weight);

            // Use the primary font metrics for a stable baseline across runs
            using var primary = CreateFont(runs[0].Typeface, size);
            var metrics = primary.Metrics;
            float baseline = MathF.Round(centerY - (metrics.Ascent + metrics.Descent) / 2f);

            using var paint = new SKPaint { Color = color, IsAntialias = true };
            TextRenderer.ApplyWeight(paint, canvas.TotalMatrix.ScaleX);
            foreach (var run in runs)
            {
                using var font = CreateFont(run.Typeface, size);
                var (glyphs, positions, width) = Place(run.Text, font);

                using var builder = new SKTextBlobBuilder();
                builder.AddPositionedRun(glyphs, font, positions);
                using var blob = builder.Build();
                if (blob != null) canvas.DrawText(blob, x, baseline, paint);
                x += width;
            }
        }
    }

    internal enum FMenuRowKind { Item, Separator, Header }

    /// <summary>
    /// Position and display data of one row (logical pixels, relative to the top of the menu content)
    /// </summary>
    internal sealed class FMenuRowInfo
    {
        public int Index { get; init; }
        public FMenuEntry Entry { get; init; } = null!;
        public FMenuRowKind Kind { get; init; }
        public float Y { get; init; }
        public float Height { get; init; }
        public string DisplayText { get; set; } = "";

        public FMenuItem? Item => Entry as FMenuItem;
        public bool IsSelectable => Kind == FMenuRowKind.Item && Entry.IsSelectable;
    }

    /// <summary>
    /// The measured layout of one menu level (logical pixels)
    /// </summary>
    internal sealed class FMenuLayout
    {
        public List<FMenuRowInfo> Rows { get; } = new();
        public float Width { get; private set; }
        public float ContentHeight { get; private set; }

        public bool HasCheckColumn { get; private set; }
        public bool HasIconColumn { get; private set; }

        /// <summary>
        /// X position (inside the row) where labels start
        /// </summary>
        public float LabelX { get; private set; }

        public const float ChevronWidth = 7f;

        public static FMenuLayout Measure(FMenu menu, FContextMenuStyle style)
        {
            var layout = new FMenuLayout
            {
                HasCheckColumn = menu.HasAnyCheckable,
                HasIconColumn = menu.HasAnyIcon
            };

            layout.LabelX = style.HighlightInset + style.ContentPadding
                + (layout.HasCheckColumn ? style.CheckColumnWidth : 0)
                + (layout.HasIconColumn ? style.IconColumnWidth : 0);

            float widest = 0;
            float y = style.VerticalPadding;

            // Avoid leading / trailing / doubled separators, a common side effect of conditionally built menus
            var entries = new List<FMenuEntry>();
            foreach (var e in menu.Entries)
            {
                if (e is FMenuSeparator && (entries.Count == 0 || entries[^1] is FMenuSeparator)) continue;
                entries.Add(e);
            }
            while (entries.Count > 0 && entries[^1] is FMenuSeparator) entries.RemoveAt(entries.Count - 1);

            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                FMenuRowInfo row;

                switch (entry)
                {
                    case FMenuItem item:
                        {
                            float w = layout.LabelX + FMenuText.Measure(item.Text, style, style.FontSize);
                            if (!string.IsNullOrEmpty(item.Shortcut))
                                w += style.ShortcutGap + FMenuText.Measure(item.Shortcut, style, style.FontSize);
                            if (item.HasSubmenu)
                                w += style.ShortcutGap * 0.6f + ChevronWidth;
                            w += style.ContentPadding + style.HighlightInset;
                            widest = Math.Max(widest, w);

                            row = new FMenuRowInfo { Index = i, Entry = entry, Kind = FMenuRowKind.Item, Y = y, Height = style.RowHeight, DisplayText = item.Text };
                            break;
                        }
                    case FMenuHeader header:
                        {
                            float w = layout.LabelX + FMenuText.Measure(header.Text, style, style.HeaderFontSize, SKFontStyleWeight.Bold) + style.ContentPadding + style.HighlightInset;
                            widest = Math.Max(widest, w);
                            row = new FMenuRowInfo { Index = i, Entry = entry, Kind = FMenuRowKind.Header, Y = y, Height = style.HeaderHeight, DisplayText = header.Text };
                            break;
                        }
                    default:
                        row = new FMenuRowInfo { Index = i, Entry = entry, Kind = FMenuRowKind.Separator, Y = y, Height = style.SeparatorHeight };
                        break;
                }

                layout.Rows.Add(row);
                y += row.Height;
            }

            y += style.VerticalPadding;

            layout.Width = MathF.Ceiling(Math.Clamp(widest, Math.Max(style.MinWidth, menu.MinWidth), Math.Max(style.MaxWidth, menu.MinWidth)));
            layout.ContentHeight = MathF.Ceiling(y);

            // Truncate labels that are too long for the maximum width
            foreach (var row in layout.Rows)
            {
                if (row.Kind == FMenuRowKind.Separator) continue;

                float reserved = layout.LabelX + style.ContentPadding + style.HighlightInset;
                if (row.Item is FMenuItem it)
                {
                    if (!string.IsNullOrEmpty(it.Shortcut)) reserved += style.ShortcutGap + FMenuText.Measure(it.Shortcut, style, style.FontSize);
                    if (it.HasSubmenu) reserved += style.ShortcutGap * 0.6f + ChevronWidth;
                }

                bool header = row.Kind == FMenuRowKind.Header;
                row.DisplayText = FMenuText.Truncate(row.DisplayText, style, header ? style.HeaderFontSize : style.FontSize,
                    layout.Width - reserved, header ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal);
            }

            return layout;
        }
    }
}
