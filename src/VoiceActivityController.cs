using System;

namespace DesktopBuddy
{
    // Receives normalized amplitude statistics only, never audio samples. Call
    // once per fresh microphone level; hold the returned pose between samples.
    // This is a volume gate, not speech recognition or a speech/noise classifier.
    public sealed class VoiceActivityController
    {
        const float DefaultNoise = .00015f, DefaultReference = .0025f;
        const float OnsetSeconds = .040f, HoldSeconds = .090f, CloseSeconds = .330f;
        const float MaximumOpen = .72f, MinimumNoise = .000001f;
        const int HistogramBins = 96;
        // A fixed distribution of amplitude counts is used only during the
        // quiet calibration. It cannot reconstruct samples or their ordering.
        readonly float[] calibrationHistogram = new float[HistogramBins];
        float noiseFloor = DefaultNoise, speechReference = DefaultReference;
        float sensitivity = .6f, normalizedLevel, onsetTime, quietTime, ambientTime, belowOnsetTime;
        float calibrationRemaining, calibrationWeight;
        float referenceObservationTime, referenceLogSum, fastReferenceRemaining;
        int onsetObservations, activity;
        bool speaking, referenceChecked;

        public float NoiseFloor { get { return noiseFloor; } }
        public float OnThreshold { get { return ThresholdFor(noiseFloor, sensitivity); } }
        public float SpeechReference { get { return speechReference; } }
        public float NormalizedLevel { get { return normalizedLevel; } }
        public float CalibrationRemaining { get { return calibrationRemaining; } }
        public bool IsCalibrating { get { return calibrationRemaining > 0; } }
        public int Activity { get { return activity; } }

        public void BeginNoiseCalibration()
        {
            ResetActivity();
            Array.Clear(calibrationHistogram, 0, calibrationHistogram.Length);
            calibrationWeight = 0;
            calibrationRemaining = 2;
        }

        // Preserve the device's learned level scale while clearing the pose.
        public void ResetActivity()
        {
            normalizedLevel = onsetTime = quietTime = ambientTime = belowOnsetTime = 0;
            onsetObservations = activity = 0;
            speaking = false;
        }

        public float Step(float rms, float dt, bool enabled, float sensitivity01)
        {
            if (!enabled)
            {
                AbortCalibration();
                ResetActivity();
                return 0;
            }
            if (!Finite(rms) || !Finite(dt) || !Finite(sensitivity01) || rms < 0 || dt < 0)
            {
                ResetActivity();
                return 0;
            }
            if (dt == 0) return normalizedLevel * MaximumOpen;
            dt = Math.Min(.1f, dt);
            rms = Math.Min(1, rms);
            // Sensitivity changes the threshold and gain gradually, rather than
            // immediately replacing one mouth pose with another.
            sensitivity = Follow(sensitivity, Clamp(sensitivity01, 0, 1), .20f, dt);

            if (IsCalibrating)
            {
                float weight = Math.Min(dt, calibrationRemaining);
                AddCalibrationLevel(rms, weight);
                calibrationRemaining = Math.Max(0, calibrationRemaining - weight);
                if (calibrationRemaining <= .00001f) FinishCalibration();
                ResetActivity();
                return 0;
            }

            float onsetThreshold = OnThreshold;
            // The hysteresis band must not admit a one-LSB residue after speech
            // when a noise-suppressed microphone has a near-zero floor.
            float closeThreshold = Math.Max(.000032f, onsetThreshold * .62f);
            if (!speaking)
            {
                if (rms < onsetThreshold)
                {
                    onsetTime = 0;
                    onsetObservations = 0;
                    LearnQuietAmbient(rms, dt, closeThreshold);
                    return 0;
                }
                ambientTime = 0;
                float before = onsetTime;
                onsetTime = Math.Min(OnsetSeconds, onsetTime + dt);
                onsetObservations = Math.Min(2, onsetObservations + 1);
                if (onsetTime < OnsetSeconds || onsetObservations < 2) return 0;
                speaking = true;
                quietTime = 0;
                dt = Math.Max(0, dt - Math.Max(0, OnsetSeconds - before));
            }

            // Hysteresis preserves quiet syllables, but a constant background
            // inside that band must not hold the mouth open indefinitely.
            if (rms >= onsetThreshold) belowOnsetTime = 0;
            else belowOnsetTime += dt;
            if (rms >= closeThreshold && belowOnsetTime < .22f)
            {
                quietTime = 0;
                LearnSpeechReference(rms, onsetThreshold, dt);

                float signal = Math.Max(0, rms - noiseFloor * 1.1f);
                float referenceSignal = Math.Max(onsetThreshold, speechReference - noiseFloor * 1.1f);
                float gain = (float)Math.Pow(2, (sensitivity - .6f) * 1.1f);
                // Normal speech maps into the middle/upper range, with usable
                // resolution for quiet speech. Only much stronger levels reach
                // the existing modest maximum; labels never quantize the pose.
                float target = Clamp((float)(Math.Log(1 + 2.5 * signal * gain / referenceSignal) / Math.Log(6)), 0, 1);
                normalizedLevel = Follow(normalizedLevel, target, target > normalizedLevel ? .025f : .065f, dt);
                UpdateActivity();
            }
            else
            {
                float before = quietTime;
                quietTime += dt;
                if (quietTime >= CloseSeconds)
                {
                    ResetActivity();
                    return 0;
                }
                // Preserve tiny syllable gaps, then release continuously to an
                // exactly closed mouth. No free-running talking animation.
                float releaseTime = Math.Max(0, quietTime - Math.Max(before, HoldSeconds));
                normalizedLevel = Follow(normalizedLevel, 0, .043f, releaseTime);
                if (normalizedLevel < .003f && quietTime > HoldSeconds) normalizedLevel = 0;
                UpdateActivity();
            }
            return Clamp(normalizedLevel, 0, 1) * MaximumOpen;
        }

