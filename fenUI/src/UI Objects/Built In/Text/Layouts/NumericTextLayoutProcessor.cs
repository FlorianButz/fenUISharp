using System.Globalization;
using System.Text.RegularExpressions;
using FenUISharp.Behavior;
using FenUISharp.Objects.Text.Model;
using FenUISharp.Objects.Text.Rendering;
using SkiaSharp;

namespace FenUISharp.Objects.Text.Layout
{
    /// <summary>
    /// Recreates the SwiftUI <c>.contentTransition(.numericText())</c>.
    /// Heavily inspired by: https://scrit.to/playground
    /// </summary>
    public class NumericTextLayoutProcessor : LayoutProcessor
    {
        #region Scritto constants (const.ts)

        public float RollOffsetEm { get; init; } = 0.35f;
        public float RollScale { get; init; } = 0.6f;
        public float RollBlurEm { get; init; } = 0.1f;
        public float RollRotation { get; init; } = 2f;
        public float Stagger { get; init; } = 0.3f;
        public float DurationMs { get; init; } = 550f;
        public bool Bounce { get; init; } = false;

        public int Trend { get; set; } = 0;

        /// <summary>
        /// The shortest time between two transitions. If the value changes more often the ones in between are skipped, otherwise
        /// no digit would be there for long enough to be seen. The last value is always shown
        /// </summary>
        public float MinIntervalMs { get; init; } = 110f;

        public bool LowerQualityOnAnimate { get; init; } = false;

        // DEFAULT_TRANSITION.easing
        private static readonly float[] DefaultSpring =
            [0f, .1052f, .3155f, .532f, .7112f, .8414f, .9265f, .9765f, 1.0023f, 1.013f, 1.0151f, 1.0133f, 1.01f, 1.0068f, 1.0041f, 1.0022f, 1.001f, 1f];

        // BOUNCE_TRANSITION.easing
        private static readonly float[] BounceSpring =
            [0f, 0.0843f, 0.2682f, 0.4765f, 0.6659f, 0.8165f, 0.9238f, 0.9918f, 1.0289f, 1.044f, 1.0453f, 1.039f, 1.0298f, 1.0204f, 1.0123f, 1.0062f, 1.0021f, 1f];

        private const int RunBand = 2;
        private const int MinFloatRun = 2;
        private const int GroupWidth = 2;

        private static readonly Regex NumberPattern = new(@"[-\u2212]?[0-9][0-9,_' \u00A0\u202F]*(?:\.[0-9]+)?", RegexOptions.Compiled);

        #endregion

        #region State

        private struct Pose
        {
            public float Dy, Scale, Rotation, Blur, Opacity;

            public static Pose Identity => new() { Scale = 1, Opacity = 1 };

            public static Pose Lerp(Pose a, Pose b, float t) => new()
            {
                Dy = a.Dy + (b.Dy - a.Dy) * t,
                Scale = a.Scale + (b.Scale - a.Scale) * t,
                Rotation = a.Rotation + (b.Rotation - a.Rotation) * t,

                // Clamp due to possible spring overshoot
                Blur = Math.Max(0, a.Blur + (b.Blur - a.Blur) * t),
                Opacity = Math.Clamp(a.Opacity + (b.Opacity - a.Opacity) * t, 0, 1)
            };
        }

        private sealed class Roll
        {
            public double Start;
            public float Delay;
            public float Duration;
            public Pose From;
            public Pose To;

            public double End => Start + Delay + Duration;
            public bool Finished(double now) => now >= End;

            public Pose At(double now, float[] spring)
            {
                double local = now - Start - Delay;
                float t = local <= 0 ? 0 : local >= Duration ? 1 : (float)(local / Duration);
                return Pose.Lerp(From, To, EaseLinear(spring, t));
            }
        }

        /// <summary>
        /// The way to the resting position, as a spring without any overshoot. If the target changes on the way it continues at
        /// the same speed, so the text keeps moving even if the value never settles
        /// </summary>
        private sealed class Slide
        {
            private double start;
            private float offset, velocity, duration;

            // Less than a hundredth of the way is left after the duration
            private float Omega => 6.6f / Math.Max(duration, 1);
            public double End => start + duration * 1.5;
            public bool Finished(double now) => offset == 0 && velocity == 0 || now >= End;

