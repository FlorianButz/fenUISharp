using FenUISharp.Mathematics;
using FenUISharp.Objects.Text;
using FenUISharp.Objects.Text.Layout;
using FenUISharp.Objects.Text.Model;
using SkiaSharp;

namespace FenUISharp.Objects.Text.Layout
{
    public class WiggleCharsLayoutProcessor : LayoutProcessor
    {
        private bool needsFullRebuild = true;
        private List<Glyph>? cachedLayout;

        public Vector2 Strength { get; set; } = new Vector2(1, 1);
        public Vector2 PeriodMultiplier { get; set; } = new Vector2(1.15f, 2.85f);
        public float Speed { get; set; } = 0.15f;

        public WiggleCharsLayoutProcessor(FText parent, TextLayout innerLayout) : base(parent, innerLayout)
        {
            parent.OnAnyChange += () => needsFullRebuild = true;
        }

        float time = 0;

        public override List<Glyph> ProcessModel(TextModel model, SKRect bounds)
        {
            time += Speed;

            if (needsFullRebuild || cachedLayout == null)
            {
                needsFullRebuild = false;
                cachedLayout = base.ProcessModel(model, bounds);
            }

            var offsetLayout = new List<Glyph>(cachedLayout);

            for (int i = 0; i < offsetLayout.Count; i++)
            {
                offsetLayout[i].Position = new SkiaSharp.SKPoint(
                    offsetLayout[i].Position.X + (float)Math.Sin(time + (float)i * PeriodMultiplier.x) * Strength.x,
                    offsetLayout[i].Position.Y + (float)Math.Sin(time + (float)i * PeriodMultiplier.y) * Strength.y);
                offsetLayout[i].IsMoving = true;
                needsFullRebuild = true;
            }

            Owner.Invalidate(UIObject.Invalidation.SurfaceDirty);
            return offsetLayout;
        }
    }
}