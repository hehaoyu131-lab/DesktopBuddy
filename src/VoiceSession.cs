using System;

namespace DesktopBuddy
{
    // Only amplitude and its freshness cross this boundary; no audio is retained.
    public interface IMicrophoneLevelSource : IDisposable
    {
        bool Running { get; }
        string Error { get; }
        bool Start();
        void Stop();
        bool TryReadLevel(out float rms, out long timestampTicks);
    }

    // The microphone's learned scale belongs to the session, not to a character.
    // Ordinary role/visibility/pause changes clear activity, never relearn noise
    // from whatever the user happens to be saying when the character returns.
    public sealed class VoiceSession : IDisposable
    {
        readonly IMicrophoneLevelSource source;
        readonly VoiceActivityController voice = new VoiceActivityController();
        bool requested, captureStarted, initialCalibrationStarted, calibrationRequested;
        bool hadSample;
        int attempts;
        long lastTimestamp;
        double previousSampleAt, nextAttemptAt;
        float mouthOpening;

        public VoiceSession(IMicrophoneLevelSource source)
        {
            if (source == null) throw new ArgumentNullException("source");
            this.source = source;
        }
        public bool Running { get { return source.Running; } }
        public string Error { get { return source.Error; } }
        public bool HasSample { get { return hadSample; } }
        public bool IsCalibrating { get { return Running && voice.IsCalibrating; } }
        public float CalibrationRemaining { get { return voice.CalibrationRemaining; } }
        public float Level { get { return hadSample ? voice.NormalizedLevel : 0; } }
        public int Activity { get { return voice.Activity; } }
        public bool RetryPending { get { return requested && (!Running || !String.IsNullOrEmpty(Error)) && attempts < 3; } }

        public void Synchronize(bool enabled, double now, float sensitivity, bool calibrate)
        {
            if (enabled != requested)
            {
                requested = enabled;
                source.Stop();
                ClearActivity(now, sensitivity);
                captureStarted = calibrationRequested = false;
                attempts = 0;
                nextAttemptAt = now;
            }
            if (!requested) return;
            if (calibrate)
            {
                calibrationRequested = true;
                attempts = 0;
                nextAttemptAt = now;
                if (source.Running && String.IsNullOrEmpty(source.Error))
                {
                    BeginCalibration(now);
                    return;
                }
            }
            if (source.Running && String.IsNullOrEmpty(source.Error)) return;
            if (captureStarted)
            {
                captureStarted = false;
                source.Stop();
                ClearActivity(now, sensitivity);
                nextAttemptAt = now + .3;
            }
            if (attempts >= 3 || now < nextAttemptAt) return;
            attempts++;
            if (source.Start())
            {
                captureStarted = true;
                if (!initialCalibrationStarted || calibrationRequested) BeginCalibration(now);
            }
            else nextAttemptAt = now + (attempts == 1 ? .3 : 1);
        }

        void BeginCalibration(double now)
        {
            // Even an interrupted initial calibration must not silently restart
            // on role return. The prior/default scale remains valid; the user can
            // explicitly request another quiet calibration from Settings.
            initialCalibrationStarted = true;
            calibrationRequested = false;
            voice.BeginNoiseCalibration();
            mouthOpening = 0;
            hadSample = false;
            lastTimestamp = 0;
            previousSampleAt = now;
        }

        public float Update(bool enabled, double now, float sensitivity)
        {
            Synchronize(enabled, now, sensitivity, false);
            float level = 0;
            long timestamp = 0;
            bool listening = requested && source.Running && String.IsNullOrEmpty(source.Error);
            bool available = listening && source.TryReadLevel(out level, out timestamp);
            if (available && timestamp != lastTimestamp)
            {
                float dt = hadSample ? (float)Math.Max(0, Math.Min(.1, now - previousSampleAt)) : .020f;
                previousSampleAt = now;
                lastTimestamp = timestamp;
                hadSample = true;
                attempts = 0; // A fresh sample, not just Start(), proves recovery.
                mouthOpening = voice.Step(level, dt, true, sensitivity);
            }
            else if (!listening || (!available && hadSample)) ClearActivity(now, sensitivity);
            return mouthOpening;
        }

        void ClearActivity(double now, float sensitivity)
        {
            voice.Step(0, 0, false, sensitivity);
            mouthOpening = 0;
            hadSample = false;
            lastTimestamp = 0;
            previousSampleAt = now;
        }

        public void Stop()
        {
            requested = captureStarted = calibrationRequested = false;
            source.Stop();
            ClearActivity(0, .6f);
        }
        public void Dispose() { Stop(); source.Dispose(); }
    }
}
