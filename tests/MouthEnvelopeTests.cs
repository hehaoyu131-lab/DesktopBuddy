using System;
using System.Reflection;
using DesktopBuddy;

// Tests the public API using synthetic levels, without accessing a microphone.
// The thresholds and timings express visible behavior, not the implementation.
internal static class MouthEnvelopeTests
{
    const float Frame = 1f / 60f, Threshold = .015f;
    static int checks, scenarios, failures;
    static void Require(bool value, string message)
    {
        checks++;
        if (!value) throw new Exception(message);
    }
    static void Safe(float value)
    {
        Require(!float.IsNaN(value) && !float.IsInfinity(value) && value >= 0 && value <= .720001f,
            "Mouth must remain finite and modestly bounded.");
    }
    static float Advance(MouthEnvelope e, float level, float seconds, float cadence)
    {
        int count = (int)Math.Ceiling(seconds / cadence);
        float result = 0;
        for (int i = 0; i < count; i++)
        {
            result = e.Step(level, seconds / count, true, Threshold);
            Safe(result);
        }
        return result;
    }
    static void QuietAtRest()
    {
        var e = new MouthEnvelope();
        for (int i = 0; i < 300; i++)
            Require(e.Step(i % 2 == 0 ? 0 : .014f, Frame, true, Threshold) == 0,
                "Silence and sub-threshold ambient noise must stay exactly closed.");
    }
    static void QuickOnset()
    {
        foreach (float cadence in new float[] {1f / 120f, Frame, .020f})
        {
            var e = new MouthEnvelope();
            float elapsed = 0, result = 0;
            while (elapsed < .025f)
            {
                result = e.Step(.08f, cadence, true, Threshold);
                elapsed += cadence;
                if (elapsed < .029f) Require(result == 0, "A brief impulse cannot qualify as speech.");
            }
            while (elapsed < .060f && result < .04f)
            {
                result = e.Step(.08f, cadence, true, Threshold);
                elapsed += cadence;
            }
            Require(result >= .04f && elapsed <= .061f, "Sustained voice must visibly open within 60 ms.");
            Require(result < .72f, "Speech onset remains a smooth partial opening.");
        }
    }
    static void RejectTransientClicks()
    {
        var e = new MouthEnvelope();
        foreach (float duration in new float[] {.005f, .010f, .020f, .100f})
        {
            Require(e.Step(1, duration, true, Threshold) == 0,
                "One isolated observation, even a loud one, cannot open the mouth.");
            Require(e.Step(0, .05f, true, Threshold) == 0, "A click has no delayed opening.");
        }
        for (int i = 0; i < 150; i++)
        {
            Require(e.Step(.9f, .010f, true, Threshold) == 0, "Repeated separated clicks stay closed.");
            Require(e.Step(0, .035f, true, Threshold) == 0, "Each quiet gap cancels pending onset.");
        }
    }
    static void HysteresisAndNoChatter()
    {
        var e = new MouthEnvelope();
        Require(Advance(e, .06f, .2f, Frame) > .3f, "Establish speaking pose.");
        for (int i = 0; i < 120; i++)
        {
            float value = e.Step(i % 2 == 0 ? Threshold * .82f : Threshold * 1.05f, Frame, true, Threshold);
            Safe(value);
            Require(value > .1f, "Small level changes near onset threshold do not chatter open and closed.");
        }
    }
    static void ReleaseAndDisconnectedSource()
    {
        foreach (float cadence in new float[] {1f / 120f, Frame, 1f / 30f})
        {
            var e = new MouthEnvelope();
            float start = Advance(e, 1, .4f, cadence);
            float held = Advance(e, 0, .035f, cadence);
            Require(Math.Abs(start - held) < .00001f, "A short syllable gap does not snap the mouth shut.");
            float previous = held;
            for (int i = 0; i < (int)Math.Ceiling(.280f / cadence); i++)
            {
                float value = e.Step(0, cadence, true, Threshold);
                Safe(value);
                Require(value <= previous + .000001f, "Silence release must be monotonic.");
                previous = value;
            }
            Require(previous == 0, "Silence or a disconnected level source must close fully by 300 ms.");
            Require(e.Step(0, Frame, true, Threshold) == 0, "Closed mouth stays closed.");
        }
    }
    static void SyllablesFollowRealLevel()
    {
        var e = new MouthEnvelope();
        float low = Advance(e, .025f, .3f, Frame);
        float loud = Advance(e, .12f, .10f, Frame);
        float softer = Advance(e, .022f, .13f, Frame);
        Require(loud > low + .2f && loud > softer + .2f, "Volume changes produce distinct modest mouth shapes.");
        float stable = Advance(e, .022f, .4f, Frame);
        for (int i = 0; i < 240; i++)
            Require(Math.Abs(e.Step(.022f, Frame, true, Threshold) - stable) < .001f,
                "A constant level must not invent a talking animation loop.");
        float peak = Advance(e, 1, .5f, Frame);
        Require(peak <= .72f && peak > .6f, "Even a clipped microphone cannot open excessively wide.");
    }
    static void ImmediateDisableAndReset()
    {
        var e = new MouthEnvelope();
        Advance(e, .2f, .2f, Frame);
        Require(e.Step(.2f, Frame, false, Threshold) == 0, "Disabling immediately closes mouth.");
        Require(e.Step(.2f, Frame, true, Threshold) == 0, "Re-enable requires fresh voice evidence.");
        Advance(e, .2f, .2f, Frame);
        e.Reset();
        Require(e.Step(0, Frame, true, Threshold) == 0, "Reset restores exact silence.");
        Require(e.Step(.2f, Frame, true, Threshold) == 0, "Reset clears pending activity too.");
    }
    static void InvalidInputsAndPausedTime()
    {
        foreach (float invalid in new float[] {float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1})
        {
            var e = new MouthEnvelope();
            Advance(e, .1f, .1f, Frame);
            Require(e.Step(invalid, Frame, true, Threshold) == 0, "Invalid level clears safely.");
            Advance(e, .1f, .1f, Frame);
            Require(e.Step(.1f, invalid, true, Threshold) == 0, "Invalid duration clears safely.");
            Advance(e, .1f, .1f, Frame);
            Require(e.Step(.1f, Frame, true, invalid) == 0, "Invalid threshold clears safely.");
        }
        var held = new MouthEnvelope();
        float value = Advance(held, .1f, .2f, Frame);
        Require(held.Step(0, 0, true, Threshold) == value, "Zero elapsed time preserves current pose.");
        Require(held.Step(.1f, 0, false, Threshold) == 0, "Disable is immediate even without elapsed time.");
        Require(held.Step(.1f, Frame, true, 0) == 0, "Zero threshold cannot enable an always-open mouth.");
    }
    static void FrameCadenceAndSensitivity()
    {
        float baseline = Advance(new MouthEnvelope(), .04f, .12f, 1f / 120f);
        foreach (float cadence in new float[] {Frame, .020f, 1f / 30f})
        {
            float value = Advance(new MouthEnvelope(), .04f, .12f, cadence);
            Require(Math.Abs(value - baseline) < .04f, "Attack timing remains comparable across timer cadences.");
        }
        var sensitive = new MouthEnvelope();
        var resistant = new MouthEnvelope();
        float audible = 0, quiet = 0;
        for (int i = 0; i < 30; i++)
        {
            audible = sensitive.Step(.020f, Frame, true, .004f);
            quiet = resistant.Step(.020f, Frame, true, .060f);
        }
        Require(audible > .3f && quiet == 0, "Sensitivity control must change the noise gate.");
    }
    static void StateContainsNoAudio()
    {
        foreach (FieldInfo field in typeof(MouthEnvelope).GetFields(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance))
            Require(field.FieldType == typeof(float) || field.FieldType == typeof(int) || field.FieldType == typeof(bool),
                "Envelope may retain only scalar animation state, no samples, text, or recordings.");
    }
    static void Run(string name, Action test)
    {
        scenarios++;
        try { test(); Console.WriteLine("PASS: " + name); }
        catch (Exception ex) { failures++; Console.WriteLine("FAIL: " + name + ": " + ex.Message); }
    }
    static int Main()
    {
        Run("Silence and ambient noise", QuietAtRest);
        Run("Quick sustained voice onset", QuickOnset);
        Run("Transient clicks", RejectTransientClicks);
        Run("Threshold hysteresis", HysteresisAndNoChatter);
        Run("Silence and disconnect release", ReleaseAndDisconnectedSource);
        Run("Real syllabic levels without loops", SyllablesFollowRealLevel);
        Run("Disable and reset", ImmediateDisableAndReset);
        Run("Invalid inputs and zero time", InvalidInputsAndPausedTime);
        Run("Timer cadence and sensitivity", FrameCadenceAndSensitivity);
        Run("Scalar state only", StateContainsNoAudio);
        Console.WriteLine(scenarios + " scenarios, " + checks + " assertions, " + failures + " failures.");
        return failures == 0 ? 0 : 1;
    }
}
