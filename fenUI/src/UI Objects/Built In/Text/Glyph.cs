using FenUISharp.Objects.Text.Model;
using SkiaSharp;

namespace FenUISharp.Objects.Text
{
    public class Glyph
    {
        public char Character { get; set; }
        public SKPoint Position { get; set; }
        public SKSize Size { get; set; }

        public SKPoint Anchor { get; set; }
        public SKSize Scale { get; set; }
        public float Rotation { get; set; } = 0;
        public TextStyle Style { get; set; }

        /// <summary>
        /// Resting text is fitted to the pixels of the screen, which makes it sharp but would let it move in visible steps.
        /// Set this for as long as the glyph is animated to draw it exactly where it is
        /// </summary>
        public bool IsMoving { get; set; }

        /// <summary>
        /// Where a moving glyph comes to rest. If it's known, the glyph arrives exactly on the pixels it will be fitted to
        /// </summary>
        public SKPoint? RestPosition { get; set; }

        public SKRect Bounds => SKRect.Create(Position.X - Size.Width / 2, Position.Y - Size.Height, Size.Width, Size.Height);

        public Glyph(char character, SKPoint position, SKSize scale, SKPoint anchor, TextStyle style, SKSize size)
        {
            Character = character;
            Position = position;
            Anchor = anchor;
            Scale = scale;
            Style = style;
            Size = size;
        }
    }
}