using FenUISharp.Mathematics;
using FenUISharp.States;
using SkiaSharp;

namespace FenUISharp.Objects
{
    public class Transform : IDisposable, IStateListener
    {
        private WeakReference<UIObject>? WeakOwner;
        public UIObject? Owner
        {
            get
            {
                if (WeakOwner?.TryGetTarget(out var target) ?? false) return target;
                return null; // Usually shouldn't happen but some edge cases may lead to it
            }
        }

        public State<Vector2> LocalPosition { get; init; }
        public Vector2 Position { get; private set; }

        public Vector2 Pivot { get; private set; }

        internal Vector2 CalculatedLayoutOff;
        internal Vector2 CalculatedAnchorCorrection;

        public State<bool> SnapPositionToPixelGrid { get; init; }

        /// <summary>
        /// The actual size of the object taking min and max size from Layout into account
        /// </summary>
        public Vector2 VisibleSize { get => Owner.Layout.ClampSize(Size.CachedValue); }

        public State<Vector2> Size { get; init; }
        public State<Vector2> Scale { get; init; }
        public State<float> Rotation { get; init; }
        public State<Vector2> Anchor { get; init; }

        public bool HasLocalRotation => !RMath.Approximately(Rotation.CachedValue, 0f, 6);
        public bool HasLocalScale => !RMath.Approximately(Scale.CachedValue.x, 1f, 4) || !RMath.Approximately(Scale.CachedValue.y, 1f, 4);

        public bool HasAnyRotationOrScale => HasAnyRotationOrScaleInternal();

        public TransformMatrixProcessor? MatrixProcessor { get; set; }
        
        public SKMatrix DrawMatrix { get; internal set; }
        public SKMatrix RecursiveDrawMatrix { get; internal set; }

        public Transform(UIObject owner)
        {
            this.WeakOwner = new(owner);

            SnapPositionToPixelGrid = new(() => false, owner, this);
            if (FenUI.Flags.Contains("disable_pixelsnap"))
                SnapPositionToPixelGrid.SetProcessor((x) => false);
            
            LocalPosition = new(() => new(0, 0), owner, this);
            Size = new(() => new(0, 0), owner, this);
            Scale = new(() => new(1, 1), owner, this);
            Rotation = new(() => 0, owner, this);
            Anchor = new(() => new(0.5f, 0.5f), owner, this);
        }

        private Vector2? thisFrameVisibleSize;
        private Vector2? lastVisibleSize;

        /// <summary>
        /// A new size counts immediately, but the notification about it only arrives with the next update
        /// </summary>
        internal bool HasNewSize()
        {
            if (Owner == null || thisFrameVisibleSize == null) return false;
            var size = Owner.Layout.ApplyLayoutToSize(Size.CachedValue);
            return size.x != thisFrameVisibleSize.Value.x || size.y != thisFrameVisibleSize.Value.y;
        }

        public void UpdateTransform()
        {
            var matrix = SKMatrix.CreateIdentity();

            if (MatrixProcessor != null)
                matrix = SKMatrix.Concat(matrix, MatrixProcessor.ProcessMatrix(matrix));

            // Layout calculations
            lastVisibleSize = thisFrameVisibleSize;
            thisFrameVisibleSize = Owner?.Layout.ApplyLayoutToSize(Size.CachedValue);
            Owner?.Layout.ApplyLayoutToPositioning(thisFrameVisibleSize ?? new(0, 0), out CalculatedLayoutOff, out CalculatedAnchorCorrection);

            // Check if size changed, invalidate if so
            if (thisFrameVisibleSize?.x != lastVisibleSize?.x || thisFrameVisibleSize?.y != lastVisibleSize?.y)
            {
                if (Owner != null)
                {
                    Owner.LayoutChangedThisFrame = true;
                    Owner.Invalidate(UIObject.Invalidation.SurfaceDirty);
                }
            }

            Position = LocalPosition.CachedValue + (CalculatedLayoutOff - CalculatedAnchorCorrection);

            // Pivot calculations
            var layoutSize = Owner?.Layout.ApplyLayoutToSize(Owner.Transform.Size.CachedValue);
            Pivot = new((layoutSize ?? new()).x * Anchor.CachedValue.x, (layoutSize ?? new()).y * Anchor.CachedValue.y);

            // Apply to matrix
            matrix = SKMatrix.Concat(matrix, SKMatrix.CreateTranslation(Position.x, Position.y));
            matrix = SKMatrix.Concat(matrix, SKMatrix.CreateRotationDegrees(Rotation.CachedValue, Pivot.x, Pivot.y));
            matrix = SKMatrix.Concat(matrix, SKMatrix.CreateScale(Scale.CachedValue.x, Scale.CachedValue.y, Pivot.x, Pivot.y));

            // Cache matrices
            DrawMatrix = matrix;
            RecursiveDrawMatrix = GetRecursiveDrawMatrix();

            TrackMotion(RecursiveDrawMatrix);
            if (!IsMoving && SnapPositionToPixelGrid.CachedValue) SnapToPixels();
        }

