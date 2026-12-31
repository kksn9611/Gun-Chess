using System;
using UnityEngine;

/// <summary>
/// Death motions of the characters, one group per weapon. A dying unit plays any motion of the group its own death clip is in.
/// Filled from Blender by unity_deaths.cs in the Base project.
/// </summary>
public class DeathMotions : ScriptableObject
{
    public const string ResourcePath = "Settings/DeathMotions";

    [Serializable]
    public struct Motion
    {
        public AnimationClip clip;
        public float gunDrop; // seconds after death when the hand opens, in game time (the Dead state plays at 1.5x)
        public Vector3 gunThrow; // speed the gun leaves the hand with: right, up, forward of the unit, m/s
        public float glassesDrop; // seconds after death when the sunglasses come off: at the hit, or when the head lands
        public Vector3 glassesThrow; // like gunThrow, for a unit of scale 1
    }

    [Serializable]
    public struct Group
    {
        public Motion[] motions;
    }

    public Group[] groups = new Group[0];

    /// <summary>Motions that can replace the clip, including itself. Null when it is in no group.</summary>
    public Motion[] Find(AnimationClip clip)
    {
        if (clip == null) return null;
        foreach (Group group in groups)
            foreach (Motion motion in group.motions)
                if (motion.clip == clip) return group.motions;
        return null;
    }
}
