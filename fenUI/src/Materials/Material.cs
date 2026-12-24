using System.Security.Cryptography;
using FenUISharp.Objects;
using SkiaSharp;

namespace FenUISharp.Materials
{
    /// <summary>
    /// A material is a way to re-use the same look across multiple UIObjects, without having duplicate code. It also allows for quick style swapping
    /// </summary>
    public abstract class Material
    {
        // Created on demand. Themes hand out new material instances on every tick, most of them without any property
        private Dictionary<string, object?>? _props;

        public T GetProp<T>(string key, T defaultValue) => _props != null && _props.TryGetValue(key, out var value) ? (value != null ? (T)value : defaultValue) : defaultValue;
        public void SetProp(string key, object? value) => (_props ??= new())[key] = value;

        public Material WithOverride(Dictionary<string, object> overrides)
        {
            Material clone = (Material)this.MemberwiseClone();

            // Make sure the dict does not point to the original one 
            clone._props = _props != null ? new Dictionary<string, object?>(_props) : null;

            foreach (var kvp in overrides)
                clone.SetProp(kvp.Key, kvp.Value);
            return clone;
        }

        protected SKPaint GetDefaultPaint() => new() { IsAntialias = true, IsDither = true };

        public void DrawWithMaterial(SKCanvas targetCanvas, SKRect rect, UIObject caller, SKPaint? paint = null)
        {
            using var tempPath = new SKPath();
            tempPath.AddRect(rect);
            DrawWithMaterial(targetCanvas, tempPath, caller, paint);
        }

        public void DrawWithMaterial(SKCanvas targetCanvas, SKRoundRect rect, UIObject caller, SKPaint? paint = null)
        {
            using var tempPath = new SKPath();
            tempPath.AddRoundRect(rect);
            DrawWithMaterial(targetCanvas, tempPath, caller, paint);
        }

        public void DrawWithMaterial(SKCanvas targetCanvas, SKPoint position, float radius, UIObject caller, SKPaint? paint = null)
        {
            using var tempPath = new SKPath();
            tempPath.AddCircle(position.X, position.Y, radius);
            DrawWithMaterial(targetCanvas, tempPath, caller, paint);
        }

        public void DrawWithMaterial(SKCanvas targetCanvas, SKPath path, UIObject caller, SKPaint? paint = null)
        {
            using var tempPath = new SKPath(path);
            using var tempPaint = paint?.Clone() ?? GetDefaultPaint();
            Draw(targetCanvas, tempPath, caller, tempPaint);
        }

        protected abstract void Draw(SKCanvas targetCanvas, SKPath path, UIObject caller, SKPaint paint);

        public override bool Equals(object? obj)
        {
            if (obj == null) return false;
            if (!(obj is Material)) return false;

            if (ReferenceEquals(obj, this)) return true;

            Material objMat = (Material)obj;
            if (objMat.GetType() != GetType()) return false;

            int count = _props?.Count ?? 0;
            if (count != (objMat._props?.Count ?? 0)) return false;
            if (count != 0 && !objMat._props!.SequenceEqual(_props!)) return false;

            return true;
        }
    }
}