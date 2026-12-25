using System;
using System.Reflection;
using DesktopBuddy;

internal static class VoiceActivityTests
{
    const float Frame = .020f, Sensitivity = .6f;
    static int scenarios, assertions, failures;
    static void Check(bool ok, string message)
    {
        assertions++;
        if (!ok) throw new Exception(message);
    }
    static void Safe(VoiceActivityController v, float mouth)
    {
        foreach (float number in new float[] {mouth,v.NoiseFloor,v.OnThreshold,v.SpeechReference,v.NormalizedLevel,v.CalibrationRemaining})
            Check(!float.IsNaN(number) && !float.IsInfinity(number) && number >= 0, "All exposed values must be finite and nonnegative.");
        Check(mouth <= .720001f && v.NormalizedLevel <= 1.000001f, "Keep the existing modest mouth limit.");
        Check(v.Activity >= 0 && v.Activity <= 3, "Bounded activity label.");
    }
    static float Advance(VoiceActivityController v, float rms, float seconds)
    {
        return Advance(v, rms, seconds, Frame, Sensitivity);
    }
    static float Advance(VoiceActivityController v, float rms, float seconds, float cadence, float sensitivity)
    {
        int count = Math.Max(1, (int)Math.Ceiling(seconds / cadence));
        float result = 0;
        for (int i = 0; i < count; i++)
        {
            result = v.Step(rms, seconds / count, true, sensitivity);
            Safe(v, result);
        }
        return result;
    }
    static VoiceActivityController Calibrated(float floor)
    {
        var v = new VoiceActivityController();
        v.BeginNoiseCalibration();
        Check(v.IsCalibrating && v.CalibrationRemaining == 2, "Calibration clearly starts at two seconds.");
        Advance(v, floor, 2.04f);
        Check(!v.IsCalibrating && v.CalibrationRemaining == 0, "Calibration completes in two seconds of real samples.");
        return v;
    }
    static void DefaultLowLevelRange()
    {
        var soft = new VoiceActivityController();
        var normal = new VoiceActivityController();
        var louder = new VoiceActivityController();
        Check(soft.OnThreshold < .0008f && soft.OnThreshold > .00022f, "Default gate passes quiet voice while excluding small ambient changes.");
        float a = Advance(soft, .0008f, .22f);
        float b = Advance(normal, .0025f, .22f);
        float c = Advance(louder, .005f, .22f);
        Check(a > .10f && a < .36f, "Quiet speech must visibly move the existing mouth.");
        Check(b > a + .15f && b > .38f && b < .65f, "Normal speech uses a distinct broad middle range.");
        Check(c > b + .10f && c <= .72f, "Slightly louder speech has more range without excessive opening.");
        Check(soft.Activity == 1 && normal.Activity == 2 && louder.Activity == 3, "Informational level labels distinguish quiet, normal and stronger speech.");
        Console.WriteLine("  Low RMS mouth values: " + a.ToString("F3") + ", " + b.ToString("F3") + ", " + c.ToString("F3"));
    }
    static void ContinuousNotThreePoses()
    {
        float previous = 0;
        for (int i = 0; i < 18; i++)
        {
            var v = new VoiceActivityController();
            float value = Advance(v, .00060f + i * .00018f, .20f);
            Check(value > previous + .002f, "Small volume differences must produce continuous distinct mouth poses.");
            previous = value;
        }
    }
    static void OnsetAndShortClicks()
    {
        foreach (float cadence in new float[] {.010f, Frame, 1f / 30f})
        {
            var v = new VoiceActivityController();
            float elapsed = 0, mouth = 0;
            while (elapsed < .075f && mouth < .03f)
            {
                mouth = v.Step(.0025f, cadence, true, Sensitivity);
                elapsed += cadence;
                if (elapsed < .039f) Check(mouth == 0, "Very brief sound must not open.");
            }
            Check(mouth >= .03f && elapsed <= .071f, "Sustained voice visibly starts within 70 ms at supported sample cadences.");
        }
        var clicks = new VoiceActivityController();
        for (int i = 0; i < 100; i++)
        {
            Check(clicks.Step(.20f, Frame, true, Sensitivity) == 0, "A single 20 ms click is rejected.");
            Check(clicks.Step(.00015f, .04f, true, Sensitivity) == 0, "Click cannot create delayed mouth motion.");
        }
    }
    static void NoiseAndOutlierCalibration()
    {
        var clean = Calibrated(.00015f);
        var outliers = new VoiceActivityController();
        outliers.BeginNoiseCalibration();
        for (int i = 0; i < 101; i++)
        {
            float rms = i % 10 == 0 ? .30f : .00015f;
            Check(outliers.Step(rms, Frame, true, Sensitivity) == 0, "Calibration keeps the mouth closed, including click outliers.");
        }
        Check(Math.Abs(clean.NoiseFloor - outliers.NoiseFloor) < .00001f, "Isolated loud calibration clicks cannot inflate the noise floor.");
        for (int i = 0; i < 350; i++)
            Check(clean.Step(i % 3 == 0 ? .00023f : .00013f, Frame, true, Sensitivity) == 0,
                "Small background noise fluctuations stay closed.");
        Check(Advance(clean, .0008f, .20f) > .1f, "Quiet voice still passes after ambient noise exposure.");
    }
    static void QuietProfileNeverLearnsGatedVoice()
    {
        var v = Calibrated(.00015f);
        float floor = v.NoiseFloor;
        Advance(v, .0008f, 10);
        Check(v.NoiseFloor == floor, "Gated quiet speech must never be learned as ambient noise.");
        float before = v.SpeechReference;
        Advance(v, .004f, 5);
        Check(v.NoiseFloor == floor, "Normal speech cannot raise the noise gate.");
        Check(v.SpeechReference > before, "Actual gated speech adapts the ordinary speech reference.");
        float reference = v.SpeechReference;
        Advance(v, .00015f, 2);
        Check(v.SpeechReference == reference, "Ambient noise cannot train the speech reference.");
    }
    static void DifferentMicrophoneGains()
    {
        float expected = Advance(Calibrated(.00015f), .0025f, .25f);
        foreach (float gain in new float[] {.10f, .25f, 2, 8, 16})
        {
            var v = Calibrated(.00015f * gain);
            float value = Advance(v, .0025f * gain, .25f);
            Check(Math.Abs(value - expected) < .05f, "Calibration normalizes the same ordinary voice across microphone gain levels.");
            v.ResetActivity();
            Check(Advance(v, .0008f * gain, .20f) > .1f, "Quiet speech remains available at this gain.");
        }
    }
    static void DigitallySilentCalibration()
    {
        foreach (float residual in new float[] {0, .000001f, .000004f})
        {
            var soft = Calibrated(residual);
            var normal = Calibrated(residual);
            Check(soft.SpeechReference > .001f, "Digital silence cannot imply an enormous speech gain.");
            float quietPose = Advance(soft, .0008f, .3f);
            float normalPose = Advance(normal, .0025f, .3f);
            Check(quietPose > .1f && normalPose > quietPose + .15f && normalPose < .65f,
                "Quiet and ordinary voice remain distinct after digitally silent calibration.");
            var residue = Calibrated(residual);
            Check(Advance(residue, 1f / 32768f, 1) == 0, "One-LSB residue is not speech.");
            Advance(residue, .0025f, .3f);
            Check(Advance(residue, 1f / 32768f, .35f) == 0 && residue.Activity == 0,
                "One-LSB residue after speech must not hold the gate open forever.");
        }
    }
    static void InitialSpeechGainAcquisition()
    {
        // A noise-suppressed input has no usable ambient clue about its gain.
        var highGain = Calibrated(0);
        float previous = 0;
        for (int i = 0; i < 70; i++)
        {
            float value = highGain.Step(.08f, Frame, true, Sensitivity);
            Safe(highGain, value);
            if (i > 4) Check(Math.Abs(value - previous) < .13f, "Initial scale acquisition stays visually smooth.");
            previous = value;
        }
        Check(previous > .38f && previous < .62f, "A much stronger unknown microphone reaches ordinary range within about a second.");
        Check(highGain.SpeechReference > .06f, "Real gated speech acquires the stronger microphone scale.");

        // Preserve a prior device profile through digital silence, then acquire
        // an unrelated much quieter replacement from its actual speech.
        var replacement = Calibrated(.0015f);
        replacement.BeginNoiseCalibration();
        Advance(replacement, 0, 2.04f);
        float lowPose = Advance(replacement, .00008f, 1.5f);
        Check(lowPose > .3f && lowPose < .65f, "A grossly overestimated reference adapts to real low-gain speech.");
        Check(replacement.SpeechReference < .00020f, "Initial acquisition is not stuck on a stale high-gain profile.");

        var protectedScale = Calibrated(0);
        Advance(protectedScale, .0025f, .16f);
        protectedScale.Step(.30f, Frame, true, Sensitivity);
        float afterClick = Advance(protectedScale, .0025f, .4f);
        Check(afterClick > .4f && afterClick < .62f, "A single loud click during initial speech cannot establish a grossly wrong gain.");
    }
    static void GapsAndSmoothClosure()
    {
        var v = new VoiceActivityController();
        float initial = Advance(v, .0025f, .2f);
        float held = Advance(v, .00015f, .075f);
        Check(Math.Abs(initial - held) < .00001f, "A brief syllable gap holds the mouth instead of chattering.");
        float previous = held;
        for (int i = 0; i < 14; i++)
        {
            float current = v.Step(.00015f, Frame, true, Sensitivity);
            Check(current <= previous + .000001f, "Quiet release is monotonic.");
            Check(previous - current < .22f, "Release has no abrupt gain jump.");
            previous = current;
        }
        Check(previous == 0 && v.NormalizedLevel == 0 && v.Activity == 0, "Mouth is completely closed by 350 ms of quiet.");
        Check(Advance(v, .00015f, 2) == 0, "A pause cannot leave a floating open mouth.");
    }
    static void HysteresisAndStableVoice()
    {
        var v = new VoiceActivityController();
        Advance(v, .0025f, .2f);
        for (int i = 0; i < 100; i++)
            Check(v.Step(v.OnThreshold * (i % 2 == 0 ? .84f : 1.02f), Frame, true, Sensitivity) > .015f,
                "Near-threshold syllables do not oscillate between open and closed.");
        var steady = new VoiceActivityController();
        float value = Advance(steady, .0025f, 1);
        for (int i = 0; i < 500; i++)
            Check(Math.Abs(steady.Step(.0025f, Frame, true, Sensitivity) - value) < .00001f,
                "A constant ordinary voice does not invent oscillation.");
    }
    static void SustainedNoiseInsideHysteresisBand()
    {
        var v = Calibrated(.00015f);
        float threshold = v.OnThreshold;
        Check(Advance(v, .0025f, .3f) > .3f, "Begin from an ordinary speaking pose.");
        float floor = v.NoiseFloor;
        float result = Advance(v, threshold * .80f, .60f);
        Check(result == 0 && v.Activity == 0,
            "Constant sub-onset background must close within 600 ms even if it is inside the hysteresis band.");
        Check(Advance(v, threshold * .80f, 2) == 0,
            "In-band background cannot reopen the mouth or create an oscillation.");
        Check(v.NoiseFloor == floor, "In-band background is not learned into the ambient noise profile.");
    }
    static void ResetDisableCalibrationAbort()
    {
        var v = Calibrated(.0012f);
        Advance(v, .025f, .3f);
        float floor = v.NoiseFloor, reference = v.SpeechReference;
        v.ResetActivity();
        Check(v.NormalizedLevel == 0 && v.Activity == 0, "Reset closes immediately.");
        Check(v.NoiseFloor == floor && v.SpeechReference == reference, "Reset preserves the learned device scale.");
        v.BeginNoiseCalibration();
        Advance(v, .0001f, .5f);
        Check(v.Step(.1f, Frame, false, Sensitivity) == 0, "Disable immediately closes.");
        Check(!v.IsCalibrating && v.CalibrationRemaining == 0, "Disable aborts calibration.");
        Check(v.NoiseFloor == floor && v.SpeechReference == reference, "Aborted calibration does not replace the profile.");
        Check(v.Step(.025f, Frame, true, Sensitivity) == 0, "Re-enable requires fresh voice evidence.");
    }
    static void FiniteInputsAndTime()
    {
        foreach (float invalid in new float[] {float.NaN,float.PositiveInfinity,float.NegativeInfinity,-1})
        {
            var v = new VoiceActivityController();
            Advance(v, .005f, .2f);
            Check(v.Step(invalid, Frame, true, Sensitivity) == 0, "Invalid RMS closes safely.");
            Advance(v, .005f, .2f);
            Check(v.Step(.005f, invalid, true, Sensitivity) == 0, "Invalid dt closes safely.");
            if (invalid != -1)
            {
                Advance(v, .005f, .2f);
                Check(v.Step(.005f, Frame, true, invalid) == 0, "Nonfinite sensitivity closes safely.");
            }
            Safe(v, 0);
        }
        var held = new VoiceActivityController();
        float mouth = Advance(held, .0025f, .2f);
        Check(held.Step(0, 0, true, Sensitivity) == mouth, "Zero time must not animate or learn.");
        Check(held.Step(.005f, 0, false, Sensitivity) == 0, "Disable wins even with zero time.");
        Safe(held, held.Step(float.MaxValue, float.MaxValue, true, float.MaxValue));
        Safe(held, held.Step(float.MaxValue, .1f, true, -100));
    }
    static void SensitivityAndGradualGain()
    {
        var low = new VoiceActivityController();
        var high = new VoiceActivityController();
        Advance(low, .00015f, 1, Frame, 0);
        Advance(high, .00015f, 1, Frame, 1);
        float atLow = Advance(low, .0004f, .3f, Frame, 0);
        float atHigh = Advance(high, .0004f, .3f, Frame, 1);
        Check(atLow == 0 && atHigh > .04f, "Sensitivity genuinely admits softer sounds, rather than just relabeling the meter.");
        var v = new VoiceActivityController();
        float previous = Advance(v, .0025f, .3f);
        for (int i = 0; i < 30; i++)
        {
            float value = v.Step(.0025f, Frame, true, 1);
            Check(Math.Abs(value - previous) < .04f, "Sensitivity change cannot snap the mouth to a new pose.");
            previous = value;
        }
    }
    static void BoundedAmplitudeStateOnly()
    {
        var v = new VoiceActivityController();
        foreach (FieldInfo f in typeof(VoiceActivityController).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (f.FieldType == typeof(float[]))
            {
                float[] values = (float[])f.GetValue(v);
                Check(values.Length <= 128, "Only a bounded amplitude distribution is retained.");
            }
            else Check(f.FieldType == typeof(float) || f.FieldType == typeof(int) || f.FieldType == typeof(bool),
                "No audio sample arrays, strings, timestamps, or unbounded event lists in controller state.");
        }
    }
    static void Run(string name, Action test)
    {
        scenarios++;
        try { test(); Console.WriteLine("PASS: " + name); }
        catch (Exception e) { failures++; Console.WriteLine("FAIL: " + name + ": " + e.Message); }
    }
    static int Main()
    {
        Run("Low-level soft, normal, louder range", DefaultLowLevelRange);
        Run("Continuous poses, not three frames", ContinuousNotThreePoses);
        Run("Voice onset and isolated clicks", OnsetAndShortClicks);
        Run("Ambient noise and robust calibration", NoiseAndOutlierCalibration);
        Run("Separate noise and speech learning", QuietProfileNeverLearnsGatedVoice);
        Run("Different microphone gains", DifferentMicrophoneGains);
        Run("Digital silence and tiny residues", DigitallySilentCalibration);
        Run("Initial scale from genuine gated levels", InitialSpeechGainAcquisition);
        Run("Syllable gaps and complete release", GapsAndSmoothClosure);
        Run("Hysteresis and sustained voice", HysteresisAndStableVoice);
        Run("Bounded in-band noise continuation", SustainedNoiseInsideHysteresisBand);
        Run("Reset, disable and calibration abort", ResetDisableCalibrationAbort);
        Run("Finite values and elapsed time", FiniteInputsAndTime);
        Run("Sensitivity and smooth gain", SensitivityAndGradualGain);
        Run("Bounded amplitude state only", BoundedAmplitudeStateOnly);
        Console.WriteLine(scenarios + " scenarios, " + assertions + " assertions, " + failures + " failures.");
        return failures == 0 ? 0 : 1;
    }
}