            public float At(double now)
            {
                if (Finished(now)) return 0;
                float t = (float)Math.Max(now - start, 0);
                return (offset + (velocity + Omega * offset) * t) * MathF.Exp(-Omega * t);
            }

            private float VelocityAt(double now)
            {
                if (Finished(now)) return 0;
                float t = (float)Math.Max(now - start, 0);
                return (velocity - Omega * (velocity + Omega * offset) * t) * MathF.Exp(-Omega * t);
            }

            /// <param name="from">Continues with the position and speed of this one</param>
            /// <param name="distance">How far the resting position is away from the previous one</param>
            public static Slide? Continue(Slide? from, double now, float distance, float duration)
            {
                var slide = new Slide { start = now, duration = duration, offset = (from?.At(now) ?? 0) - distance, velocity = from?.VelocityAt(now) ?? 0 };
                bool isResting = Math.Abs(slide.offset) < 0.05f && Math.Abs(slide.velocity) * duration < 0.5f;
                return isResting ? null : slide;
            }
        }

        private sealed class Slot
        {
            public Roll? Roll;
            public Slide? Slide;
        }

        private sealed class Departure
        {
            public required Glyph Source;
            public float X;
            public float Y;
            public required Roll Roll;

            // It moves together with the text it was a part of
            public Slide? Slide;
        }

        private readonly AnimatorComponent clockDriver;

        // Milliseconds of anim time, only advances while something is animating
        private double clock;
        private double lastTransition = double.NegativeInfinity;

        private string? committed;
        private string committedText = "";
        private List<Glyph> targets = new();
        private readonly List<Slot> slots = new();
        private readonly List<Departure> departures = new();

        private readonly Dictionary<(float, SKFontStyleWeight, SKFontStyleSlant), float> pivotCache = new();

        private float[] Spring => Bounce ? BounceSpring : DefaultSpring;

        #endregion

        public NumericTextLayoutProcessor(FText parent, TextLayout innerLayout) : base(parent, innerLayout)
        {
            clockDriver = new(parent, t => t);
            clockDriver.OnValueUpdate += _ =>
            {
                clock += FContext.DeltaTime * 1000.0;
                Owner.Invalidate(UIObject.Invalidation.SurfaceDirty);
            };
            clockDriver.OnComplete += () =>
            {
                Owner.Invalidate(UIObject.Invalidation.SurfaceDirty);
                if (LowerQualityOnAnimate)
                    Owner.Quality.SetStaticState(1f);
            };
        }

        /// <summary>Measures the settled text: a measurement must not start or disturb a transition.</summary>
        public override SKRect GetBoundingRect(TextModel model, SKRect cage, float padding = 1)
            => InnerLayout.GetBoundingRect(model, cage, padding);

        public override List<Glyph> ProcessModel(TextModel model, SKRect bounds)
        {
            var layout = base.ProcessModel(model, bounds);
            string labels = LabelsOf(layout);

            if (committed == null)
            {
                // The first value is set, not animated.
                Commit(layout, labels, model.Text);
                return layout;
            }

            if (labels != committed)
            {
                // The clock is running until the last transition is over, so this is called again
                if (clock - lastTransition < MinIntervalMs && clockDriver.IsRunning) return Compose(targets, model);
                BeginTransition(layout, labels, model);
            }
            else if (layout.Count == slots.Count)
                targets = layout;

            return Compose(layout, model);
        }

        private void Commit(List<Glyph> layout, string labels, string text)
        {
            committed = labels;
            committedText = text;
            targets = layout;
            slots.Clear();
            for (int i = 0; i < layout.Count; i++) slots.Add(new Slot());
        }

