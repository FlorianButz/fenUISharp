using FenUISharp.Objects.Text;
using FenUISharp.Objects.Text.Model;
using SkiaSharp;

namespace FenUISharp.Objects.Text.Layout
{
    public abstract class TextLayout
    {
        protected FText Owner { get; init; }

        public TextLayout(FText Parent)
        {
            this.Owner = Parent;
        }

        public abstract List<Glyph> ProcessModel(TextModel model, SKRect bounds);

        /// <summary>
        /// Size of the text if it had unlimited space, so without any line break or ellipsis caused by the bounds
        /// </summary>
        public virtual SKSize MeasureUnbounded(TextModel model)
        {
            var glyphs = ProcessModel(model, SKRect.Create(0, 0, 50000, 50000));
            if (glyphs.Count == 0) return SKSize.Empty;

            // The position of a glyph is the center of its baseline
            return new(
                glyphs.Max(x => x.Position.X + x.Size.Width / 2) - glyphs.Min(x => x.Position.X - x.Size.Width / 2),
                glyphs.Max(x => x.Position.Y) - glyphs.Min(x => x.Position.Y - x.Size.Height));
        }

        public virtual SKRect GetBoundingRect(TextModel model, SKRect cage, float padding = 1f)
        {
            cage.Inflate(2, 2);
            List<Glyph> glyphs = ProcessModel(model, cage);

            float left = float.MaxValue;
            float top = float.MaxValue;
            float right = float.MinValue;
            float bottom = float.MinValue;

            glyphs.ForEach(x =>
            {
                left = Math.Min(left, x.Position.X);
                top = Math.Min(top, x.Position.Y);

                right = Math.Max(right, x.Position.X + x.Size.Width);
                bottom = Math.Max(bottom, x.Position.Y + x.Size.Height);
            });

            return SKRect.Create(left - padding, top - padding, right - left + padding * 2, bottom - top + padding * 2);
        }
    }
}