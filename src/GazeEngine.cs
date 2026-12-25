using System;

namespace DesktopBuddy
{
    public sealed class GazeSnapshot
    {
        public float EyeX, EyeY, HeadX, HeadY, HairX, HairY;
    }

    // Keeps only the latest dimensionless target and current pose values.
    // A stationary pointer remains a valid target; inactivity is not tracking loss.
    public sealed class GazeEngine
    {
        float targetX, targetY, sampledX, sampledY, eyeX, eyeY, headX, headY, hairX, hairY;
        bool hasTarget;

        public void SetTarget(float x, float y, bool valid)
        {
            hasTarget = valid && Finite(x) && Finite(y);
            // Keep the real direction even outside the near-face range. Clamping
            // axes separately loses the angle and makes a diagonal stare too wide.
            targetX = hasTarget ? x : 0;
            targetY = hasTarget ? y : 0;
        }

        public GazeSnapshot Step(float dt, bool paused)
        {
            if (!Finite(dt) || dt < 0) dt = 0;
            dt = Math.Min(dt, .1f);
            bool tracking = hasTarget && !paused;
            if (tracking)
            {
                // Same-frame response is retained. Naturalness comes from how much
                // each part moves, not from making the head chase an older target.
                if (dt > 0)
                {
                    if (Math.Abs((double)targetX-sampledX) > .003) sampledX=targetX;
                    if (Math.Abs((double)targetY-sampledY) > .003) sampledY=targetY;
                    // Linear small glances, then a smooth shoulder into the eye's
                    // elliptical aperture. No hard corner or diagonal over-travel.
                    double radius=Math.Sqrt((double)sampledX*sampledX+(double)sampledY*sampledY);
                    double reach=radius<=.7 ? radius : .7+.3*(1-Math.Exp(-(radius-.7)/.3));
                    double scale=radius>0 ? reach/radius : 0;
                    eyeX=(float)(sampledX*scale);
                    eyeY=(float)(sampledY*scale);
                    // Small glances are led by the eyes; the rigid head contributes
                    // progressively more for wider glances. Nods remain shallower.
                    float headGain=.45f+.55f*(eyeX*eyeX+eyeY*eyeY);
                    headX=hairX=eyeX*headGain;
                    headY=hairY=eyeY*headGain*.82f;
                }
                return new GazeSnapshot { EyeX=eyeX, EyeY=eyeY, HeadX=headX, HeadY=headY, HairX=hairX, HairY=hairY };
            }
            // Only tracking loss or an explicit pause uses a gentle return to rest.
            int steps = Math.Max(1, (int)Math.Ceiling(dt / .008f));
            float step = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                eyeX = Follow(eyeX, 0, 2.4f, 9, step);
                eyeY = Follow(eyeY, 0, 2.4f, 9, step);
                // Go home directly: following the stronger eye pose here would
                // initially push a small head turn OUTWARD on tracking loss.
                headX = Follow(headX, 0, 1.9f, 3.2f, step);
                headY = Follow(headY, 0, 1.9f, 3.2f, step);
                hairX = headX;
                hairY = headY;
            }
            return new GazeSnapshot { EyeX=eyeX, EyeY=eyeY, HeadX=headX, HeadY=headY, HairX=hairX, HairY=hairY };
        }

        public void Reset()
        {
            targetX = targetY = sampledX = sampledY = eyeX = eyeY = headX = headY = hairX = hairY = 0;
            hasTarget = false;
        }

        static float Follow(float value, float goal, float rate, float speed, float dt)
        {
            float delta = (goal - value) * (1 - (float)Math.Exp(-rate * dt));
            float limit = speed * dt;
            return Limit(value + Math.Max(-limit, Math.Min(limit, delta)));
        }
        static float Limit(float value) { return Math.Max(-1, Math.Min(1, value)); }
        static bool Finite(float value) { return !Single.IsNaN(value) && !Single.IsInfinity(value); }
    }
}
