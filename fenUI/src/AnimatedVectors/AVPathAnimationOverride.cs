using FenUISharp.Mathematics;

namespace FenUISharp.AnimatedVectors
{
    public class AVPathAnimationOverride
    {
        public bool UseObjectAnchor { get; set; }
        public bool UseObjectSizeTranslation { get; set; }

        public Vector2 Anchor = new(0.5f, 0.5f);
        public Vector2 Translation = new(0f, 0f);
        public Vector2 Scale = new(1f, 1f);
        public float Rotation = 0f;
        public float Opacity = 1f;
        public float BlurRadius = 0f;
        public float StrokeTrace = 1f;

        internal float Get(string attribute) => attribute switch
        {
            "anchor-x" => Anchor.x,
            "anchor-y" => Anchor.y,
            "translate-x" => Translation.x,
            "translate-y" => Translation.y,
            "scale-x" => Scale.x,
            "scale-y" => Scale.y,
            "rotate" => Rotation,
            "opacity" => Opacity,
            "blur-radius" => BlurRadius,
            "stroke-trace" => StrokeTrace,
            _ => 0
        };

        internal void Set(string attribute, float value)
        {
            switch (attribute)
            {
                case "anchor-x": Anchor.x = value; break;
                case "anchor-y": Anchor.y = value; break;
                case "translate-x": Translation.x = value; break;
                case "translate-y": Translation.y = value; break;
                case "scale-x": Scale.x = value; break;
                case "scale-y": Scale.y = value; break;
                case "rotate": Rotation = value; break;
                case "opacity": Opacity = RMath.Clamp(value, 0, 1); break;
                case "blur-radius": BlurRadius = MathF.Abs(value); break;
                case "stroke-trace": StrokeTrace = RMath.Clamp(value, 0, 1); break;
            }
        }
    }
}