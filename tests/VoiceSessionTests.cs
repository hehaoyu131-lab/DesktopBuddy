using System;
using DesktopBuddy;

internal static class VoiceSessionTests
{
    const float Sensitivity = .6f;
    const double Frame = .020;
    static int assertions, scenarios, failures;

    // No native microphone, PCM, recordings, or files are used by these tests.
    sealed class FakeSource : IMicrophoneLevelSource
    {
        public bool Running { get; private set; }
        public string Error { get; private set; }
        public int StartCalls, StopCalls, DisposeCalls, FailuresRemaining;
        public bool FailAlways, Available;
        public float Rms;
        public long Timestamp;
        public FakeSource() { Error = ""; }
        public bool Start()
        {
            StartCalls++;
            Available = false;
            if (FailAlways || FailuresRemaining > 0)
            {
                if (FailuresRemaining > 0) FailuresRemaining--;
                Running = false;
                Error = "Synthetic transient driver failure";
                return false;
            }
            Running = true;
            Error = "";
            return true;
        }
        public void Stop() { StopCalls++; Running = Available = false; }
        public void Dispose() { DisposeCalls++; Stop(); }
        public void Publish(float rms)
        {
            if (!Running) throw new Exception("Publish requires a running fake source.");
            Rms = rms;
            Timestamp++;
            Available = true;
        }
        public void LoseCapture()
        {
            Running = Available = false;
            Error = "Synthetic capture worker stopped";
        }
        public bool TryReadLevel(out float rms, out long timestamp)
        {
            rms = Running && Available ? Rms : 0;
            timestamp = Running && Available ? Timestamp : 0;
            return Running && Available;
        }
    }

    static void Check(bool ok, string message)
    {
        assertions++;
        if (!ok) throw new Exception(message);
    }
    static void Safe(VoiceSession session, float mouth)
    {
        Check(!float.IsNaN(mouth) && !float.IsInfinity(mouth) && mouth >= 0 && mouth <= .720001f, "Mouth must stay finite and within the approved range.");
        Check(session.Level >= 0 && session.Level <= 1, "Meter must remain in range.");
    }
    static float Advance(VoiceSession session, FakeSource source, ref double now, float rms, int frames)
    {
        float mouth = 0;
        for (int i = 0; i < frames; i++)
        {
            now += Frame;
            source.Publish(rms);
            mouth = session.Update(true, now, Sensitivity);
            Safe(session, mouth);
        }
        return mouth;
    }
    static VoiceSession Calibrated(FakeSource source, ref double now)
    {
        var session = new VoiceSession(source);
        session.Synchronize(true, now, Sensitivity, false);
        Check(session.Running && session.IsCalibrating, "First successful start runs an explicit initial calibration.");
        Advance(session, source, ref now, .00015f, 110);
        Check(!session.IsCalibrating && session.HasSample, "Initial quiet calibration completes from fresh samples.");
        return session;
    }

    static void SpeakingWhileSwitchingAwayAndBack()
    {
        var source = new FakeSource(); double now = 0;
        using (var session = Calibrated(source, ref now))
        {
            float before = Advance(session, source, ref now, .0025f, 20);
            Check(before > .35f, "Ordinary speech must move the mouth before changing characters.");
            now += Frame;
            Check(session.Update(false, now, Sensitivity) == 0 && !source.Running, "Unsupported character must stop capture and close the mouth.");
            Check(session.Level == 0 && session.Activity == 0 && !session.HasSample, "Changing away clears all transient speech activity.");
            now += Frame;
            session.Synchronize(true, now, Sensitivity, false);
            Check(source.StartCalls == 2 && !session.IsCalibrating, "Returning reopens capture without learning speech as ambient noise.");
            float after = Advance(session, source, ref now, .0025f, 12);
            Check(after > .35f && Math.Abs(after - before) < .12f, "The same ordinary speech must work immediately after return.");
            after = Advance(session, source, ref now, .0025f, 210);
            Check(after > .35f && !session.IsCalibrating, "Continuing to speak beyond two seconds cannot poison the previous calibration.");
            Console.WriteLine("  Switch-back mouth: " + before.ToString("F3") + " -> " + after.ToString("F3"));
        }
    }

