using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace DesktopBuddy
{
    public sealed class BuddySettings
    {
        public string CharacterId { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public bool HasPosition { get; set; }
        public float Scale { get; set; }
        public float Amplitude { get; set; }
        public bool TopMost { get; set; }
        public bool Locked { get; set; }
        public bool ClickThrough { get; set; }
        public bool Paused { get; set; }
        public bool Hidden { get; set; }
        public bool HasOpened { get; set; }
        public bool MicrophoneEnabled { get; set; }
        public float MicrophoneSensitivity { get; set; }
        public int MotionProfileVersion { get; set; }
        public BuddySettings() { CharacterId = "cat"; Scale = 0.9f; Amplitude = 1; TopMost = true; MicrophoneEnabled = true; MicrophoneSensitivity = .6f; }
        public void Validate()
        {
            Scale = Clamp(Scale, .55f, 1.7f, .9f);
            Amplitude = Clamp(Amplitude, .2f, 1.8f, 1);
            MicrophoneSensitivity = Clamp(MicrophoneSensitivity, 0, 1, .6f);
            if (String.IsNullOrEmpty(CharacterId)) CharacterId = "cat";
        }
        static float Clamp(float v, float min, float max, float fallback) { return Single.IsNaN(v) || Single.IsInfinity(v) ? fallback : Math.Max(min, Math.Min(max, v)); }
    }
    public sealed class SettingsStore
    {
        readonly string path;
        bool recovered;
        public string Warning { get; private set; }
        public SettingsStore(string directory) { Directory.CreateDirectory(directory); path = Path.Combine(directory, "settings.json"); }
        public BuddySettings Load()
        {
            foreach (string candidate in new string[] { path, path + ".bak" })
            {
                if (!File.Exists(candidate)) continue;
                try
                {
                    if (new FileInfo(candidate).Length > 65536) throw new InvalidDataException();
                    BuddySettings s = new JavaScriptSerializer().Deserialize<BuddySettings>(File.ReadAllText(candidate, Encoding.UTF8));
                    if (s == null) throw new InvalidDataException();
                    s.Validate(); recovered = candidate != path; return s;
                }
                catch { Warning = "设置文件无法读取，已使用备份或默认设置。角色素材不会被删除。"; }
            }
            return new BuddySettings();
        }
        public void Save(BuddySettings settings)
        {
            settings.Validate();
            string temp = path + ".tmp";
            File.WriteAllText(temp, new JavaScriptSerializer().Serialize(settings), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, recovered ? null : path + ".bak");
            else File.Move(temp, path);
            recovered=false;
        }
    }
    public static class Characters
    {
        public static List<CharacterDefinition> BuiltIn()
        {
            return new List<CharacterDefinition> {
                new CharacterDefinition { Id="cat",Kind="cat",Name="麻糬 · 小猫",BodyColor="#B6C9BC",HandColor="#F7D8AC" },
                new CharacterDefinition { Id="dog",Kind="dog",Name="布丁 · 小狗",BodyColor="#C6B3CE",HandColor="#E5B786" },
                new CharacterDefinition { Id="rabbit",Kind="rabbit",Name="棉花 · 小兔",BodyColor="#EAB8C3",HandColor="#FFF1E6" },
                new CharacterDefinition { Id="bear",Kind="bear",Name="可可 · 小熊",BodyColor="#A6BBCD",HandColor="#BB8A68" },
                new CharacterDefinition { Id="boy",Kind="boy",Name="小川 · 男生",BodyColor="#9DBCC2",HandColor="#F3D0B6" },
                new CharacterDefinition { Id="girl",Kind="girl",Name="小夏 · 女生",BodyColor="#C5B3D2",HandColor="#F6D3BD" },
            };
        }
    }
}
