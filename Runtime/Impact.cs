using System;
using GameplayTags;
using UnityEngine;

namespace Cleave
{
    /// <summary>What a blow met.</summary>
    public enum ImpactKind : byte
    {
        /// <summary>Something that takes hits (a Hittable or a loose body): flesh, wood.</summary>
        Target,
        /// <summary>Something solid that stopped the swing: a wall, the floor.</summary>
        World,
        /// <summary>A raised guard took it.</summary>
        Blocked,
        /// <summary>A parry stopped it.</summary>
        Parried,
    }

    /// <summary>One blow landing somewhere, as every machine hears of it: for hit sounds, sparks, flashes and shakes
    /// (<see cref="Impacts"/>, HitFeedback).</summary>
    public struct Impact
    {
        public ImpactKind Kind;
        /// <summary>Where, in world space.</summary>
        public Vector3 Point;
        /// <summary>The surface's facing there (zero if not known).</summary>
        public Vector3 Normal;
        /// <summary>Which way the blow was moving (zero if not known).</summary>
        public Vector3 Direction;
        /// <summary>What kind of damage it was (null = untyped).</summary>
        public GameplayTag DamageType;
        public bool Charged;
        /// <summary>The player who swung (null for a monster's blow, or if they have gone).</summary>
        public Attacker Attacker;
        /// <summary>What was struck: the Hittable's object, a loose body, the guarding player. Null for the world, or
        /// if this machine doesn't know it.</summary>
        public GameObject Target;

        /// <summary>The blow came from this machine's own player (hitstop and camera kick are for them).</summary>
        public bool Mine => Attacker != null && Attacker.IsSpawned && Attacker.IsOwner;
    }

    /// <summary>Every blow on this machine, swung by a player (Attacker), met by a guard (Blocker), or raised by game
    /// code for its own attacks (a monster's claw) with <see cref="Raise"/>.</summary>
    public static class Impacts
    {
        public static event Action<Impact> Landed;

        public static void Raise(in Impact impact) => Landed?.Invoke(impact);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Landed = null;
    }
}