    static void SupportedCharactersKeepCapture()
    {
        var source = new FakeSource(); double now = 0;
        using (var session = Calibrated(source, ref now))
        {
            float mouth = Advance(session, source, ref now, .0025f, 15);
            int starts = source.StartCalls, stops = source.StopCalls;
            for (int i = 0; i < 15; i++)
            {
                // All supported characters send the same enabled=true.
                session.Synchronize(true, now, Sensitivity, false);
                mouth = Advance(session, source, ref now, .0025f, 1);
                Check(mouth > .35f && !session.IsCalibrating, "Supported-to-supported selection must preserve live speech.");
            }
            Check(source.StartCalls == starts && source.StopCalls == stops, "Supported-to-supported selection never cycles the microphone.");
        }
    }

    static void InterruptedCalibrationDoesNotRestart()
    {
        var source = new FakeSource(); double now = 0;
        using (var session = new VoiceSession(source))
        {
            session.Synchronize(true, now, Sensitivity, false);
            Advance(session, source, ref now, .00015f, 20);
            Check(session.IsCalibrating, "Calibration is still in progress before interruption.");
            session.Update(false, now += Frame, Sensitivity);
            session.Synchronize(true, now += Frame, Sensitivity, false);
            Check(!session.IsCalibrating, "Role return cannot silently restart an interrupted calibration.");
            Check(Advance(session, source, ref now, .0025f, 15) > .35f, "Default or prior scale remains usable after an interrupted calibration.");
        }
    }

    static void ExplicitCalibrationStillWorks()
    {
        var source = new FakeSource(); double now = 0;
        using (var session = Calibrated(source, ref now))
        {
            Advance(session, source, ref now, .0025f, 15);
            int starts = source.StartCalls;
            session.Synchronize(true, now, Sensitivity, true);
            Check(session.IsCalibrating && session.Level == 0, "Manual calibration resets the visible voice activity.");
            Check(source.StartCalls == starts, "Manual calibration of a healthy stream does not reopen the device.");
            Check(Advance(session, source, ref now, .00015f, 110) == 0 && !session.IsCalibrating, "Manual quiet calibration completes with a closed mouth.");
            Check(Advance(session, source, ref now, .0025f, 15) > .35f, "Ordinary speech still works after manual calibration.");
            session.Synchronize(false, now += Frame, Sensitivity, true);
            Check(!session.Running && !session.IsCalibrating, "Disabled capture must not honor a simultaneous calibration request.");
            session.Synchronize(true, now += Frame, Sensitivity, false);
            Check(!session.IsCalibrating, "A calibration request ignored while disabled must not leak into the next role.");
        }
    }

    static void DisabledStatesCancelRetries()
    {
        foreach (string reason in new string[] { "microphone off", "paused", "hidden", "unsupported role" })
        {
            var source = new FakeSource { FailAlways = true }; double now = 0;
            using (var session = new VoiceSession(source))
            {
                session.Update(true, now, Sensitivity);
                Check(source.StartCalls == 1 && session.RetryPending, "The initial failure should schedule limited recovery.");
                Check(session.Update(false, now += .1, Sensitivity) == 0 && !session.RetryPending, reason + " must cancel pending recovery.");
                for (int i = 0; i < 20; i++) session.Update(false, now += 1, Sensitivity);
                Check(source.StartCalls == 1 && !session.Running, reason + " must never open the microphone in the background.");
                source.FailAlways = false;
                session.Synchronize(true, now += Frame, Sensitivity, false);
                Check(source.StartCalls == 2 && session.Running, "Explicit reenable after " + reason + " starts a fresh recovery budget.");
            }
        }
    }