        #region Pixel grid

        // Milliseconds without a change until an object counts as resting
        private const double RestDelay = 120;

        // A layout change or a jump takes one or two updates. Only what keeps changing is an animation
        private const int MovingAfterChanges = 3;

        private SKMatrix _lastMatrix;
        private DateTime _lastChange;
        private int _changes;

        /// <summary>
        /// True while the object is animated on screen, no matter if by itself or by a parent. It is placed at fractions of a pixel
        /// then, which is smooth but slightly soft. As soon as it rests, it is aligned to the pixels of the screen
        /// </summary>
        public bool IsMoving { get; private set; }

        /// <summary>
        /// No change for a short time, and not only between two steps of an animation
        /// </summary>
        internal bool IsResting { get; private set; }

        private void TrackMotion(SKMatrix matrix)
        {
            var last = _lastMatrix;
            if (MathF.Abs(matrix.TransX - last.TransX) < 0.001f && MathF.Abs(matrix.TransY - last.TransY) < 0.001f &&
                MathF.Abs(matrix.ScaleX - last.ScaleX) < 0.00001f && MathF.Abs(matrix.ScaleY - last.ScaleY) < 0.00001f &&
                MathF.Abs(matrix.SkewX - last.SkewX) < 0.00001f && MathF.Abs(matrix.SkewY - last.SkewY) < 0.00001f) return;

            _lastMatrix = matrix;
            IsResting = false;

            var now = FContext.frameStartTime;
            if (now == _lastChange) return; // Several updates in the same frame

            double gap = (now - _lastChange).TotalMilliseconds;
            _changes = gap >= 0 && gap < RestDelay ? _changes + 1 : 1;
            _lastChange = now;
            if (_changes >= MovingAfterChanges) IsMoving = true;
        }

        /// <summary>
        /// Returns true once if the object just came to rest
        /// </summary>
        internal bool UpdateRest()
        {
            if (IsResting) return false;

            double gap = (FContext.frameStartTime - _lastChange).TotalMilliseconds;
            if (gap >= 0 && gap < RestDelay) return false;

            IsResting = true;
            IsMoving = false;
            _changes = 0;
            return true;
        }

        // Slightly less than a half, so equal positions don't end up on different pixels because of rounding errors
        internal static float RoundToPixel(float value) => MathF.Floor(value + 0.498f);

        internal static bool IsAxisAligned(SKMatrix m)
            => MathF.Abs(m.SkewX) < 0.00001f && MathF.Abs(m.SkewY) < 0.00001f && m.Persp0 == 0 && m.Persp1 == 0 && m.ScaleX > 0 && m.ScaleY > 0;

        private void SnapToPixels()
        {
            var global = RecursiveDrawMatrix;
            var local = DrawMatrix;
            if (!IsAxisAligned(global) || !IsAxisAligned(local)) return;

            float x = RoundToPixel(global.TransX), y = RoundToPixel(global.TransY);
            Vector2 offset = new((x - global.TransX) * local.ScaleX / global.ScaleX, (y - global.TransY) * local.ScaleY / global.ScaleY);

            local.TransX += offset.x;
            local.TransY += offset.y;
            global.TransX = x;
            global.TransY = y;

            Position += offset;
            DrawMatrix = local;
            RecursiveDrawMatrix = global;
        }

