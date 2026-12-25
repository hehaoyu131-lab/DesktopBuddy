using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using DesktopBuddy;

internal static class SettingsTests
{
    private static int checks;
    private static void Require(bool condition, string message)
    {
        checks++;
        if (!condition) throw new Exception(message);
    }
    private static BuddySettings Read(string path)
    {
        return new JavaScriptSerializer().Deserialize<BuddySettings>(File.ReadAllText(path, Encoding.UTF8));
    }

    public static int Main()
    {
        string testBase = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string root = Path.GetFullPath(Path.Combine(testBase, "settings-test-" + Guid.NewGuid().ToString("N")));
        if (!root.StartsWith(testBase, StringComparison.OrdinalIgnoreCase)) return 2;
        try
        {
            SettingsStore store = new SettingsStore(root);
            string path = Path.Combine(root, "settings.json");
            BuddySettings settings = store.Load();
            Require(settings.CharacterId == "cat" && settings.Scale == 0.9f && settings.TopMost,
                "A fresh installation must have usable default settings.");
            Require(String.IsNullOrEmpty(store.Warning), "A fresh installation is not corruption.");
            Require(settings.MicrophoneEnabled && settings.MicrophoneSensitivity == .6f && settings.MotionProfileVersion == 0,
                "Fresh voice settings use the approved default microphone preference and an unset migration marker.");

            settings.CharacterId = "custom-测试"; settings.X = -1850; settings.Y = 370;
            settings.Scale = 1.25f; settings.Amplitude = 1.4f;
            settings.HasPosition = true; settings.TopMost = false; settings.Locked = true;
            settings.ClickThrough = true; settings.Paused = true; settings.Hidden = true; settings.HasOpened = true;
            settings.MicrophoneEnabled = false; settings.MicrophoneSensitivity = .27f; settings.MotionProfileVersion = 1;
            store.Save(settings);
            BuddySettings loaded = new SettingsStore(root).Load();
            Require(loaded.CharacterId == settings.CharacterId && loaded.X == -1850 && loaded.Y == 370 && loaded.HasPosition,
                "Custom character identifiers and negative multi-monitor coordinates must survive restart.");
            Require(loaded.Scale == 1.25f && loaded.Amplitude == 1.4f && !loaded.TopMost && loaded.Locked && loaded.ClickThrough && loaded.Paused && loaded.Hidden && loaded.HasOpened,
                "Appearance, interaction, and window flags must survive restart.");
            Require(!File.Exists(path + ".tmp"), "Successful initial save must not leave an incomplete temporary file.");
            Require(!loaded.MicrophoneEnabled && loaded.MicrophoneSensitivity == .27f && loaded.MotionProfileVersion == 1,
                "Disabled microphone, exact sensitivity and migration marker must survive restart.");
            loaded.CharacterId = "girl";
            store.Save(loaded);
            Require(Read(path + ".bak").CharacterId == "custom-测试", "Replacement must keep the prior complete settings as backup.");
            Require(Read(path).CharacterId == "girl" && !File.Exists(path + ".tmp"), "Replacement must publish the complete new settings.");

            File.WriteAllText(path, "{incomplete", Encoding.UTF8);
            SettingsStore recovery = new SettingsStore(root);
            loaded = recovery.Load();
            Require(loaded.CharacterId == "custom-测试" && loaded.X == -1850, "Corrupt primary settings must recover the last valid backup.");
            Require(!loaded.MicrophoneEnabled && loaded.MicrophoneSensitivity == .27f && loaded.MotionProfileVersion == 1,
                "Backup recovery also preserves the prior microphone preference.");
            Require(!String.IsNullOrEmpty(recovery.Warning), "Corruption recovery must provide a visible explanation.");

            File.WriteAllText(path + ".bak", "null", Encoding.UTF8);
            loaded = new SettingsStore(root).Load();
            Require(loaded.CharacterId == "cat" && loaded.Scale == 0.9f, "Two corrupt files must fall back to safe defaults.");
            File.WriteAllText(path, new string('x', 65537), Encoding.UTF8);
            File.WriteAllText(path + ".bak", "{\"CharacterId\":\"bear\",\"Scale\":0.8}", Encoding.UTF8);
            loaded = new SettingsStore(root).Load();
            Require(loaded.CharacterId == "bear" && loaded.Scale == 0.8f, "Oversized primary data must be rejected and the backup recovered.");

            settings = new BuddySettings { CharacterId = "", Scale = Single.NaN, Amplitude = Single.PositiveInfinity, MicrophoneSensitivity = Single.NaN };
            settings.Validate();
            Require(settings.CharacterId == "cat" && settings.Scale == 0.9f && settings.Amplitude == 1,
                "Non-finite appearance values must never reach window sizing or rendering.");
            Require(settings.MicrophoneSensitivity == .6f, "Non-finite microphone sensitivity uses the safe default.");
            settings.Scale = -100; settings.Amplitude = 100; settings.Validate();
            Require(settings.Scale == 0.55f && settings.Amplitude == 1.8f, "Out-of-range values must clamp at supported limits.");
            settings.Scale = 100; settings.Amplitude = -100; settings.Validate();
            Require(settings.Scale == 1.7f && settings.Amplitude == 0.2f, "Both ends of supported ranges must be enforced.");
            foreach(float invalid in new float[] {Single.PositiveInfinity, Single.NegativeInfinity})
            {
                settings.MicrophoneSensitivity=invalid;settings.Validate();
                Require(settings.MicrophoneSensitivity==.6f,"Infinite sensitivity cannot reach voice gain calculations.");
            }
            settings.MicrophoneSensitivity=-100;settings.Validate();
            Require(settings.MicrophoneSensitivity==0,"Low sensitivity clamps to the supported lower endpoint.");
            settings.MicrophoneSensitivity=100;settings.Validate();
            Require(settings.MicrophoneSensitivity==1,"High sensitivity clamps to the supported upper endpoint.");

            string legacyRoot=Path.Combine(root,"legacy-upgrade");
            SettingsStore legacyStore=new SettingsStore(legacyRoot);
            string legacyPath=Path.Combine(legacyRoot,"settings.json");
            File.WriteAllText(legacyPath,"{\"CharacterId\":\"girl\",\"X\":-900,\"Y\":87,\"HasPosition\":true,\"Scale\":1.15,\"Amplitude\":0.75,\"TopMost\":false,\"Locked\":true,\"ClickThrough\":true,\"Paused\":true,\"Hidden\":true,\"HasOpened\":true}",Encoding.UTF8);
            BuddySettings legacy=legacyStore.Load();
            Require(legacy.CharacterId=="girl"&&legacy.X==-900&&legacy.Y==87&&legacy.HasPosition&&legacy.Scale==1.15f&&legacy.Amplitude==.75f,
                "Loading pre-voice JSON preserves the selected model, position and appearance.");
            Require(!legacy.TopMost&&legacy.Locked&&legacy.ClickThrough&&legacy.Paused&&legacy.Hidden&&legacy.HasOpened,
                "A voice upgrade cannot reset desktop flags or the existing HasOpened preference.");
            Require(legacy.MicrophoneEnabled&&legacy.MicrophoneSensitivity==.6f&&legacy.MotionProfileVersion==0,
                "Absent voice properties migrate through constructor defaults without replacing the old settings.");
            Require(String.IsNullOrEmpty(legacyStore.Warning),"Valid legacy JSON must not be reported as corrupt.");
            legacy.MotionProfileVersion=1;legacy.MicrophoneEnabled=false;legacy.MicrophoneSensitivity=0;legacyStore.Save(legacy);
            BuddySettings migrated=new SettingsStore(legacyRoot).Load();
            Require(!migrated.MicrophoneEnabled&&migrated.MicrophoneSensitivity==0&&migrated.MotionProfileVersion==1,
                "Explicit false/zero values must not be replaced by defaults on migration save or reload.");
            Require(migrated.HasOpened&&migrated.Paused&&migrated.Hidden&&migrated.X==-900&&migrated.CharacterId=="girl",
                "Saving the migration marker must preserve prior preferences.");
            Console.WriteLine("PASS: " + checks + " settings assertions.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine("FAIL: " + error.Message); return 1; }
        finally
        {
            // Delete only this test's newly created, explicitly checked child directory.
            if (root.StartsWith(testBase, StringComparison.OrdinalIgnoreCase) && Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
