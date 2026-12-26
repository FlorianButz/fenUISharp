namespace FenUISharp.Mathematics
{
    /// <summary>
    /// A spring that follows its target. Uses the exact solution instead of small steps, so it behaves the same at every
    /// frame rate and never becomes unstable. The target can change at any time without a jump in position or speed
    /// </summary>
    public struct DampedSpring(float value)
    {
        private const float RestDistance = 0.0005f;
        private const float RestVelocity = 0.005f;

        public float Value { get; private set; } = value;
        public float Velocity { get; private set; }
        public float Target { get; set; } = value;

        public readonly bool IsAtRest => Value == Target && Velocity == 0;

        public void SnapTo(float value)
        {
            Value = Target = value;
            Velocity = 0;
        }

        /// <param name="frequency">Oscillations per second</param>
        /// <param name="damping">1 arrives as fast as possible without overshooting, lower values bounce</param>
        public void Update(float deltaTime, float frequency, float damping)
        {
            if (deltaTime <= 0 || IsAtRest) return;

            float omega = 2 * MathF.PI * MathF.Max(frequency, 0.01f);
            float offset = Value - Target;

            if (damping >= 1)
            {
                float decay = MathF.Exp(-omega * deltaTime);
                float slope = Velocity + omega * offset;
                Value = Target + decay * (offset + slope * deltaTime);
                Velocity = decay * (Velocity - slope * omega * deltaTime);
            }
            else
            {
                float zeta = MathF.Max(damping, 0.05f) * omega;
                float damped = MathF.Sqrt(omega * omega - zeta * zeta);
                float decay = MathF.Exp(-zeta * deltaTime);
                var (sin, cos) = MathF.SinCos(damped * deltaTime);
                float velocity = Velocity;
                Value = Target + decay * (offset * cos + (velocity + zeta * offset) / damped * sin);
                Velocity = decay * (velocity * cos - (zeta * velocity + omega * omega * offset) / damped * sin);
            }

            if (MathF.Abs(Value - Target) < RestDistance && MathF.Abs(Velocity) < RestVelocity) SnapTo(Target);
        }
    }
}