    static void TransientStartFailureRecovers()
    {
        var source = new FakeSource { FailuresRemaining = 1 };
        using (var session = new VoiceSession(source))
        {
            Check(session.Update(true, 0, Sensitivity) == 0 && session.RetryPending, "Transient start failure safely closes the mouth and exposes recovery.");
            session.Update(true, .1, Sensitivity); session.Update(true, .29, Sensitivity);
            Check(source.StartCalls == 1, "Retry must be throttled instead of attempted every frame.");
            session.Update(true, .31, Sensitivity);
            Check(source.StartCalls == 2 && session.Running && session.IsCalibrating, "The first successful start after a transient error calibrates normally.");
            double now = .31;
            Advance(session, source, ref now, .00015f, 110);
            Check(Advance(session, source, ref now, .0025f, 15) > .35f, "Transient failure must not leave the mouth permanently disabled.");
        }
    }

    static void PersistentFailureIsBoundedAndManuallyRetryable()
    {
        var source = new FakeSource { FailAlways = true };
        using (var session = new VoiceSession(source))
        {
            for (int i = 0; i < 400; i++) Check(session.Update(true, i * .02, Sensitivity) == 0, "Persistent failure must keep the mouth closed.");
            Check(source.StartCalls == 3 && !session.RetryPending, "Persistent failure stops after three attempts, avoiding a busy driver loop.");
            session.Update(true, 100, Sensitivity);
            Check(source.StartCalls == 3, "Elapsed time alone cannot bypass the retry bound.");
            source.FailAlways = false;
            session.Synchronize(true, 101, Sensitivity, true);
            Check(source.StartCalls == 4 && session.Running && session.IsCalibrating, "The manual calibration/retry action can recover after exhausting automatic attempts.");
        }
    }

    static void CaptureWorkerCanRecoverWithoutRoleChange()
    {
        var source = new FakeSource(); double now = 0;
        using (var session = Calibrated(source, ref now))
        {
            Advance(session, source, ref now, .0025f, 15);
            source.LoseCapture();
            Check(session.Update(true, now += Frame, Sensitivity) == 0 && session.RetryPending, "A stopped capture worker closes the mouth and schedules recovery.");
            int starts = source.StartCalls;
            session.Update(true, now + .29, Sensitivity);
            Check(source.StartCalls == starts, "Worker recovery must allow the old capture to finish releasing.");
            now += .31;
            session.Update(true, now, Sensitivity);
            Check(source.StartCalls == starts + 1 && session.Running && !session.IsCalibrating, "Worker recovery reuses the accepted noise profile.");
            Check(Advance(session, source, ref now, .0025f, 15) > .35f, "Speech works after capture-worker recovery without toggling the selected role.");
        }
    }

    static void StartingWithoutSamplesDoesNotResetRetryBudget()
    {
        var source = new FakeSource(); double now = 0;
        using (var session = new VoiceSession(source))
        {
            session.Update(true, now, Sensitivity);
            for (int i = 0; i < 3; i++)
            {
                source.LoseCapture();
                session.Update(true, now += .01, Sensitivity);
                session.Update(true, now += .31, Sensitivity);
            }
            Check(source.StartCalls == 3 && !session.RetryPending && !session.Running, "Start success without a fresh amplitude sample is not proof of recovery.");
            session.Update(true, now + 100, Sensitivity);
            Check(source.StartCalls == 3, "A repeatedly crashing source cannot restart forever.");
        }
    }

    static void FreshTimestampsAreDeduplicated()
    {
        var source = new FakeSource(); double now = 0;
        using (var session = new VoiceSession(source))
        {
            session.Synchronize(true, now, Sensitivity, false);
            Advance(session, source, ref now, .00015f, 1);
            float remaining = session.CalibrationRemaining;
            for (int i = 0; i < 100; i++) session.Update(true, now += .005, Sensitivity);
            Check(session.CalibrationRemaining == remaining, "Repeated UI reads of one amplitude timestamp cannot advance calibration.");
            Advance(session, source, ref now, .00015f, 110);
            float mouth = Advance(session, source, ref now, .0025f, 15);
            for (int i = 0; i < 20; i++)
                Check(session.Update(true, now += .001, Sensitivity) == mouth, "Between fresh samples the existing mouth pose is held exactly.");
        }
    }