        private void BeginTransition(List<Glyph> layout, string labels, TextModel model)
        {
            double now = clock;
            string prev = committed!;
            float duration = DurationMs;
            float[] spring = Spring;

            // 1 if the last transition is over, less if this one interrupts it
            float calm = (float)Math.Clamp((now - lastTransition) / Math.Max(duration, 1), 0, 1);
            lastTransition = now;

            float LeftOf(Glyph g) => g.Position.X - g.Size.Width / 2;
            bool SameLine(Glyph a, Glyph b) => Math.Abs(a.Position.Y - b.Position.Y) < Math.Max(a.Size.Height, 1) * 0.5f;

            float anchor = model.Align.HorizontalAlign switch
            {
                TextAlign.AlignType.Middle => 0.5f,
                TextAlign.AlignType.End => 1f,
                _ => 0f
            };

            var (prefixCount, suffixCount, oldSuffix, midEnd) = Diff(prev, labels, anchor);
            int trend = Trend != 0 ? Math.Sign(Trend) : TrendOf(committedText, model.Text);

            // How far the resting place of the text moves. Whatever is still on its way is part of the slides
            float shift = 0;
            Slide? edgeSlide = null;
            if (targets.Count > 0 && layout.Count > 0 && SameLine(targets[0], layout[0]))
            {
                shift = LeftOf(layout[0]) - LeftOf(targets[0]);
                edgeSlide = slots[0].Slide;
            }

            // Depart: the changed middle and the dropped tail of the old value. If values follow each other quickly the old glyphs
            // take their time, because the new ones can't be seen yet
            float exitMs = duration * (0.8f - 0.3f * calm);
            int freshExits = 0;

            void Depart(int i)
            {
                var g = targets[i];
                if (char.IsWhiteSpace(g.Character)) return;

                var running = slots[i].Roll;
                Pose from = running != null && !running.Finished(now) ? running.At(now, spring) : Pose.Identity;

                departures.Add(new Departure
                {
                    Source = g,
                    X = g.Position.X,
                    Y = g.Position.Y,
                    Slide = slots[i].Slide,
                    Roll = new Roll
                    {
                        Start = now,
                        Delay = 0,
                        Duration = exitMs,
                        From = from,
                        To = RolledPose(-trend, g.Style.FontSize)
                    }
                });
                freshExits++;
            }

            for (int i = prefixCount; i < oldSuffix; i++) Depart(i);
            for (int i = oldSuffix + suffixCount; i < prev.Length; i++) Depart(i);

            foreach (var d in departures)
            {
                d.X += shift;
                d.Slide = Slide.Continue(d.Slide, now, shift, duration);
            }

            var newSlots = new Slot[labels.Length];
            for (int i = 0; i < prefixCount; i++) newSlots[i] = Keep(i, i);
            for (int i = 0; i < suffixCount; i++) newSlots[midEnd + i] = Keep(oldSuffix + i, midEnd + i);

            Slot Keep(int from, int to)
            {
                var slot = slots[from];
                slot.Slide = SameLine(targets[from], layout[to])
                    ? Slide.Continue(slot.Slide, now, layout[to].Position.X - targets[from].Position.X, duration)
                    : null;
                return slot;
            }

            // Arrive: staggered from the value's start, after the departures have cleared
            var enters = new List<int>();
            for (int i = prefixCount; i < midEnd; i++) enters.Add(i);
            for (int i = midEnd + suffixCount; i < labels.Length; i++) enters.Add(i);

            float edge = layout.Count > 0 ? LeftOf(layout[0]) : 0;
            float lo = float.PositiveInfinity, last = float.NegativeInfinity;
            foreach (int i in enters)
            {
                float offset = Math.Abs(LeftOf(layout[i]) - edge);
                lo = Math.Min(lo, offset);
                last = Math.Max(last, offset);
            }
            float reach = last > lo ? last - lo : 1;
            float step = enters.Count > 0 ? duration * Stagger * Math.Max(enters.Count - 1, 0) / enters.Count : 0;

            float handOff = freshExits == 0 ? 0 : Math.Max(0,
                CrossingFraction(spring, 0.9f) * exitMs - CrossingFraction(spring, 0.1f) * duration);

            // There is no time to wait for anything if the next value is already on its way
            step *= calm * calm;
            handOff *= calm * calm;

            foreach (int i in enters)
            {
                var g = layout[i];
                var slot = new Slot { Slide = Slide.Continue(edgeSlide, now, shift, duration) };

                if (!char.IsWhiteSpace(g.Character))
                {
                    float offset = Math.Abs(LeftOf(g) - edge);
                    float delay = step * Math.Clamp(offset - lo, 0, reach) / reach + handOff;
                    slot.Roll = new Roll
                    {
                        Start = now,
                        Delay = delay,
                        Duration = duration,
                        From = RolledPose(trend, g.Style.FontSize),
                        To = Pose.Identity
                    };
                }
                newSlots[i] = slot;
            }

            slots.Clear();
            slots.AddRange(newSlots);
            committed = labels;
            committedText = model.Text;
            targets = layout;

            // Keep the clock running until the last glyph has settled
            double end = now;
            foreach (var s in slots)
            {
                if (s.Roll != null) end = Math.Max(end, s.Roll.End);
                if (s.Slide != null) end = Math.Max(end, s.Slide.End);
            }
            foreach (var d in departures) end = Math.Max(end, d.Roll.End);

            clockDriver.Duration = (float)((end - now) / 1000.0) + 0.05f;
            clockDriver.Restart();

            if (LowerQualityOnAnimate)
                Owner.Quality.SetStaticState(0.85f);

            Owner.Invalidate(UIObject.Invalidation.SurfaceDirty);
        }

