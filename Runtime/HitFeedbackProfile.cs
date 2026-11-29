using System;
using System.Collections.Generic;
using GameplayTags;
using UnityEngine;

namespace Cleave
{
    /// <summary>
    /// How blows look, sound and feel (HitFeedback plays it): a sound at the contact point picked by what was hit and
    /// the damage type, a quick flash on what was struck, a burst of sparks, and, for the player who swung, a moment of
    /// hitstop and a small camera kick. Each part can be turned off on its own.
    /// </summary>
    [CreateAssetMenu(menuName = "Cleave/Hit Feedback Profile", fileName = "Hit Feedback")]
    public class HitFeedbackProfile : ScriptableObject
    {
        [Serializable]
        public struct TypeSounds
        {
            [Tooltip("This damage type and its children (the nearest listed parent wins).")]
            public GameplayTag type;
            public AudioClip[] clips;
        }

        [Header("Sound")]
        public bool sounds = true;
        [Tooltip("Hits on something that takes damage, by damage type.")]
        public List<TypeSounds> hitSounds = new List<TypeSounds>();
        [Tooltip("Hits whose type isn't listed above (or untyped).")]
        public AudioClip[] defaultHitSounds;
        [Tooltip("Clanks: the blade meeting anything that doesn't take damage (walls, the floor, props).")]
        public AudioClip[] worldSounds;
        [Tooltip("A raised guard taking a blow.")]
        public AudioClip[] blockSounds;
        [Tooltip("A parry.")]
        public AudioClip[] parrySounds;
        [Range(0f, 1f)] public float volume = 0.85f;
        [Tooltip("Charged blows are this much louder (times Volume, capped at 1).")]
        [Min(1f)] public float chargedVolume = 1.2f;
        [Tooltip("Each sound's pitch is picked between these.")]
        public Vector2 pitch = new Vector2(0.9f, 1.1f);
        [Tooltip("Heard up to this far away (metres).")]
        [Min(1f)] public float maxDistance = 25f;

        [Header("Flash")]
        [Tooltip("Tint what was struck for a moment.")]
        public bool flash = true;
        public Color flashColor = new Color(1f, 0.95f, 0.85f, 1f);
        [Tooltip("0..1 how far toward Flash Color it goes at the start.")]
        [Range(0f, 1f)] public float flashStrength = 0.75f;
        [Min(0.01f)] public float flashTime = 0.1f;

        [Header("Sparks")]
        public bool sparks = true;
        [Tooltip("Optional. Empty = a plain unlit material is made.")]
        public Material sparkMaterial;
        [Tooltip("Sparks off anything that clanks (walls, the floor, props, guards).")]
        public Color sparkColor = new Color(1f, 0.85f, 0.45f, 1f);
        [Tooltip("The burst off something that takes damage.")]
        public Color hitSparkColor = new Color(0.45f, 0.05f, 0.04f, 1f);
        [Min(0)] public int sparkCount = 10;
        [Min(0)] public int hitSparkCount = 6;
        [Min(0f)] public float sparkSpeed = 3.5f;
        [Min(0.01f)] public float sparkLife = 0.22f;
        [Min(0.001f)] public float sparkSize = 0.025f;
        [Min(0f)] public float sparkGravity = 9f;

        [Header("Hitstop (the player who swung)")]
        public bool hitstop = true;
        [Min(0f)] public float hitstopTime = 0.06f;
        [Min(0f)] public float chargedHitstopTime = 0.09f;
        [Tooltip("Also stop for a moment when the blade clanks (meets anything that doesn't take damage).")]
        public bool hitstopOnWorld = true;

        [Header("Camera Kick (the player who swung)")]
        public bool cameraKick = true;
        [Tooltip("Degrees the view is knocked.")]
        [Min(0f)] public float kickDegrees = 1.2f;
        [Min(0f)] public float chargedKickDegrees = 2.2f;
        [Tooltip("How quickly the view settles back (per second).")]
        [Min(1f)] public float kickReturn = 16f;

        [Header("Camera Kick (the player who was hit)")]
        public bool hurtKick = true;
        [Tooltip("Degrees per point of damage that gets through.")]
        [Min(0f)] public float hurtKickPerDamage = 0.12f;
        [Tooltip("Least and most degrees a hit kicks the view.")]
        public Vector2 hurtKickRange = new Vector2(1f, 5f);
        [Tooltip("A blow taken on the guard kicks this much (degrees).")]
        [Min(0f)] public float guardKickDegrees = 0.8f;

        /// <summary>The sounds for a blow (null or empty = none).</summary>
        public AudioClip[] SoundsFor(in Impact impact)
        {
            if (impact.Kind == ImpactKind.Parried && parrySounds != null && parrySounds.Length > 0) return parrySounds;
            if (impact.Kind == ImpactKind.Blocked || impact.Kind == ImpactKind.Parried)
                return blockSounds != null && blockSounds.Length > 0 ? blockSounds : worldSounds;
            if (impact.Clanks) return worldSounds;
            int index = TypeIndex(impact.DamageType);
            return index >= 0 ? hitSounds[index].clips : defaultHitSounds;
        }

        /// <summary>Degrees the view of a player who was hit is kicked (0 = none).</summary>
        public float HurtKickFor(in Impact impact)
        {
            if (!hurtKick) return 0f;
            if (impact.Kind == ImpactKind.Blocked || impact.Kind == ImpactKind.Parried) return guardKickDegrees;
            if (impact.Kind != ImpactKind.Target) return 0f;
            return Mathf.Clamp(impact.Damage * hurtKickPerDamage, hurtKickRange.x, Mathf.Max(hurtKickRange.x, hurtKickRange.y));
        }

        /// <summary>The Hit Sounds entry for a damage type: its own, or its nearest listed parent's (-1 = none).</summary>
        public int TypeIndex(GameplayTag type)
        {
            for (int up = 0; type != null && up < 32; up++, type = type.Parent)
                for (int i = 0; i < hitSounds.Count; i++)
                    if (hitSounds[i].type == type) return i;
            return -1;
        }
    }
}