        void LearnQuietAmbient(float rms, float dt, float closeThreshold)
        {
            // Never learn during speech, the pending onset, or a syllable gap.
            // This region is well below the opening gate. A sudden noise increase
            // needs an explicit quiet calibration rather than absorbing voices.
            if (rms > closeThreshold * .90f) { ambientTime = 0; return; }
            ambientTime += dt;
            if (ambientTime < .50f) return;
            float target = Clamp(rms, noiseFloor * .70f, noiseFloor * 1.30f);
            noiseFloor = Clamp(Follow(noiseFloor, target, 20, dt), MinimumNoise, .1f);
        }

        void LearnSpeechReference(float rms, float onsetThreshold, float dt)
        {
            // Only actually gated levels enter this bounded geometric mean.
            // Initially retain a sensible ordinary-voice scale. If a device is
            // grossly different, acquire its scale from speech instead of waiting
            // many seconds or guessing it from digitally suppressed background.
            if ((!referenceChecked || fastReferenceRemaining > 0) && referenceObservationTime < 1.2f)
            {
                float weight = Math.Min(dt, 1.2f - referenceObservationTime);
                referenceLogSum += (float)Math.Log(Math.Max(MinimumNoise, rms)) * weight;
                referenceObservationTime += weight;
            }
            if (!referenceChecked && referenceObservationTime >= .18f)
            {
                referenceChecked = true;
                float candidate = (float)Math.Exp(referenceLogSum / referenceObservationTime);
                if (candidate > speechReference * 6 || candidate < speechReference / 6)
                    fastReferenceRemaining = .8f;
            }

            if (fastReferenceRemaining > 0 && referenceObservationTime > 0)
            {
                float candidate = (float)Math.Exp(referenceLogSum / referenceObservationTime);
                float next = Follow(speechReference, candidate, .10f, dt);
                float limit = (float)Math.Exp(8 * dt);
                speechReference = Clamp(next, speechReference / limit, speechReference * limit);
                fastReferenceRemaining = Math.Max(0, fastReferenceRemaining - dt);
            }
            else
            {
                // Ordinary syllables use slow bounded adaptation; a single loud
                // transient cannot replace the reference with an enormous peak.
                float target = Clamp(rms, speechReference * .5f, speechReference * 2);
                speechReference = Follow(speechReference, target, 9, dt);
            }
            float minimum = Math.Min(.8f, Math.Max(.00001f, onsetThreshold * 1.2f));
            speechReference = Clamp(speechReference, minimum, .8f);
        }

        void AddCalibrationLevel(float rms, float weight)
        {
            double position = (Math.Log10(Math.Max(MinimumNoise, rms)) + 6) / 6;
            int bin = Math.Max(0, Math.Min(HistogramBins - 1, (int)(position * HistogramBins)));
            calibrationHistogram[bin] += weight;
            calibrationWeight += weight;
        }

        void FinishCalibration()
        {
            if (calibrationWeight > 0)
            {
                // The 65th percentile tolerates isolated typing/click outliers
                // without using an unusually quiet minimum as the noise floor.
                float needed = calibrationWeight * .65f, sum = 0;
                int selected = HistogramBins - 1;
                for (int i = 0; i < HistogramBins; i++)
                {
                    sum += calibrationHistogram[i];
                    if (sum >= needed) { selected = i; break; }
                }
                noiseFloor = Clamp((float)Math.Pow(10, -6 + 6 * ((selected + .5) / HistogramBins)), MinimumNoise, .1f);
                // Near-zero digital silence reveals no microphone gain. Keep
                // the existing ordinary-voice scale in that case, then learn
                // from real gated speech. Otherwise tiny voices would all max out.
                if (noiseFloor >= .00001f)
                    speechReference = Clamp(noiseFloor * (DefaultReference / DefaultNoise), .00001f, .8f);
            }
            referenceObservationTime = referenceLogSum = fastReferenceRemaining = 0;
            referenceChecked = false;
            AbortCalibration();
        }

        void AbortCalibration()
        {
            calibrationRemaining = calibrationWeight = 0;
            Array.Clear(calibrationHistogram, 0, calibrationHistogram.Length);
        }

        void UpdateActivity()
        {
            // These labels are diagnostic only. A small dead band prevents
            // neighboring labels flickering while the continuous pose changes.
            if (normalizedLevel < .015f) { activity = 0; return; }
            if (activity == 0) activity = 1;
            if (activity == 1 && normalizedLevel > .50f) activity = 2;
            else if (activity == 2 && normalizedLevel < .44f) activity = 1;
            if (activity == 2 && normalizedLevel > .84f) activity = 3;
            else if (activity == 3 && normalizedLevel < .77f) activity = 2;
        }

        static float ThresholdFor(float floor, float sensitivity01)
        {
            // Slightly above one PCM16 least-significant bit, while still below
            // a quiet .00008 RMS voice on a low-gain microphone.
            return Math.Max(.000032f, floor * (4 - 2.25f * sensitivity01));
        }
        static float Follow(float value, float target, float seconds, float dt)
        {
            return value + (target - value) * (1 - (float)Math.Exp(-dt / seconds));
        }
        static float Clamp(float value, float low, float high) { return Math.Max(low, Math.Min(high, value)); }
        static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