    static void StaleInputClosesThenFreshSpeechResumes()
    {
        var source = new FakeSource(); double now = 0;
        using (var session = Calibrated(source, ref now))
        {
            Check(Advance(session, source, ref now, .0025f, 15) > .35f, "Speech is active before input goes stale.");
            source.Available = false;
            Check(session.Update(true, now += Frame, Sensitivity) == 0 && !session.HasSample && session.Level == 0, "Unavailable/stale input must not freeze an open mouth.");
            Check(session.Running && !session.IsCalibrating, "A temporary sample gap must not relearn the microphone scale.");
            Check(Advance(session, source, ref now, .0025f, 15) > .35f, "Fresh ordinary speech resumes after a gap.");
            Check(Advance(session, source, ref now, 0, 30) == 0 && session.HasSample, "Fresh digital silence is valid input and naturally closes the mouth.");
        }
    }

    static void StopAndDisposeEndCapture()
    {
        var source = new FakeSource(); var session = new VoiceSession(source);
        session.Update(true, 0, Sensitivity);
        session.Stop();
        Check(!source.Running && !session.RetryPending && !session.HasSample && session.Level == 0, "Stop clears all activity and cancels recovery.");
        int starts = source.StartCalls;
        session.Update(false, 10, Sensitivity);
        Check(source.StartCalls == starts, "A stopped disabled session cannot restart itself.");
        session.Dispose();
        Check(source.DisposeCalls == 1 && !source.Running, "Disposal releases the owned microphone source.");
    }

    static void EvidenceForPreviousCalibrationBug()
    {
        var voice = new VoiceActivityController();
        voice.BeginNoiseCalibration();
        for (int i = 0; i < 110; i++) voice.Step(.00015f, .02f, true, Sensitivity);
        float before = 0, after = 0;
        for (int i = 0; i < 40; i++) before = voice.Step(.0025f, .02f, true, Sensitivity);
        voice.Step(0, 0, false, Sensitivity);
        // This is the removed old role-return behavior, not the new session.
        voice.BeginNoiseCalibration();
        for (int i = 0; i < 210; i++) after = voice.Step(.0025f, .02f, true, Sensitivity);
        Check(before > .35f && after == 0 && voice.OnThreshold > .0025f, "Old automatic recalibration during speech reproduces the reported mute mouth.");
        Console.WriteLine("  Old behavior reproduced: mouth " + before.ToString("F3") + " -> " + after.ToString("F3") + "; gate " + voice.OnThreshold.ToString("F6") + " exceeds speech RMS 0.002500.");
    }

    static int Main()
    {
        Action[] tests = {
            SpeakingWhileSwitchingAwayAndBack, SupportedCharactersKeepCapture,
            InterruptedCalibrationDoesNotRestart, ExplicitCalibrationStillWorks,
            DisabledStatesCancelRetries, TransientStartFailureRecovers,
            PersistentFailureIsBoundedAndManuallyRetryable, CaptureWorkerCanRecoverWithoutRoleChange,
            StartingWithoutSamplesDoesNotResetRetryBudget, FreshTimestampsAreDeduplicated,
            StaleInputClosesThenFreshSpeechResumes, StopAndDisposeEndCapture,
            EvidenceForPreviousCalibrationBug
        };
        foreach (Action test in tests)
        {
            scenarios++;
            try { test(); Console.WriteLine("PASS " + test.Method.Name); }
            catch (Exception ex) { failures++; Console.WriteLine("FAIL " + test.Method.Name + ": " + ex.Message); }
        }
        Console.WriteLine("Voice session: " + scenarios + " scenarios, " + assertions + " assertions, " + failures + " failures.");
        return failures == 0 ? 0 : 1;
    }
}
