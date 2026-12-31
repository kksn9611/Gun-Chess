using System;
using UnityEngine;

/// <summary>
/// Saved look options of the board: unit outline, unit shading, unit surface, map color. Edited in Tools > Units > Board Look.
/// With every option off the game renders exactly as it did before these options existed.
/// </summary>
public class BoardLook : ScriptableObject
{
    public const string ResourcePath = "Settings/BoardLook";
    public const int SlotCount = 3;

    [Serializable]
    public struct Values
    {
        public bool outline;
        public float outlineWidth; // pixels on a 1080p screen
        public bool innerLines; // also where one body part covers another

        public bool map;
        public float mapMute; // 0 - 1, color taken out of the strong map colors
        public float mapDarken; // 0 - 1

        public bool shade;
        public float shadeBottom; // 0 - 1, darkening at the feet
        public float shadeTop; // 0 - 1, brightening at the head

        public bool tone;
        public float toneShadow; // 0 - 1, from the original flat shadow to two cool steps
        public float toneShine; // 0 - 1, light band on the hair
        public float toneLift; // 0 - 1, brightening of dark clothes
    }

    public Values current;
    public Values[] slots = new Values[SlotCount]; // looks the user saved for comparison
    public bool[] slotUsed = new bool[SlotCount];
    public Shader shader; // referenced here so that builds include it

    /// <summary>Starting point for trying things out</summary>
    public static Values Recommended => new Values
    {
        outline = true, outlineWidth = 0.8f, innerLines = true,
        map = true, mapMute = 0.35f, mapDarken = 0f,
        shade = true, shadeBottom = 0.55f, shadeTop = 0.12f,
        tone = true, toneShadow = 1f, toneShine = 1f, toneLift = 0.5f
    };

    /// <summary>Same numbers with everything switched off: the original look</summary>
    public static Values Off(Values values)
    {
        values.outline = values.map = values.shade = values.tone = false;
        return values;
    }
}
