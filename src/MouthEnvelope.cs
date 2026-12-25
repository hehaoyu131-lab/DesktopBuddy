using System;

namespace DesktopBuddy
{
    // Accepts only a current normalized level. No samples or audio history are
    // stored. The gate rejects short impulses, but is not a speech recognizer.
    public sealed class MouthEnvelope
    {
        const float OnsetSeconds = .030f, HoldSeconds = .050f;
        const float CloseSeconds = .250f, MaximumOpen = .72f;
        float opening, pendingSeconds, quietSeconds, lastVoiceTarget;
        int pendingObservations;
        bool active;

        public float Step(float level, float dt, bool enabled, float threshold)
        {
            if (!enabled || !Finite(level) || !Finite(dt) || !Finite(threshold)
                || level < 0 || dt < 0 || threshold <= 0)
            {
                Reset();
                return 0;
            }
            if (dt == 0) return opening;
            // A stalled UI callback must not create a large visual jump or count
            // an arbitrarily long interval as evidence of microphone activity.
            dt = Math.Min(dt, .1f);
            level = Math.Min(level, 1);
            threshold = Math.Max(.004f, Math.Min(.060f, threshold));
            float closeThreshold = threshold * .62f;

            if (!active)
            {
                if (level < threshold)
                {
                    pendingSeconds = 0;
                    pendingObservations = 0;
                    return 0;
                }
                float before = pendingSeconds;
                pendingSeconds = Math.Min(OnsetSeconds, pendingSeconds + dt);
                pendingObservations = Math.Min(2, pendingObservations + 1);
                if (pendingSeconds < OnsetSeconds || pendingObservations < 2) return 0;
                active = true;
                quietSeconds = 0;
                // Spend only the portion of this observation after qualification
                // on opening the mouth, so lower frame rates do not jump it open.
                dt = Math.Max(0, dt - Math.Max(0, OnsetSeconds - before));
            }

            if (level >= closeThreshold)
            {
                quietSeconds = 0;
                float aboveFloor = Math.Max(0, level - closeThreshold);
                lastVoiceTarget = .13f + .59f * (1 - (float)Math.Exp(-aboveFloor / (threshold * 2.8f)));
                lastVoiceTarget = Math.Min(MaximumOpen, lastVoiceTarget);
                opening = Follow(opening, lastVoiceTarget, lastVoiceTarget > opening ? .026f : .055f, dt);
            }
            else
            {
                float before = quietSeconds;
                quietSeconds += dt;
                if (quietSeconds >= CloseSeconds)
                {
                    Reset();
                    return 0;
                }
                // A very short gap between syllables holds the existing pose;
                // thereafter release towards a completely closed mouth.
                float releaseTime = Math.Max(0, quietSeconds - Math.Max(before, HoldSeconds));
                opening = Follow(opening, 0, .040f, releaseTime);
                if (opening < .003f && quietSeconds > HoldSeconds) opening = 0;
            }
            return Math.Max(0, Math.Min(MaximumOpen, opening));
        }

        public void Reset()
        {
            opening = pendingSeconds = quietSeconds = lastVoiceTarget = 0;
            pendingObservations = 0;
            active = false;
        }

        static float Follow(float value, float target, float seconds, float dt)
        {
            return value + (target - value) * (1 - (float)Math.Exp(-dt / seconds));
        }

        static bool Finite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
