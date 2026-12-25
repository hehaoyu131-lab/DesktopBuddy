using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace DesktopBuddy
{
    // Transient default-microphone amplitude only. No recognition, playback,
    // sample history, file access, or network access is performed by this class.
    public sealed class MicrophoneLevelSource : IMicrophoneLevelSource
    {
        private const uint WaveMapper = 0xffffffff;
        private const uint HeaderDone = 1;
        private const uint StillPlaying = 33;
        private const double StaleSeconds = .25;
        private const double DisconnectSeconds = 1.5;
        private readonly object lifecycle = new object();
        private readonly object sampleState = new object();
        private volatile bool running;
        private volatile float level;
        private volatile string error = "";
        private long lastSample;
        private bool disposed;
        private volatile bool releaseFailed;
        private CaptureSession session;

        public bool Running { get { return running; } }
        public string Error { get { return error; } }
        public float Level
        {
            get
            {
                float current;
                long timestamp;
                return TryReadLevel(out current, out timestamp) ? current : 0;
            }
        }

        // A coherent scalar snapshot, not a consuming read. The same timestamp
        // may be observed by several UI frames; callers can deduplicate it when
        // learning a noise floor or counting independent audio observations.
        // Fresh zero RMS is valid silence; false means input is unavailable.
        public bool TryReadLevel(out float rms, out long timestampTicks)
        {
            lock (sampleState)
            {
                rms = 0;
                timestampTicks = 0;
                if (!running || lastSample == 0 || SecondsSince(lastSample) > StaleSeconds) return false;
                rms = level;
                timestampTicks = lastSample;
                return true;
            }
        }

        public bool Start()
        {
            lock (lifecycle)
            {
                if (disposed) { error = "麦克风监听已关闭。"; return false; }
                if (running) return true;
                if (releaseFailed)
                {
                    error = "麦克风驱动未正常释放，请退出预览后重新打开。";
                    return false;
                }
                if (session != null)
                {
                    error = "麦克风正在释放，请稍后重新开启。";
                    return false;
                }
                lock (sampleState)
                {
                    level = 0;
                    lastSample = 0;
                }
                error = "";
                CaptureSession capture = new CaptureSession();
                try
                {
                    // WAVE_MAPPER is Windows' preferred/default input mapper;
                    // CALLBACK_NULL avoids native callback/UI lock inversion.
                    uint result = 32;
                    int[] rates = { 16000, 48000, 44100, 22050 };
                    int sampleRate = 0;
                    foreach (int rate in rates)
                    {
                        WaveFormat format = WaveFormat.MonoPcm16(rate);
                        result = waveInOpen(out capture.Handle, WaveMapper, ref format,
                            IntPtr.Zero, IntPtr.Zero, 0);
                        if (result == 0) { sampleRate = rate; break; }
                        capture.Handle = IntPtr.Zero;
                        // Retrying cannot fix no device, denied access, or a busy device.
                        if (result != 32) break;
                    }
                    if (result != 0) throw new CaptureException(result);

                    int bytes = (sampleRate / 50) * 2; // Four reusable 20 ms blocks.
                    capture.Scratch = new short[bytes / 2];
                    capture.Zero = new byte[bytes];
                    capture.Buffers = new CaptureBuffer[4];
                    for (int i = 0; i < capture.Buffers.Length; i++)
                    {
                        CaptureBuffer buffer = new CaptureBuffer();
                        capture.Buffers[i] = buffer;
                        buffer.Data = Marshal.AllocHGlobal(bytes);
                        Marshal.Copy(capture.Zero, 0, buffer.Data, bytes);
                        buffer.Header = Marshal.AllocHGlobal(HeaderSize);
                        WaveHeader header = new WaveHeader();
                        header.Data = buffer.Data;
                        header.BufferLength = (uint)bytes;
                        Marshal.StructureToPtr(header, buffer.Header, false);
                        Check(waveInPrepareHeader(capture.Handle, buffer.Header, HeaderSize));
                        buffer.Prepared = true;
                        Check(waveInAddBuffer(capture.Handle, buffer.Header, HeaderSize));
                    }
                    Check(waveInStart(capture.Handle));
                    capture.LastData = Stopwatch.GetTimestamp();
                    capture.Worker = new Thread(delegate() { ReadLevels(capture); });
                    capture.Worker.IsBackground = true;
                    capture.Worker.Name = "DesktopBuddy microphone amplitude";
                    session = capture;
                    running = true;
                    capture.Worker.Start();
                    return true;
                }
                catch (CaptureException ex)
                {
                    error = InputError(ex.Code);
                }
                catch (Exception)
                {
                    error = "无法开启默认麦克风，请检查输入设备和桌面应用麦克风权限。";
                }
                lock (sampleState)
                {
                    running = false;
                    level = 0;
                    lastSample = 0;
                }
                session = null;
                Cleanup(capture);
                capture.StopSignal.Dispose();
                return false;
            }
        }

        public void Stop()
        {
            CaptureSession capture;
            lock (lifecycle)
            {
                lock (sampleState)
                {
                    running = false;
                    level = 0;
                    lastSample = 0;
                }
                capture = session;
                if (capture == null) return;
                capture.StopSignal.Set();
            }
            // Cleanup is owned by the worker; never free a queued native buffer
            // from the UI, nor hold lifecycle while waiting for the worker.
            if (capture.Worker != null && Thread.CurrentThread != capture.Worker)
            {
                if (!capture.Worker.Join(1500))
                    error = "麦克风驱动正在停止，嘴型已关闭。";
            }
        }

        public void Dispose()
        {
            lock (lifecycle) { disposed = true; }
            Stop();
        }

        private void ReadLevels(CaptureSession capture)
        {
            try
            {
                int nextBuffer = 0;
                while (!capture.StopSignal.WaitOne(8))
                {
                    // Consume in capture order, retaining only the newest RMS.
                    for (int checkedBuffers = 0; checkedBuffers < capture.Buffers.Length; checkedBuffers++)
                    {
                        CaptureBuffer buffer = capture.Buffers[nextBuffer];
                        WaveHeader header = (WaveHeader)Marshal.PtrToStructure(buffer.Header, typeof(WaveHeader));
                        if ((header.Flags & HeaderDone) == 0) break;
                        if (capture.StopSignal.WaitOne(0)) return;
                        int count = Math.Min(capture.Scratch.Length, (int)(header.BytesRecorded / 2));
                        if (count > 0)
                        {
                            Marshal.Copy(buffer.Data, capture.Scratch, 0, count);
                            float amplitude = CalculateRms(capture.Scratch, count);
                            Array.Clear(capture.Scratch, 0, capture.Scratch.Length);
                            capture.LastData = Stopwatch.GetTimestamp();
                            lock (sampleState)
                            {
                                if (running && !capture.StopSignal.WaitOne(0))
                                {
                                    level = amplitude;
                                    lastSample = capture.LastData;
                                }
                            }
                        }
                        // Erase the complete block before returning it to Windows.
                        Marshal.Copy(capture.Zero, 0, buffer.Data, capture.Zero.Length);
                        if (capture.StopSignal.WaitOne(0)) return;
                        Check(waveInAddBuffer(capture.Handle, buffer.Header, HeaderSize));
                        nextBuffer = (nextBuffer + 1) % capture.Buffers.Length;
                    }
                    if (SecondsSince(capture.LastData) > DisconnectSeconds)
                    {
                        error = "麦克风输入已中断，嘴型已关闭。请检查设备后重新开启。";
                        return;
                    }
                }
            }
            catch (CaptureException ex) { error = InputError(ex.Code); }
            catch (Exception) { error = "麦克风输入不可用，嘴型已关闭。"; }
            finally
            {
                lock (sampleState)
                {
                    running = false;
                    level = 0;
                    lastSample = 0;
                }
                Cleanup(capture);
                lock (lifecycle)
                {
                    if (Object.ReferenceEquals(session, capture)) session = null;
                    capture.StopSignal.Dispose();
                }
            }
        }

        // Pure helper kept separate so tests can verify amplitudes without
        // requesting microphone access or constructing native audio buffers.
        internal static float CalculateRms(short[] samples, int count)
        {
            if (samples == null || count <= 0) return 0;
            count = Math.Min(count, samples.Length);
            if (count == 0) return 0;
            double energy = 0;
            for (int i = 0; i < count; i++)
            {
                double value = samples[i] / 32768.0;
                energy += value * value;
            }
            return (float)Math.Min(1, Math.Sqrt(energy / count));
        }

        private static double SecondsSince(long timestamp)
        {
            return (Stopwatch.GetTimestamp() - timestamp) / (double)Stopwatch.Frequency;
        }

        private void Cleanup(CaptureSession capture)
        {
            if (capture.Handle != IntPtr.Zero) waveInReset(capture.Handle);
            if (capture.Scratch != null) Array.Clear(capture.Scratch, 0, capture.Scratch.Length);
            if (capture.Buffers != null)
            {
                foreach (CaptureBuffer buffer in capture.Buffers)
                {
                    if (buffer == null) continue;
                    uint result = 0;
                    if (buffer.Prepared)
                    {
                        result = waveInUnprepareHeader(capture.Handle, buffer.Header, HeaderSize);
                        for (int retry = 0; result == StillPlaying && retry < 10; retry++)
                        {
                            Thread.Sleep(5);
                            result = waveInUnprepareHeader(capture.Handle, buffer.Header, HeaderSize);
                        }
                    }
                    if (result == 0 || result == 5 || result == 6)
                    {
                        // Invalid handle / removed driver has no live buffer owner.
                        if (buffer.Data != IntPtr.Zero)
                        {
                            if (capture.Zero != null) Marshal.Copy(capture.Zero, 0, buffer.Data, capture.Zero.Length);
                            Marshal.FreeHGlobal(buffer.Data);
                            buffer.Data = IntPtr.Zero;
                        }
                        if (buffer.Header != IntPtr.Zero)
                        {
                            Marshal.FreeHGlobal(buffer.Header);
                            buffer.Header = IntPtr.Zero;
                        }
                    }
                    else
                    {
                        // An abnormal driver still owns these pointers. Do not
                        // free behind it and risk a process crash/use-after-free.
                        releaseFailed = true;
                        error = "麦克风驱动未能正常释放缓冲区，请退出预览后检查设备。";
                    }
                }
            }
            if (capture.Handle != IntPtr.Zero)
            {
                uint result = waveInClose(capture.Handle);
                if (result != 0 && result != 5 && result != 6)
                {
                    releaseFailed = true;
                    error = "麦克风驱动未能正常关闭，请退出预览后检查设备。";
                }
                capture.Handle = IntPtr.Zero;
            }
        }

        private static void Check(uint result) { if (result != 0) throw new CaptureException(result); }
        private static string InputError(uint code)
        {
            return "无法使用默认麦克风，请检查输入设备和桌面应用麦克风权限（系统代码 " + code + "）。";
        }
        private sealed class CaptureException : Exception
        {
            internal readonly uint Code;
            internal CaptureException(uint code) { Code = code; }
        }
        private sealed class CaptureSession
        {
            internal IntPtr Handle;
            internal CaptureBuffer[] Buffers;
            internal short[] Scratch;
            internal byte[] Zero;
            internal readonly ManualResetEvent StopSignal = new ManualResetEvent(false);
            internal Thread Worker;
            internal long LastData;
        }
        private sealed class CaptureBuffer
        {
            internal IntPtr Data, Header;
            internal bool Prepared;
        }
        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct WaveFormat
        {
            internal ushort FormatTag, Channels;
            internal uint SamplesPerSecond, AverageBytesPerSecond;
            internal ushort BlockAlign, BitsPerSample, ExtraSize;
            internal static WaveFormat MonoPcm16(int rate)
            {
                WaveFormat format = new WaveFormat();
                format.FormatTag = 1;
                format.Channels = 1;
                format.SamplesPerSecond = (uint)rate;
                format.AverageBytesPerSecond = (uint)(rate * 2);
                format.BlockAlign = 2;
                format.BitsPerSample = 16;
                return format;
            }
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct WaveHeader
        {
            internal IntPtr Data;
            internal uint BufferLength, BytesRecorded;
            internal UIntPtr User;
            internal uint Flags, Loops;
            internal IntPtr Next;
            internal UIntPtr Reserved;
        }
        private static readonly int HeaderSize = Marshal.SizeOf(typeof(WaveHeader));
        [DllImport("winmm.dll")]
        private static extern uint waveInOpen(out IntPtr handle, uint device, ref WaveFormat format,
            IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")]
        private static extern uint waveInPrepareHeader(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")]
        private static extern uint waveInAddBuffer(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")]
        private static extern uint waveInStart(IntPtr handle);
        [DllImport("winmm.dll")]
        private static extern uint waveInReset(IntPtr handle);
        [DllImport("winmm.dll")]
        private static extern uint waveInUnprepareHeader(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")]
        private static extern uint waveInClose(IntPtr handle);
    }
}
