using FenUISharp.Behavior;
using FenUISharp.Mathematics;

namespace FenUISharp.AnimatedVectors
{
    internal class FAVAnimator
    {
        static Dictionary<string, float> DefaultAttributeValues = new()
        {
            ["anchor-x"] = 0.5f,
            ["anchor-y"] = 0.5f,
            ["scale-x"] = 1f,
            ["scale-y"] = 1f,
            ["translate-x"] = 0f,
            ["translate-y"] = 0f,
            ["rotate"] = 0f,
            ["opacity"] = 1f,
            ["blur-radius"] = 0f,
            ["stroke-trace"] = 1f
        };

        private List<(int, AnimatorComponent anim, Action<bool> resetVals)> animators = new();

        public void StopAnimation()
        {
            animators.ToList().ForEach(x => { x.resetVals(true); x.anim.Break(); x.anim.Dispose(); });
            animators = new();
        }

        public void PlayAnimation(FAVDisplay display, AnimatedVector animatedVector, string id, Action? onComplete = null)
        {
            int activeAnimators = 0;
            foreach (var animationTuple in animatedVector.Animations)
            {
                if (animationTuple.id != id) continue;
                AVAnimation animation = animationTuple.animation;

                // Make sure easing is isolated to single animation (affects e.g. springs)
                Func<float, float> AnimationEasing = animation.CreateEasing();
                AnimationTrack track = new(display, animatedVector, animation);

                AnimatorComponent animComponent = new(display, (x) => x); // Easing is applied manually later
                animComponent.Duration = animation.Duration + animation.ExtendDuration;

                animComponent.OnValueUpdate += (_) =>
                {
                    // The animation time without the extended duration
                    float time = animation.Duration <= 0f ? 1f : Math.Clamp(animComponent.TimePassed / animation.Duration, 0f, 1f);

                    if (animation.PerKeyframeEase) track.Apply(time, AnimationEasing);
                    else track.Apply(AnimationEasing(time));
                };

                // Create reset values function
                var resetValues = (bool isEarlyEnding) =>
                {
                    if (!animation.DontResetValues)
                    {
                        for (int i = 0; i < animatedVector.Paths.Count; i++)
                        {
                            if (!animation.AffectedPathIDs.Contains(i)) continue;
                            var path = animatedVector.Paths[i];

                            // Get override reference
                            display.GetOrCreatePathOverride(i, out AVPathAnimationOverride pathOverride);

                            // Reset overrides
                            pathOverride.Anchor = new(DefaultAttributeValues["anchor-x"], DefaultAttributeValues["anchor-y"]);
                            pathOverride.Translation = new(DefaultAttributeValues["translate-x"], DefaultAttributeValues["translate-y"]);
                            pathOverride.Scale = new(DefaultAttributeValues["scale-x"], DefaultAttributeValues["scale-y"]);
                            pathOverride.Rotation = DefaultAttributeValues["rotate"];

                            pathOverride.Opacity = DefaultAttributeValues["opacity"];
                            pathOverride.BlurRadius = DefaultAttributeValues["blur-radius"];
                            pathOverride.StrokeTrace = DefaultAttributeValues["stroke-trace"];
                        }
                    }

                    if (!isEarlyEnding || AnimationEasing(1f) > 0.95f) // Check if spring is 1, reset if needed
                        AnimationEasing = animation.CreateEasing();
                };

                animComponent.OnComplete += () =>
                {
                    // Springs only get close to the end, but these values stay
                    if (animation.DontResetValues) track.Apply(1f);

                    activeAnimators--;
                    if (activeAnimators <= 0)
                    {
                        animators = new();
                        onComplete?.Invoke();
                    }

                    resetValues(false);
                    animComponent.Dispose();
                };

                // Begin animation
                animComponent.Start();
                animators.Add((activeAnimators, animComponent, resetValues));
                activeAnimators++;
            }
        }

        /// <summary>
        /// Applies the values an animation ends with, without playing it
        /// </summary>
        public static void ApplyEnd(FAVDisplay display, AnimatedVector animatedVector, string id)
        {
            foreach (var (animationID, animation) in animatedVector.Animations)
                if (animationID == id) new AnimationTrack(display, animatedVector, animation).Apply(1f);
        }

