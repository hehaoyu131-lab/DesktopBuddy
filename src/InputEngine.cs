using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace DesktopBuddy
{
    /// <summary>Only transient animation values are retained; this type never receives key codes or text.</summary>
    public sealed class MotionEngine
    {
        private const double TapDuration = 0.14;
        private readonly object sync = new object();
        private readonly Func<double> clock;
        private double leftTapAt = double.NegativeInfinity, rightTapAt = double.NegativeInfinity;
        private double lastMouse = double.NegativeInfinity, lastMove = double.NegativeInfinity;
        private double leftClickAt = double.NegativeInfinity, rightClickAt = double.NegativeInfinity;
        private double wheelAt = double.NegativeInfinity;
        private float targetX, targetY, mouseX, mouseY, mouseBlend, wheelDirection;
        private float leftClickFrom, rightClickFrom, wheelFrom;
        private bool nextRight;

        public MotionEngine() : this(CreateClock()) { }
        public MotionEngine(Func<double> clock)
        {
            if (clock == null) throw new ArgumentNullException("clock");
            this.clock = clock;
        }

        private static Func<double> CreateClock()
        {
            Stopwatch watch = Stopwatch.StartNew();
            return delegate { return watch.Elapsed.TotalSeconds; };
        }

        public double NowSeconds { get { return clock(); } }

        public void KeyPulse()
        {
            lock (sync)
            {
                double now = clock();
                // While using the mouse the left hand handles all typing.
                if (now - lastMouse < 0.28)
                {
                    TriggerTap(ref leftTapAt, now);
                    return;
                }
                if (nextRight)
                {
                    if (now >= rightTapAt + TapDuration)
                    {
                        // Keep very fast input visibly alternating instead of restarting both hands every frame.
                        rightTapAt = now - leftTapAt < 0.065 ? leftTapAt + 0.065 : now;
                    }
                }
                else TriggerTap(ref leftTapAt, now);
                nextRight = !nextRight;
            }
        }

        private static void TriggerTap(ref double started, double now)
        {
            // A pulse is allowed to finish. No input queue or endless typing animation is maintained.
            if (now >= started + TapDuration) started = now;
        }

        public void MouseMove(int dx, int dy)
        {
            if (dx == 0 && dy == 0) return;
            lock (sync)
            {
                lastMouse = lastMove = clock();
                targetX = Clamp(dx * 0.06f, -1, 1);
                targetY = Clamp(dy * 0.06f, -1, 1);
            }
        }

        public void MouseButton(int button)
        {
            lock (sync)
            {
                double now = clock();
                if (button == 0) TriggerPress(ref leftClickAt, ref leftClickFrom, now, 0.17);
                else if (button == 1) TriggerPress(ref rightClickAt, ref rightClickFrom, now, 0.20);
                else if (button == 2) TriggerWheel(now, 0.7f);
                else return;
                lastMouse = now;
            }
        }

        public void MouseWheel(int delta)
        {
            if (delta == 0) return;
            lock (sync)
            {
                lastMouse = clock();
                TriggerWheel(lastMouse, delta > 0 ? 1 : -1);
            }
        }

        private static void TriggerPress(ref double started, ref float from, double now, double duration)
        {
            // Repeated clicks continue from the current hand pose instead of jumping back to rest.
            from = Pulse(now - started, duration, from, 1);
            started = now;
        }

        private void TriggerWheel(double now, float direction)
        {
            // Direction changes pass through the current signed pose, including rapid wheel reversals.
            wheelFrom = Pulse(now - wheelAt, 0.23, wheelFrom, wheelDirection);
            wheelAt = now;
            wheelDirection = direction;
        }

        public void Reset()
        {
            lock (sync) ResetCore();
        }

        private void ResetCore()
        {
            leftTapAt = rightTapAt = lastMouse = lastMove = leftClickAt = rightClickAt = wheelAt = double.NegativeInfinity;
            targetX = targetY = mouseX = mouseY = mouseBlend = wheelDirection = 0;
            leftClickFrom = rightClickFrom = wheelFrom = 0;
            nextRight = false;
        }

        public MotionSnapshot Snapshot(double nowSeconds, float deltaSeconds, bool paused)
        {
            lock (sync)
            {
                if (paused)
                {
                    ResetCore();
                    return new MotionSnapshot { Time = nowSeconds, Paused = true };
                }
                float dt = Clamp(deltaSeconds, 0, 0.1f);
                float blendGoal = nowSeconds - lastMouse < 0.3 ? 1 : 0;
                mouseBlend = Approach(mouseBlend, blendGoal, dt, blendGoal > mouseBlend ? 20 : 9);
                float moveDecay = (float)Math.Exp(-Math.Max(0, nowSeconds - lastMove) * 11);
                mouseX = Approach(mouseX, targetX * moveDecay, dt, 24);
                mouseY = Approach(mouseY, targetY * moveDecay, dt, 24);
                if (Math.Abs(mouseX) < 0.0001f) mouseX = 0;
                if (Math.Abs(mouseY) < 0.0001f) mouseY = 0;
                if (mouseBlend < 0.0001f) mouseBlend = 0;

                // Quiet, deterministic idle details need no timers or background work of their own.
                double blinkPhase = (nowSeconds + 1.3) % 5.2;
                return new MotionSnapshot
                {
                    Time = nowSeconds,
                    LeftTap = Pulse(nowSeconds - leftTapAt, TapDuration),
                    RightTap = Pulse(nowSeconds - rightTapAt, TapDuration) * (1 - mouseBlend),
                    MouseBlend = mouseBlend,
                    MouseX = mouseX,
                    MouseY = mouseY,
                    LeftClick = Pulse(nowSeconds - leftClickAt, 0.17, leftClickFrom, 1),
                    RightClick = Pulse(nowSeconds - rightClickAt, 0.20, rightClickFrom, 1),
                    Wheel = Pulse(nowSeconds - wheelAt, 0.23, wheelFrom, wheelDirection),
                    Blink = blinkPhase >= 5.06,
                    Breath = (float)Math.Sin(nowSeconds * Math.PI * 2 / 4.8),
                    Paused = false
                };
            }
        }

        private static float Pulse(double age, double duration)
        {
            return Pulse(age, duration, 0, 1);
        }
        private static float Pulse(double age, double duration, float from, float peak)
        {
            if (age >= duration) return 0;
            if (age <= 0) return from;
            // A quick press followed by a softer recovery reads as a hand action, not a floating sine wave.
            // Zero end slopes make the peak and return to rest smooth without delaying input feedback.
            const double attack = 0.028;
            if (age < attack) return from + (peak - from) * Smooth01(age / attack);
            return peak * (1 - Smooth01((age - attack) / (duration - attack)));
        }
        private static float Smooth01(double value)
        {
            return (float)(value * value * (3 - 2 * value));
        }
        private static float Approach(float current, float target, float dt, float speed)
        {
            return current + (target - current) * (1 - (float)Math.Exp(-dt * speed));
        }
        private static float Clamp(float value, float low, float high)
        {
            return Math.Max(low, Math.Min(high, value));
        }
    }

    /// <summary>Read-only low-level hooks on a dedicated message thread. No input injection APIs.</summary>
    public sealed class GlobalInputListener : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;
        private const uint WM_QUIT = 0x0012;
        private readonly object lifecycle = new object();
        private readonly MotionEngine engine;
        private HookSession session;
        private string lastError = "";
        private bool disposed;

        private sealed class HookSession
        {
            internal readonly ManualResetEvent Ready = new ManualResetEvent(false);
            internal readonly ManualResetEvent Done = new ManualResetEvent(false);
            internal Thread Thread;
            internal uint ThreadId;
            internal volatile bool Cancelled, Running;
            internal string Error = "";
            internal IntPtr Keyboard, Mouse;
            internal HookProc KeyboardProc, MouseProc;
            internal bool HasPosition;
            internal int X, Y;
        }

        public GlobalInputListener(MotionEngine engine)
        {
            if (engine == null) throw new ArgumentNullException("engine");
            this.engine = engine;
        }

        public bool Running { get { lock (lifecycle) return session != null && session.Running; } }
        public string Error
        {
            get { lock (lifecycle) return session != null && !String.IsNullOrEmpty(session.Error) ? session.Error : lastError; }
        }

        public void Start()
        {
            lock (lifecycle)
            {
                if (disposed) throw new ObjectDisposedException("GlobalInputListener");
                if (session != null)
                {
                    if (!session.Done.WaitOne(0)) return;
                    ReleaseSession(session);
                    session = null;
                }
                engine.Reset();
                lastError = "";
                HookSession current = new HookSession();
                current.Thread = new Thread(delegate() { Run(current); });
                current.Thread.IsBackground = true;
                current.Thread.Name = "DesktopBuddy input events";
                session = current;
                current.Thread.Start();
                if (!current.Ready.WaitOne(5000))
                {
                    current.Cancelled = true;
                    lastError = "输入监听启动超时，请暂停后重新启用。";
                    if (current.ThreadId != 0) PostThreadMessage(current.ThreadId, WM_QUIT, UIntPtr.Zero, IntPtr.Zero);
                }
                else if (!current.Running) lastError = current.Error;
            }
        }

        public void Stop()
        {
            lock (lifecycle)
            {
                HookSession current = session;
                if (current == null) { engine.Reset(); return; }
                current.Cancelled = true;
                if (!current.Done.WaitOne(0) && current.ThreadId != 0)
                    PostThreadMessage(current.ThreadId, WM_QUIT, UIntPtr.Zero, IntPtr.Zero);
                if (current.Done.WaitOne(5000))
                {
                    if (!String.IsNullOrEmpty(current.Error)) lastError = current.Error;
                    ReleaseSession(current);
                    session = null;
                }
                else lastError = "输入监听尚未结束，请退出并重新启动软件。";
                engine.Reset();
            }
        }

        public void Dispose()
        {
            lock (lifecycle)
            {
                if (disposed) return;
                Stop();
                disposed = true;
            }
        }

        private static void ReleaseSession(HookSession current)
        {
            // Done is set immediately before the worker returns; joining finishes its final instructions.
            current.Thread.Join();
            current.Ready.Dispose();
            current.Done.Dispose();
        }

        private void Run(HookSession current)
        {
            try
            {
                current.ThreadId = GetCurrentThreadId();
                MSG message;
                PeekMessage(out message, IntPtr.Zero, 0, 0, 0); // Create the thread's message queue before signaling readiness.
                if (current.Cancelled) return;
                current.KeyboardProc = delegate(int code, IntPtr wParam, IntPtr lParam)
                {
                    try
                    {
                        // Deliberately do not dereference the keyboard structure: no key code is ever read.
                        long kind = wParam.ToInt64();
                        if (code >= 0 && !current.Cancelled && (kind == 0x0100 || kind == 0x0104)) engine.KeyPulse();
                    }
                    catch { current.Error = "部分输入事件处理失败，请暂停后重新启用。"; }
                    return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
                };
                current.MouseProc = delegate(int code, IntPtr wParam, IntPtr lParam)
                {
                    try
                    {
                        if (code >= 0 && !current.Cancelled) OnMouse(current, unchecked((int)wParam.ToInt64()), lParam);
                    }
                    catch { current.Error = "部分鼠标事件处理失败，请暂停后重新启用。"; }
                    return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
                };
                IntPtr module = GetModuleHandle(null);
                current.Keyboard = SetWindowsHookEx(WH_KEYBOARD_LL, current.KeyboardProc, module, 0);
                if (current.Keyboard == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法启动键盘监听");
                current.Mouse = SetWindowsHookEx(WH_MOUSE_LL, current.MouseProc, module, 0);
                if (current.Mouse == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法启动鼠标监听");
                if (current.Cancelled) return;
                current.Running = true;
                current.Ready.Set();
                while (!current.Cancelled)
                {
                    int result = GetMessage(out message, IntPtr.Zero, 0, 0);
                    if (result == 0) break;
                    if (result < 0) throw new Win32Exception(Marshal.GetLastWin32Error(), "输入监听消息循环已停止");
                    TranslateMessage(ref message);
                    DispatchMessage(ref message);
                }
            }
            catch (Exception error) { current.Error = error.Message; }
            finally
            {
                current.Running = false;
                if (current.Keyboard != IntPtr.Zero) UnhookWindowsHookEx(current.Keyboard);
                if (current.Mouse != IntPtr.Zero) UnhookWindowsHookEx(current.Mouse);
                current.Keyboard = current.Mouse = IntPtr.Zero;
                current.HasPosition = false;
                current.X = current.Y = 0;
                engine.Reset();
                current.Ready.Set();
                current.Done.Set();
            }
        }

        private void OnMouse(HookSession current, int kind, IntPtr data)
        {
            if (kind == 0x0200)
            {
                int x = Marshal.ReadInt32(data, 0), y = Marshal.ReadInt32(data, 4);
                if (current.HasPosition)
                {
                    int dx = (int)Math.Max(-2048L, Math.Min(2048L, (long)x - current.X));
                    int dy = (int)Math.Max(-2048L, Math.Min(2048L, (long)y - current.Y));
                    engine.MouseMove(dx, dy);
                }
                // Only the immediately preceding position exists; no trajectory is collected.
                current.X = x; current.Y = y; current.HasPosition = true;
            }
            else if (kind == 0x0201) engine.MouseButton(0);
            else if (kind == 0x0204) engine.MouseButton(1);
            else if (kind == 0x0207) engine.MouseButton(2);
            else if (kind == 0x020A || kind == 0x020E)
                engine.MouseWheel(unchecked((short)((uint)Marshal.ReadInt32(data, 8) >> 16)));
        }

        private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr Window;
            public uint Message;
            public UIntPtr WParam;
            public IntPtr LParam;
            public uint Time;
            public POINT Point;
            public uint Private;
        }
        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, HookProc callback, IntPtr module, uint threadId);
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetMessage(out MSG message, IntPtr window, uint min, uint max);
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PeekMessage(out MSG message, IntPtr window, uint min, uint max, uint remove);
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool TranslateMessage(ref MSG message);
        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessage(ref MSG message);
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostThreadMessage(uint threadId, uint message, UIntPtr wParam, IntPtr lParam);
    }
}