        private List<Glyph> Compose(List<Glyph> layout, TextModel model)
        {
            double now = clock;
            float[] spring = Spring;

            departures.RemoveAll(d => d.Roll.Finished(now));
            if (departures.Count == 0 && slots.TrueForAll(s => s.Roll == null && s.Slide == null))
                return layout;

            var result = new List<Glyph>(layout.Count + departures.Count);
            int count = Math.Min(layout.Count, slots.Count);

            for (int i = 0; i < count; i++)
            {
                var g = layout[i];
                var slot = slots[i];

                if (slot.Roll != null && slot.Roll.Finished(now)) slot.Roll = null;
                if (slot.Slide != null && slot.Slide.Finished(now)) slot.Slide = null;

                if (slot.Roll == null && slot.Slide == null)
                {
                    result.Add(g);
                    continue;
                }

                float x = g.Position.X + (slot.Slide?.At(now) ?? 0);
                Pose pose = slot.Roll?.At(now, spring) ?? Pose.Identity;
                result.Add(Posed(g, x, g.Position.Y, pose, model));
            }
            for (int i = count; i < layout.Count; i++) result.Add(layout[i]);

            // Departing ink sits above the value, as in Scritto.
            foreach (var d in departures)
                result.Add(Posed(d.Source, d.X + (d.Slide?.At(now) ?? 0), d.Y, d.Roll.At(now, spring), model));

            return result;
        }

        /// <summary>
        /// Where a roll ends: <c>translateY(dir * 0.35em) scale(0.6) rotateZ(2deg)</c>, <c>blur(0.1em)</c>, transparent.
        /// <paramref name="direction"/> is +1 below the line, -1 above it.
        /// </summary>
        private Pose RolledPose(int direction, float fontSize) => new()
        {
            Dy = direction * RollOffsetEm * fontSize,
            Scale = RollScale,
            Rotation = RollRotation,
            Blur = RollBlurEm * fontSize,
            Opacity = 0
        };

        private Glyph Posed(Glyph source, float x, float y, Pose pose, TextModel model)
        {
            var style = new TextStyle(source.Style)
            {
                BlurRadius = source.Style.BlurRadius + pose.Blur,
                Opacity = source.Style.Opacity * pose.Opacity
            };

            // A glyph turns and scales about the centre of its line box (transform-origin: center).
            // The renderer pivots at (X + W * anchor.X / 2, Y - H * anchor.Y / 2).
            float height = Math.Max(source.Size.Height, 1);
            float anchorY = 2 * PivotAboveBaseline(source.Style, model.Typeface) / height;

            return new Glyph(
                source.Character,
                new SKPoint(x, y + pose.Dy),
                new SKSize(source.Scale.Width * pose.Scale, source.Scale.Height * pose.Scale),
                new SKPoint(0, anchorY),
                style,
                source.Size)
            {
                Rotation = source.Rotation + pose.Rotation,
                IsMoving = true,
                RestPosition = source.Position
            };
        }

        private float PivotAboveBaseline(TextStyle style, FTypeface typeface)
        {
            var key = (style.FontSize, style.Weight, style.Slant);
            if (pivotCache.TryGetValue(key, out float pivot)) return pivot;

            using (var font = TextRenderer.CreateFont('0', typeface, style))
            {
                var metrics = font.Metrics;
                // Centre of the content area: halfway between ascent (negative) and descent.
                pivot = (-metrics.Ascent - metrics.Descent) / 2f;
            }
            pivotCache[key] = pivot;
            return pivot;
        }

        // Helpers

        private static string LabelsOf(List<Glyph> layout)
        {
            var chars = new char[layout.Count];
            for (int i = 0; i < layout.Count; i++) chars[i] = layout[i].Character;
            return new string(chars);
        }

