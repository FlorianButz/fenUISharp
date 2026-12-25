namespace FenUISharp.Mathematics
{
    /// <summary>
    /// A damped spring that follows a target
    /// </summary>
    public class Spring
    {
        // Never slower than this, the spring would not move at all or divide by zero otherwise
        private const float MinSpeed = 0.01f;
        private const float MinSpringiness = 0.01f;

        private const float MaxStep = 0.016f;
        private const int MaxSteps = 7;

        // Comes to an actual rest below these, so nothing has to be redrawn anymore
        private const float RestDistance = 0.001f;
        private const float RestVelocity = 0.01f;

        public Guid Guid { get; init; } = Guid.NewGuid();

        private Vector2 _position;
        private Vector2 _velocity;
        private float _k1, _k2;

        /// <param name="speed">Oscillations per second</param>
        /// <param name="springy">Overshoots above 1, the larger the more</param>
        public Spring(float speed = 2f, float springy = 0.4f) : this(new Vector2(0, 0), speed, springy) { }

        public Spring(Vector2 startValue, float speed = 2f, float springy = 0.4f)
        {
            SetValues(speed, springy);
            ResetVector(startValue);
        }

        /// <summary>
        /// Moves the spring to a value and stops it there
        /// </summary>
        public void ResetVector(Vector2 resetValue)
        {
            _position = resetValue;
            _velocity = new(0, 0);
        }

        public void SetValues(float speed = 2f, float springy = 0.4f)
        {
            speed = MathF.Max(speed, MinSpeed);
            springy = MathF.Max(springy, MinSpringiness);

            float angular = 2 * MathF.PI * speed;
            _k1 = 1f / (springy * MathF.PI * speed);
            _k2 = 1f / (angular * angular);
        }

        public Vector2 GetLastValue() => _position;

        public Vector2 Update(float deltaTime, Vector2 target)
        {
            if (deltaTime <= 0) return _position;

            // Long frames continue where they left off instead of jumping ahead
            deltaTime = MathF.Min(deltaTime, MaxStep * MaxSteps);
            int steps = (int)MathF.Ceiling(deltaTime / MaxStep);
            float step = deltaTime / steps;

            // Keeps fast springs stable
            float k2 = MathF.Max(_k2, MathF.Max(step * step / 2 + step * _k1 / 2, step * _k1));

            for (int i = 0; i < steps; i++)
            {
                _position += _velocity * step;
                _velocity += (target - _position - _velocity * _k1) * (step / k2);
            }

            if (IsClose(_position - target, RestDistance) && IsClose(_velocity, RestVelocity)) ResetVector(target);
            return _position;
        }

        private static bool IsClose(Vector2 value, float limit) => MathF.Abs(value.x) < limit && MathF.Abs(value.y) < limit;
    }
}
