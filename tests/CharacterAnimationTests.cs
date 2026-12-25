using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using DesktopBuddy;

// Runs entirely offscreen. It never starts global hooks or injects keyboard/mouse input.
internal static class CharacterAnimationTests
{
    private const int Width = 360, Height = 320;
    private static int checks;

    private sealed class Frame
    {
        internal int[] Pixels;
    }

    private static void Require(bool condition, string message)
    {
        checks++;
        if (!condition) throw new Exception(message);
    }

    private static Frame Render(CharacterRenderer renderer, CharacterDefinition character, MotionSnapshot pose)
    {
        using (Bitmap bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppArgb))
        {
            using (Graphics graphics = Graphics.FromImage(bitmap))
                renderer.Render(graphics, character, pose, 1);
            int[] pixels = new int[Width * Height];
            BitmapData data = bitmap.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < Height; y++)
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), pixels, y * Width, Width);
            }
            finally { bitmap.UnlockBits(data); }
            return new Frame { Pixels = pixels };
        }
    }

    private static int Alpha(int pixel) { return (int)((uint)pixel >> 24); }

    // Ignore tiny antialiasing fluctuations and fully transparent RGB values.
    private static int Different(Frame a, Frame b, Rectangle area)
    {
        int count = 0;
        for (int y = area.Top; y < area.Bottom; y++)
        for (int x = area.Left; x < area.Right; x++)
        {
            int left = a.Pixels[y * Width + x], right = b.Pixels[y * Width + x];
            int aa = Alpha(left), ba = Alpha(right);
            if (aa == 0 && ba == 0) continue;
            int distance = Math.Abs(aa - ba);
            distance += Math.Abs(((left >> 16) & 255) - ((right >> 16) & 255));
            distance += Math.Abs(((left >> 8) & 255) - ((right >> 8) & 255));
            distance += Math.Abs((left & 255) - (right & 255));
            if (distance > 24) count++;
        }
        return count;
    }

    private static int SilhouetteDifference(Frame a, Frame b, Rectangle area)
    {
        int count = 0;
        for (int y = area.Top; y < area.Bottom; y++)
        for (int x = area.Left; x < area.Right; x++)
            if ((Alpha(a.Pixels[y * Width + x]) >= 128) != (Alpha(b.Pixels[y * Width + x]) >= 128)) count++;
        return count;
    }

    private static void CheckTransparency(Frame frame, string id)
    {
        int visible = 0;
        foreach (int pixel in frame.Pixels) if (Alpha(pixel) > 16) visible++;
        Require(visible > 15000 && visible < Width * Height * 0.75,
            id + ": character must be visible and surrounded by substantial transparency.");
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            Require(Alpha(frame.Pixels[y * Width + x]) == 0 &&
                Alpha(frame.Pixels[y * Width + Width - 1 - x]) == 0 &&
                Alpha(frame.Pixels[(Height - 1 - y) * Width + x]) == 0 &&
                Alpha(frame.Pixels[(Height - 1 - y) * Width + Width - 1 - x]) == 0,
                id + ": every corner must be fully transparent.");
        }
    }

    private static MotionSnapshot SettledAfterActivity()
    {
        double time = 0;
        MotionEngine engine = new MotionEngine(delegate { return time; });
        engine.KeyPulse();
        // The approved pulse presses promptly and is already returning by the
        // old 70 ms midpoint. Check visibility in the first display frame.
        time = 0.016;
        MotionSnapshot active = engine.Snapshot(time, 0.016f, false);
        Require(active.LeftTap > 0.5f, "A real keyboard event must visibly reach the first display frame.");
        engine.MouseMove(18, -14);
        engine.MouseButton(0);
        engine.MouseButton(1);
        engine.MouseWheel(120);
        time = 0.056;
        active = engine.Snapshot(time, 0.040f, false);
        Require(active.MouseBlend > 0.5f && active.LeftClick > 0.5f && active.RightClick > 0.5f && active.Wheel > 0.5f,
            "Mouse movement, both buttons, and scrolling must reach the render pose.");
        for (int i = 0; i < 180; i++)
        {
            time += 1.0 / 60;
            active = engine.Snapshot(time, 1f / 60, false);
        }
        Require(active.LeftTap == 0 && active.RightTap == 0 && active.LeftClick == 0 && active.RightClick == 0 && active.Wheel == 0,
            "Input feedback must end after activity stops.");
        Require(active.MouseBlend == 0 && active.MouseX == 0 && active.MouseY == 0,
            "The mouse hand must return to rest after activity stops.");
        // Idle breath and blink are deliberately excluded from the rest-pose comparison.
        active.Breath = 0; active.Blink = false; active.Time = 0;
        return active;
    }

    public static int Main()
    {
        string testBase = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string settingsRoot = Path.GetFullPath(Path.Combine(testBase, "character-settings-" + Guid.NewGuid().ToString("N")));
        if (!settingsRoot.StartsWith(testBase, StringComparison.OrdinalIgnoreCase)) return 2;
        try
        {
            List<CharacterDefinition> characters = Characters.BuiltIn();
            List<CharacterDefinition> fresh = Characters.BuiltIn();
            string[] requiredKinds = {"cat","dog","rabbit","bear","boy","girl"};
            Require(characters.Count == requiredKinds.Length, "Expected six characters.");
            Dictionary<string, CharacterDefinition> byKind = new Dictionary<string, CharacterDefinition>(StringComparer.Ordinal);
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (CharacterDefinition character in characters)
            {
                Require(!String.IsNullOrWhiteSpace(character.Id) && ids.Add(character.Id), "Character IDs must be nonempty and unique.");
                Require(!String.IsNullOrWhiteSpace(character.Kind) && !byKind.ContainsKey(character.Kind), "Built-in characters must have distinct render kinds.");
                byKind.Add(character.Kind, character);
                Require(String.IsNullOrEmpty(character.ImagePath), character.Id + ": built-in characters must work without external image files.");
            }
            foreach (string kind in requiredKinds) Require(byKind.ContainsKey(kind), "Missing required character: " + kind);
            string[] displayNames = { "麻糬", "布丁", "棉花", "可可", "小川", "小夏" };
            for (int i = 0; i < displayNames.Length; i++)
                Require(byKind[requiredKinds[i]].Name.IndexOf(displayNames[i], StringComparison.Ordinal) >= 0,
                    requiredKinds[i] + ": the requested character name must be visible in the catalog.");
            Require(fresh.Count == characters.Count, "The character catalog must remain stable across reloads.");
            for (int i = 0; i < characters.Count; i++)
                Require(characters[i].Id == fresh[i].Id && characters[i].Kind == fresh[i].Kind,
                    "Character IDs, kinds, and order must remain stable across reloads.");
            foreach (string kind in new string[] { "cat", "dog", "rabbit", "bear", "boy", "girl" })
                Require(byKind[kind].Id == kind, "Existing selections must retain their original saved ID: " + kind);

            SettingsStore store = new SettingsStore(settingsRoot);
            foreach (CharacterDefinition character in characters)
            {
                store.Save(new BuddySettings { CharacterId = character.Id, Scale = 1.1f, Amplitude = 0.85f });
                BuddySettings restored = new SettingsStore(settingsRoot).Load();
                Require(restored.CharacterId == character.Id && restored.Scale == 1.1f && restored.Amplitude == 0.85f,
                    character.Id + ": selection and appearance must survive a settings reload.");
            }

            Rectangle all = new Rectangle(0, 0, Width, Height);
            Rectangle headArea = new Rectangle(20, 0, 320, 190);
            Dictionary<string, Frame> idleFrames = new Dictionary<string, Frame>();
            MotionSnapshot settled = SettledAfterActivity();
            using (CharacterRenderer renderer = new CharacterRenderer())
            {
                Console.WriteLine("CHARACTER FRAME DIFFERENCES (pixels with material RGBA changes)");
                Console.WriteLine("id typing mouse left-click right-click wheel-up wheel-down blink simultaneous");
                foreach (CharacterDefinition character in characters)
                {
                    Frame idle = Render(renderer, character, new MotionSnapshot());
                    idleFrames.Add(character.Id, idle);
                    CheckTransparency(idle, character.Id);
                    Frame typing = Render(renderer, character, new MotionSnapshot { LeftTap = 1, RightTap = 0.7f });
                    Frame moving = Render(renderer, character, new MotionSnapshot { MouseBlend = 1, MouseX = 0.85f, MouseY = -0.65f });
                    Frame mouseRest = Render(renderer, character, new MotionSnapshot { MouseBlend = 1 });
                    Frame leftClick = Render(renderer, character, new MotionSnapshot { MouseBlend = 1, LeftClick = 1 });
                    Frame rightClick = Render(renderer, character, new MotionSnapshot { MouseBlend = 1, RightClick = 1 });
                    Frame wheelUp = Render(renderer, character, new MotionSnapshot { MouseBlend = 1, Wheel = 1 });
                    Frame wheelDown = Render(renderer, character, new MotionSnapshot { MouseBlend = 1, Wheel = -1 });
                    Frame blink = Render(renderer, character, new MotionSnapshot { Blink = true });
                    Frame simultaneous = Render(renderer, character, new MotionSnapshot { MouseBlend = 1, LeftTap = 1 });
                    int typeDelta = Different(idle, typing, all), mouseDelta = Different(mouseRest, moving, all);
                    int leftDelta = Different(mouseRest, leftClick, all), rightDelta = Different(mouseRest, rightClick, all);
                    int upDelta = Different(mouseRest, wheelUp, all), downDelta = Different(mouseRest, wheelDown, all);
                    int blinkDelta = Different(idle, blink, headArea), simultaneousDelta = Different(mouseRest, simultaneous, all);
                    Console.WriteLine(String.Join(" ", new string[] { character.Id, typeDelta.ToString(), mouseDelta.ToString(), leftDelta.ToString(), rightDelta.ToString(), upDelta.ToString(), downDelta.ToString(), blinkDelta.ToString(), simultaneousDelta.ToString() }));
                    Require(typeDelta > 100, character.Id + ": typing must visibly animate the hands and keyboard.");
                    Require(mouseDelta > 100, character.Id + ": moving the mouse must change the render pose.");
                    Require(leftDelta > 10 && rightDelta > 10, character.Id + ": both mouse buttons need visible feedback.");
                    Require(Different(leftClick, rightClick, all) > 10, character.Id + ": left and right clicks need distinguishable feedback.");
                    Require(upDelta > 10 && downDelta > 10 && Different(wheelUp, wheelDown, all) > 10,
                        character.Id + ": both wheel directions need distinguishable feedback.");
                    Require(blinkDelta > 10, character.Id + ": eyes must visibly blink.");
                    Require(simultaneousDelta > 100, character.Id + ": typing must remain visible while the right hand uses the mouse.");
                    Require(Different(idle, Render(renderer, character, settled), all) == 0,
                        character.Id + ": ended input must return to the original rest pose.");
                }

                Console.WriteLine("CHARACTER HEAD DIVERSITY (pair: RGBA pixels, alpha-silhouette pixels)");
                int silhouetteTotal = 0, changedSilhouettePairs = 0, pairs = 0;
                for (int i = 0; i < requiredKinds.Length; i++)
                for (int j = i + 1; j < requiredKinds.Length; j++)
                {
                    CharacterDefinition a = byKind[requiredKinds[i]], b = byKind[requiredKinds[j]];
                    int colors = Different(idleFrames[a.Id], idleFrames[b.Id], headArea);
                    int silhouette = SilhouetteDifference(idleFrames[a.Id], idleFrames[b.Id], headArea);
                    Console.WriteLine(a.Id + " / " + b.Id + ": " + colors + ", " + silhouette);
                    Require(colors > 1000, "Character heads must have substantially different visible designs: " + a.Id + " / " + b.Id);
                    silhouetteTotal += silhouette; pairs++;
                    if (silhouette > 100) changedSilhouettePairs++;
                }
                // Report individual outlines for visual review; shared anatomy is allowed.
                Require(silhouetteTotal > 1000, "Character designs must introduce real outline differences, not only recoloring.");
                Console.WriteLine("Silhouette diversity: " + changedSilhouettePairs + "/" + pairs + " pairs exceed 100 pixels; total=" + silhouetteTotal + ".");

                // Visit the complete catalog a second time to exercise layer-cache eviction/recreation.
                foreach (CharacterDefinition character in characters)
                    Require(Different(idleFrames[character.Id], Render(renderer, character, new MotionSnapshot()), all) == 0,
                        character.Id + ": switching through the full catalog must preserve the same character image.");

                Stopwatch renderTime = new Stopwatch();
                int rendered = 0;
                using (Bitmap surface = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb))
                using (Graphics graphics = Graphics.FromImage(surface))
                {
                    foreach (CharacterDefinition character in characters)
                    {
                        renderer.Render(graphics, character, new MotionSnapshot(), 1);
                        for (int i = 0; i < 30; i++)
                        {
                            MotionSnapshot pose = new MotionSnapshot { LeftTap = (i % 4) / 3f, MouseBlend = 1, MouseX = (i % 7 - 3) / 3f, Blink = i == 29 };
                            renderTime.Start();
                            graphics.Clear(Color.Transparent);
                            renderer.Render(graphics, character, pose, 1);
                            renderTime.Stop(); rendered++;
                        }
                    }
                }
                Console.WriteLine("Render timing (informational): " + rendered + " warmed 360x320 frames, " +
                    (renderTime.Elapsed.TotalMilliseconds / rendered).ToString("0.000", CultureInfo.InvariantCulture) + " ms/frame.");
            }
            Console.WriteLine("PASS: " + checks + " character/render/settings assertions across " + characters.Count + " built-in characters.");
            Console.WriteLine("Scope: offscreen renderer and local persistence. This does not certify live desktop hooks or focus behavior.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine("FAIL: " + error.Message); return 1; }
        finally
        {
            // Only this test's newly created, resolved child directory can be removed.
            if (settingsRoot.StartsWith(testBase, StringComparison.OrdinalIgnoreCase) && Directory.Exists(settingsRoot))
                Directory.Delete(settingsRoot, true);
        }
    }
}