        /// <summary>
        /// Splits a change into a kept prefix, a changed middle and a kept suffix.
        /// The suffix may float a few places when a run of at least two glyphs still matches after the change shifted it.
        /// </summary>
        private static (int prefixCount, int suffixCount, int oldSuffix, int midEnd) Diff(string prev, string next, float anchor)
        {
            int lenOld = prev.Length;
            int lenNew = next.Length;

            int start = 0;
            while (start < lenOld && start < lenNew && prev[start] == next[start]) start++;

            static bool MidWord(char a, char b) => char.IsLetter(a) && char.IsLetter(b);
            bool MayTravel(int i, int j, float travel) =>
                Math.Abs(travel) <= 1e-9 ||
                (!(i > 0 && MidWord(prev[i], prev[i - 1])) && !(j > 0 && MidWord(next[j], next[j - 1])));

            int best = 0;
            int maxSuffix = Math.Min(lenOld - start, lenNew - start);
            while (best < maxSuffix && prev[lenOld - 1 - best] == next[lenNew - 1 - best]) best++;
            if (best > 0 && !MayTravel(lenOld - best, lenNew - best, (1 - anchor) * (lenNew - lenOld))) best = 0;
            int oldSuffix = lenOld - best;
            int midEnd = lenNew - best;

            int near = lenNew < lenOld ? 1 : -1;
            for (int step = 0; step <= RunBand * 2; step++)
            {
                int shift = lenNew - lenOld + ((step + 1) >> 1) * ((step & 1) != 0 ? near : -near);
                int lo = shift < 0 ? start - shift : start;
                int run = 0;
                for (int i = Math.Min(lenOld, lenNew - shift) - 1; i >= lo; i--)
                {
                    if (prev[i] == next[i + shift])
                    {
                        run++;
                        float travel = shift - anchor * (lenNew - lenOld);
                        if (run > best && run >= MinFloatRun && Math.Abs(travel) <= run + GroupWidth && MayTravel(i, i + shift, travel))
                        {
                            best = run;
                            oldSuffix = i;
                            midEnd = i + shift;
                        }
                    }
                    else run = 0;

                    if (run + i - lo <= best) break;
                }
            }

            return (start, best, oldSuffix, midEnd);
        }

        private static List<double> NumbersOf(string value)
        {
            var result = new List<double>();
            foreach (Match match in NumberPattern.Matches(value))
            {
                string digits = Regex.Replace(match.Value, @"[^0-9.]", "");
                if (!TryParseLeading(digits, out double n)) continue;
                result.Add(match.Value[0] == '-' || match.Value[0] == '\u2212' ? -n : n);
            }
            return result;
        }

        private static bool TryParseLeading(string s, out double value)
        {
            int end = 0;
            bool dot = false;
            while (end < s.Length && (char.IsAsciiDigit(s[end]) || (s[end] == '.' && !dot)))
            {
                if (s[end] == '.') dot = true;
                end++;
            }
            return double.TryParse(s.AsSpan(0, end), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
        }

        /// <summary>1 when the first number that changed grew (or nothing comparable changed), -1 when it shrank.</summary>
        private static int TrendOf(string prev, string next)
        {
            var before = NumbersOf(prev);
            var after = NumbersOf(next);
            if (before.Count == 0 || before.Count != after.Count) return 1;
            for (int i = 0; i < before.Count; i++)
                if (after[i] != before[i]) return after[i] > before[i] ? 1 : -1;
            return 1;
        }

        private static float EaseLinear(float[] stops, float t)
        {
            if (t <= 0) return stops[0];
            if (t >= 1) return stops[^1];
            float x = t * (stops.Length - 1);
            int i = (int)x;
            return stops[i] + (stops[i + 1] - stops[i]) * (x - i);
        }

        /// <summary>The share of the duration at which the curve first reaches <paramref name="target"/>.</summary>
        private static float CrossingFraction(float[] stops, float target)
        {
            for (int i = 1; i < stops.Length; i++)
            {
                if (stops[i] >= target)
                {
                    float lo = stops[i - 1];
                    float within = lo >= target ? 0 : (target - lo) / (stops[i] - lo);
                    return (i - 1 + within) / (stops.Length - 1);
                }
            }
            return 1;
        }
    }
}
