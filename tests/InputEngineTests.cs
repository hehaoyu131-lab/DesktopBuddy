using System;
using DesktopBuddy;

internal static class InputEngineTests
{
    private static double now;
    private static int checks;
    private static MotionEngine NewEngine() { now = 0; return new MotionEngine(delegate { return now; }); }
    private static MotionSnapshot Frame(MotionEngine e, double dt) { now += dt; return e.Snapshot(now, (float)dt, false); }
    private static void Require(bool condition, string message)
    {
        checks++;
        if (!condition) throw new Exception(message);
    }

    public static int Main()
    {
        try
        {
            MotionEngine e = NewEngine();
            MotionSnapshot s = Frame(e, 0.05);
            Require(s.LeftTap == 0 && s.RightTap == 0, "Idle must never type without an event.");
            e.KeyPulse();
            s = Frame(e, 0.016);
            Require(s.LeftTap > 0.5 && s.RightTap == 0, "A key must visibly respond in the first 16 ms frame.");
            s = Frame(e, 0.012);
            Require(s.LeftTap > 0.98 && s.RightTap == 0, "Single key must visibly strike one hand.");
            s = Frame(e, 0.104);
            Require(s.LeftTap > 0 && s.LeftTap < 0.02, "The hand must slow down gently before reaching rest.");
            s = Frame(e, 0.15);
            Require(s.LeftTap == 0 && s.RightTap == 0, "Single key must settle without queued phantom taps.");

            e = NewEngine();
            float leftMax = 0, rightMax = 0, leftMin = 1, rightMin = 1;
            for (int i = 0; i < 1500; i++)
            {
                e.KeyPulse();
                s = Frame(e, 0.001);
                if (i > 300)
                {
                    leftMax = Math.Max(leftMax, s.LeftTap); rightMax = Math.Max(rightMax, s.RightTap);
                    leftMin = Math.Min(leftMin, s.LeftTap); rightMin = Math.Min(rightMin, s.RightTap);
                }
            }
            Require(leftMax > 0.95 && rightMax > 0.95 && leftMin < 0.05 && rightMin < 0.05,
                "1000 events/second must still produce complete visible hand cycles.");
            for (int i = 0; i < 60; i++) s = Frame(e, 1.0 / 60);
            Require(s.LeftTap == 0 && s.RightTap == 0, "Fast typing must stop after the last pulse.");

            e = NewEngine();
            for (int i = 0; i < 60; i++)
            {
                e.MouseMove(8, -4);
                e.KeyPulse();
                s = Frame(e, 1.0 / 60);
            }
            Require(s.MouseBlend > 0.99 && s.MouseX > 0.2 && s.MouseY < -0.1,
                "Mouse movement must move the mouse hand.");
            Require(s.RightTap < 0.01, "Simultaneous input must keep the right hand at the mouse.");
            float leftDuringMouse = 0;
            for (int i = 0; i < 10; i++) { e.MouseMove(2, 1); e.KeyPulse(); s = Frame(e, 0.016); leftDuringMouse = Math.Max(leftDuringMouse, s.LeftTap); }
            Require(leftDuringMouse > 0.8, "Simultaneous input must preserve left-hand typing.");
            for (int i = 0; i < 180; i++) s = Frame(e, 1.0 / 60);
            Require(s.LeftTap == 0 && s.RightTap == 0 && s.MouseBlend == 0 && s.MouseX == 0 && s.MouseY == 0,
                "Stopped mouse activity must settle exactly to neutral.");

            e.MouseButton(0); s = Frame(e, 0.06);
            Require(s.LeftClick > 0.7 && s.RightClick == 0, "Left click must have distinct feedback.");
            e.MouseButton(1); s = Frame(e, 0.06);
            Require(s.RightClick > 0.7, "Right click must have distinct feedback.");
            e.MouseWheel(-120); s = Frame(e, 0.07);
            Require(s.Wheel < -0.7, "Wheel direction must survive as a transient pose.");

            // A second click during recovery must not teleport the hand to its neutral pose.
            e = NewEngine();
            e.MouseButton(0); s = Frame(e, 0.016);
            Require(s.LeftClick > 0.5, "Left click must react promptly in the first display frame.");
            s = Frame(e, 0.075);
            float previous = s.LeftClick;
            Require(previous > 0.25 && previous < 0.9, "The click must be in recovery for the retrigger check.");
            e.MouseButton(0);
            s = e.Snapshot(now, 0, false);
            Require(Math.Abs(s.LeftClick - previous) < 0.00001,
                "Repeated left click must start exactly from the current pose.");
            s = Frame(e, 0.016);
            Require(s.LeftClick > previous && s.LeftClick <= 1, "The next click must press again without overshoot.");
            s = Frame(e, 0.2);
            Require(s.LeftClick == 0, "Repeated clicks must settle without queued extra clicks.");

            e.MouseButton(1); s = Frame(e, 0.09);
            previous = s.RightClick;
            e.MouseButton(1); s = e.Snapshot(now, 0, false);
            Require(Math.Abs(s.RightClick - previous) < 0.00001,
                "Repeated right click must also retain its current pose.");
            s = Frame(e, 0.24);
            Require(s.RightClick == 0, "Right click recovery must finish promptly.");

            e.MouseWheel(120); s = Frame(e, 0.08);
            previous = s.Wheel;
            Require(previous > 0.5, "Wheel reversal must begin from an active positive pose.");
            e.MouseWheel(-120); s = e.Snapshot(now, 0, false);
            Require(Math.Abs(s.Wheel - previous) < 0.00001,
                "A reversed wheel must not instantly flip the hand pose.");
            s = Frame(e, 0.016);
            Require(s.Wheel < previous && s.Wheel > -1,
                "The reversed wheel must already be moving toward the new direction next frame.");
            s = Frame(e, 0.016);
            Require(s.Wheel < -0.95, "Wheel reversal must reach its new press direction within 32 ms.");
            s = Frame(e, 0.24);
            Require(s.Wheel == 0, "Wheel reversal must not leave lingering movement.");

            // Stress bursts may overlap but must remain bounded, continuous at each event, and finite.
            e = NewEngine();
            for (int i = 0; i < 250; i++)
            {
                MotionSnapshot before = e.Snapshot(now, 0, false);
                e.MouseButton(0); e.MouseButton(1); e.MouseWheel((i & 1) == 0 ? 120 : -120);
                s = e.Snapshot(now, 0, false);
                Require(Math.Abs(s.LeftClick - before.LeftClick) < 0.00001 &&
                    Math.Abs(s.RightClick - before.RightClick) < 0.00001 && Math.Abs(s.Wheel - before.Wheel) < 0.00001,
                    "Burst event must retain the current pose at retrigger " + i + ".");
                s = Frame(e, 0.007);
                Require(s.LeftClick >= 0 && s.LeftClick <= 1 && s.RightClick >= 0 && s.RightClick <= 1 &&
                    s.Wheel >= -1 && s.Wheel <= 1,
                    "Burst poses must stay finite and bounded at frame " + i + ".");
            }
            s = Frame(e, 0.25);
            Require(s.LeftClick == 0 && s.RightClick == 0 && s.Wheel == 0,
                "A long input burst must not accumulate a playback queue.");

            e.KeyPulse(); e.MouseMove(99, 99);
            s = e.Snapshot(now, 0.016f, true);
            Require(s.Paused && s.Breath == 0 && !s.Blink && s.LeftTap == 0 && s.RightTap == 0 && s.MouseBlend == 0 && s.MouseX == 0 && s.MouseY == 0 && s.LeftClick == 0 && s.RightClick == 0 && s.Wheel == 0,
                "Pause must be fully static and clear residual state.");
            s = Frame(e, 0.016);
            Require(s.LeftTap == 0 && s.RightTap == 0 && s.MouseBlend == 0 && s.LeftClick == 0 && s.RightClick == 0 && s.Wheel == 0,
                "Resume without fresh input must never replay old events.");
            Console.WriteLine("PASS: " + checks + " motion-engine assertions.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine("FAIL: " + error.Message); return 1; }
    }
}
