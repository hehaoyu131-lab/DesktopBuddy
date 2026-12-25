using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using DesktopBuddy;

internal static class MicrophoneSourceTests
{
    private static int assertions;
    private static readonly Type SourceType = typeof(MicrophoneLevelSource);
    private static readonly MethodInfo Rms = SourceType.GetMethod("CalculateRms", BindingFlags.Static | BindingFlags.NonPublic);
    private static void Assert(bool condition, string message)
    {
        assertions++;
        if (!condition) throw new Exception(message);
    }
    private static float Level(short[] samples, int count)
    {
        return (float)Rms.Invoke(null, new object[] { samples, count });
    }
    private static void Set(object target, string field, object value)
    {
        SourceType.GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);
    }
    private static bool Near(float actual, float expected) { return Math.Abs(actual - expected) < .00005f; }

    public static int Main()
    {
        try
        {
            // All arrays are synthetic waveforms. Start is called only AFTER
            // Dispose, guaranteeing tests never request a microphone device.
            Assert(Near(Level(null, 10), 0), "null samples are silent");
            Assert(Near(Level(new short[0], 0), 0), "empty samples are silent");
            Assert(Near(Level(new short[] { 100 }, -1), 0), "negative length is silent");
            Assert(Near(Level(new short[320], 320), 0), "zero waveform closes mouth");
            Assert(Near(Level(new short[] { 32767, -32768 }, 2), .99998474f), "full-scale normalized and bounded");
            Assert(Near(Level(new short[] { 16384, -16384 }, 2), .5f), "half-scale RMS remains half scale");
            Assert(Near(Level(new short[] { 16384, 0, -16384, 0 }, 4), .35355339f), "RMS measures energy rather than positive mean");
            Assert(Near(Level(new short[] { 16384 }, 10), .5f), "length cannot read beyond sample array");
            Assert(Near(Level(new short[] { 0, 32767 }, 1), 0), "unused buffer tail excluded");
            short[] tone = new short[1600];
            for (int i = 0; i < tone.Length; i++) tone[i] = (short)(Math.Sin(i * Math.PI / 8) * 8192);
            Assert(Math.Abs(Level(tone, tone.Length) - .17677f) < .0001f, "known sine wave amplitude");

            using (MicrophoneLevelSource source = new MicrophoneLevelSource())
            {
                float snapshotRms;
                long snapshotTimestamp;
                Assert(!source.Running && source.Level == 0 && source.Error == "", "construction is idle and private");
                Assert(!source.TryReadLevel(out snapshotRms, out snapshotTimestamp)
                    && snapshotRms == 0 && snapshotTimestamp == 0, "idle snapshot is unavailable, not a silence observation");
                Set(source, "running", true);
                Set(source, "level", .6f);
                long firstTimestamp = Stopwatch.GetTimestamp();
                Set(source, "lastSample", firstTimestamp);
                Assert(Near(source.Level, .6f), "fresh RMS is available to animation");
                Assert(source.TryReadLevel(out snapshotRms, out snapshotTimestamp)
                    && Near(snapshotRms, .6f) && snapshotTimestamp == firstTimestamp,
                    "fresh snapshot pairs its level and timestamp");
                Assert(source.TryReadLevel(out snapshotRms, out snapshotTimestamp)
                    && Near(snapshotRms, .6f) && snapshotTimestamp == firstTimestamp,
                    "repeated UI read retains timestamp for deduplication");
                long silenceTimestamp = Math.Max(Stopwatch.GetTimestamp(), firstTimestamp + 1);
                Set(source, "level", 0f);
                Set(source, "lastSample", silenceTimestamp);
                Assert(source.TryReadLevel(out snapshotRms, out snapshotTimestamp)
                    && snapshotRms == 0 && snapshotTimestamp == silenceTimestamp,
                    "new zero RMS sample is valid silence with a distinct timestamp");
                Assert(source.TryReadLevel(out snapshotRms, out snapshotTimestamp)
                    && snapshotTimestamp == silenceTimestamp,
                    "fresh silence snapshot is non-consuming");
                Set(source, "lastSample", Stopwatch.GetTimestamp() - Stopwatch.Frequency);
                Assert(source.Level == 0, "stale audio cannot freeze an open mouth");
                Assert(!source.TryReadLevel(out snapshotRms, out snapshotTimestamp)
                    && snapshotRms == 0 && snapshotTimestamp == 0,
                    "stale snapshot cannot train an artificial zero noise floor");
                Set(source, "lastSample", 0L);
                Assert(source.Level == 0, "no first sample means silence");
                Assert(!source.TryReadLevel(out snapshotRms, out snapshotTimestamp),
                    "running without first sample is unavailable");
                source.Stop();
                source.Stop();
                Assert(!source.Running && source.Level == 0, "stop is idempotent and closes mouth");
                Assert(!source.TryReadLevel(out snapshotRms, out snapshotTimestamp)
                    && snapshotRms == 0 && snapshotTimestamp == 0, "stop clears scalar snapshot");
            }
            MicrophoneLevelSource disposed = new MicrophoneLevelSource();
            disposed.Dispose();
            disposed.Dispose();
            Assert(!disposed.Start() && !disposed.Running && disposed.Level == 0, "disposed source cannot acquire microphone");
            Assert(disposed.Error.Length > 0, "failed start has an honest error");
            Assert(Marshal.SizeOf(SourceType.GetNestedType("WaveFormat", BindingFlags.NonPublic)) == 18, "PCM native format layout");
            Assert(Marshal.SizeOf(SourceType.GetNestedType("WaveHeader", BindingFlags.NonPublic)) == (IntPtr.Size == 8 ? 48 : 32), "native buffer header matches process bitness");
            Console.WriteLine("PASS MicrophoneSourceTests: " + assertions + " assertions; synthetic PCM only, no microphone opened.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL MicrophoneSourceTests: " + ex);
            return 1;
        }
    }
}
