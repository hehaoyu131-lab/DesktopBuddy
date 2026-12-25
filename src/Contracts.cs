using System;
using System.Drawing;

namespace DesktopBuddy
{
    public sealed class CharacterDefinition
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Kind { get; set; }
        public string ImagePath { get; set; }
        public string BodyColor { get; set; }
        public string HandColor { get; set; }
        public float ImageScale { get; set; }
        public float[] Landmarks { get; set; }
        public Size SpriteSize { get; set; }
        public float ImageOffsetX { get; set; }
        public float ImageOffsetY { get; set; }
        public CharacterDefinition() { ImageScale = 1; BodyColor = "#96B8C5"; HandColor = "#F7D5BF"; }
    }

    // Dimensionless transient pose only. No key codes, text, or input history.
    public sealed class MotionSnapshot
    {
        public double Time;
        public float LeftTap, RightTap;
        public float MouseBlend, MouseX, MouseY;
        public float LeftClick, RightClick, Wheel;
        public bool Blink, Paused;
        public float Breath;
        // Independent, bounded gaze pose. Positive X = screen right; positive Y = down.
        public float EyeX, EyeY, HeadX, HeadY, HairX, HairY;
        public float BlinkAmount;
        // Audio activity only, never speech text or stored audio.
        public float MouthOpen;
    }
}