        private static float GetDefault(string id) => DefaultAttributeValues.TryGetValue(id, out var value) ? value : 0f;

        private static float? GetValue(AVKeyframe? keyframe, string id)
            => keyframe?.attributes?.LastOrDefault(a => a.id == id).value as float?;

        /// <summary>
        /// One animation and the paths it moves
        /// </summary>
        private class AnimationTrack
        {
            private readonly FAVDisplay _display;
            private readonly AVAnimation _animation;
            private readonly string[] _attributes;
            private readonly List<(AVPathAnimationOverride path, float[] startValues)> _paths = new();

            public AnimationTrack(FAVDisplay display, AnimatedVector animatedVector, AVAnimation animation)
            {
                _display = display;
                _animation = animation;

                // Everything else is left to other animations
                _attributes = animation.Keyframes.Where(x => x.attributes != null).SelectMany(x => x.attributes).Select(x => x.id).Distinct().ToArray();

                foreach (int id in animation.AffectedPathIDs.Distinct())
                {
                    if (id < 0 || id >= animatedVector.Paths.Count) continue;
                    display.GetOrCreatePathOverride(id, out AVPathAnimationOverride path);
                    _paths.Add((path, _attributes.Select(path.Get).ToArray()));
                }
            }

            /// <param name="time">Can exceed 1, the values overshoot then</param>
            /// <param name="keyframeEasing">Is applied between the keyframes, instead of to the whole animation</param>
            public void Apply(float time, Func<float, float>? keyframeEasing = null)
            {
                var (from, to) = FindInterpolationNeighbors(_animation.Keyframes, time);
                float t = RMath.Remap(time, from?.time ?? 0, to?.time ?? 0, 0, 1);
                if (keyframeEasing != null) t = keyframeEasing(t);

                bool startsFromCurrent = _animation.StartFromCurrent && (from == null || from.time <= 0);

                for (int i = 0; i < _attributes.Length; i++)
                {
                    string attribute = _attributes[i];
                    float fromValue = GetValue(from, attribute) ?? GetDefault(attribute);
                    float toValue = GetValue(to, attribute) ?? GetDefault(attribute);

                    foreach (var (path, startValues) in _paths)
                        path.Set(attribute, RMath.Lerp(startsFromCurrent ? startValues[i] : fromValue, toValue, t));
                }

                foreach (var (path, _) in _paths)
                {
                    if (_animation.UseObjectAnchor) path.UseObjectAnchor = true;
                    if (_animation.UseObjectSizeTranslation) path.UseObjectSizeTranslation = true;
                }

                _display.Invalidate(Objects.UIObject.Invalidation.SurfaceDirty);
            }
        }

        private static (AVKeyframe? from, AVKeyframe? to) FindInterpolationNeighbors(List<AVKeyframe> keyframes, float currentTime)
        {
            float fromBiggestTime = float.NegativeInfinity;
            float toLowestTime = float.PositiveInfinity;

            AVKeyframe? lastFromKeyframe = null;
            AVKeyframe? fromKeyframe = null;
            AVKeyframe? toKeyframe = null;

            // Find the current two closest keyframes which currentTime is inbetween
            foreach (var keyframe in keyframes)
            {
                if (keyframe.time <= currentTime && keyframe.time >= fromBiggestTime)
                {
                    lastFromKeyframe = fromKeyframe;
                    fromBiggestTime = keyframe.time;
                    fromKeyframe = keyframe;
                }
                else if (keyframe.time > currentTime && keyframe.time < toLowestTime)
                {
                    toLowestTime = keyframe.time;
                    toKeyframe = keyframe;
                }
            }

            // If the currentTime is past the last keyframe, treat as if the time was still in between the last two keyframes to allow for extrapolation
            if (toKeyframe == null && fromKeyframe != null && keyframes.IndexOf(fromKeyframe) == (keyframes.Count - 1))
            {
                toKeyframe = fromKeyframe;
                fromKeyframe = lastFromKeyframe;
            }

            return (fromKeyframe, toKeyframe);
        }
    }
}