        /// <summary>
        /// The scale on screen without the scale of the window itself, which is part of the quality already
        /// </summary>
        internal Vector2 GetContentScale()
        {
            if (Owner?.Parent == null || !IsAxisAligned(RecursiveDrawMatrix)) return Vector2.One;

            var root = Owner.Parent;
            while (root.Parent != null) root = root.Parent;

            var scale = root.Transform.DrawMatrix;
            if (scale.ScaleX <= 0 || scale.ScaleY <= 0) return Vector2.One;
            return new(RecursiveDrawMatrix.ScaleX / scale.ScaleX, RecursiveDrawMatrix.ScaleY / scale.ScaleY);
        }

        #endregion

        private bool HasAnyRotationOrScaleInternal()
        {
            if (HasLocalRotation || HasLocalScale)
                return true;

            var p = Owner?.Parent;
            while (p != null)
            {
                var t = p.Transform;
                if (t.HasLocalRotation || t.HasLocalScale)
                    return true;

                p = p.Parent;
            }

            return false;
        }

        public SKMatrix GetRecursiveDrawMatrix()
        {
            var matrix = DrawMatrix;
            var current = this.Owner?.Parent;

            while (current != null)
            {
                matrix = SKMatrix.Concat(current.Transform.DrawMatrix, matrix);
                current = current.Parent;
            }

            return matrix;
        }

        public Vector2 DrawLocalToGlobal(Vector2 local, SKMatrix? matrix = null)
        {
            var point = (matrix ?? RecursiveDrawMatrix).MapPoint(local.x, local.y);
            return new(point.X, point.Y);
        }

        public SKRect DrawLocalToGlobal(SKRect local, SKMatrix? matrix = null)
        {
            return (matrix ?? RecursiveDrawMatrix).MapRect(local);
        }

        public Vector2 GlobalToDrawLocal(Vector2 local, SKMatrix? matrix = null)
        {
            var point = (matrix ?? RecursiveDrawMatrix).Invert().MapPoint(local.x, local.y);
            return new(point.X, point.Y);
        }

        public SKRect GlobalToDrawLocal(SKRect local, SKMatrix? matrix = null)
        {
            return (matrix ?? RecursiveDrawMatrix).Invert().MapRect(local);
        }

        public SKMatrix LocalToGlobalMatrix()
        {
            var matrix = Owner?.Parent?.Transform.RecursiveDrawMatrix ?? SKMatrix.CreateIdentity();

            matrix = SKMatrix.Concat(matrix, SKMatrix.CreateTranslation(CalculatedLayoutOff.x, CalculatedLayoutOff.y));

            return matrix;
        }

        public SKMatrix GlobalToLocalMatrix()
        {
            var localToGlobal = LocalToGlobalMatrix();
            localToGlobal.TryInvert(out var inverse);
            return inverse;
        }

        public Vector2 LocalToGlobal(Vector2 local)
        {
            var matrix = LocalToGlobalMatrix();
            var point = matrix.MapPoint(local.x, local.y);
            
            return new(point.X, point.Y);
        }

        public SKRect LocalToGlobal(SKRect local)
        {
            return LocalToGlobalMatrix().MapRect(local);
        }

        public Vector2 GlobalToLocal(Vector2 global)
        {
            var point = GlobalToLocalMatrix().MapPoint(global.x, global.y);
            return new(point.X, point.Y);
        }

        public SKRect GlobalToLocal(SKRect global)
        {
            return GlobalToLocalMatrix().MapRect(global);
        }

        public virtual void OnInternalStateChanged<T>(T value)
        {
            Owner?.Invalidate(UIObject.Invalidation.TransformDirty);
        }

        public void Dispose()
        {
            MatrixProcessor = null;
            WeakOwner = null;
        }
    }

    public abstract class TransformMatrixProcessor
    {
        private TransformMatrixProcessor? _inner;

        public TransformMatrixProcessor(TransformMatrixProcessor? inner = null)
        {
            this._inner = inner;
        }

        public SKMatrix ProcessMatrix(SKMatrix matrix)
        {
            return Process(_inner != null ? _inner.ProcessMatrix(matrix) : matrix);
        }

        protected abstract SKMatrix Process(SKMatrix matrix);
    }
}