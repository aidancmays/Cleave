using GameplayTags;
using UnityEngine;

namespace Cleave
{
    /// <summary>One swing landing on something, as the server applies it.</summary>
    public struct MeleeHit
    {
        /// <summary>Who swung (the server's copy of them). Null if they have gone.</summary>
        public Attacker Attacker;
        /// <summary>The weapon they swung.</summary>
        public MeleeWeapon Weapon;
        /// <summary>Where it landed, in world space.</summary>
        public Vector3 Point;
        /// <summary>Which way the swing was moving through it (world space, unit length).</summary>
        public Vector3 Direction;
        public float Damage;
        /// <summary>Impulse along Direction, in N s.</summary>
        public float Knockback;
        /// <summary>A charged attack (held past the weapon's Tap Time).</summary>
        public bool Charged;
        /// <summary>0..1 how full the charge was.</summary>
        public float Charge;
        /// <summary>What kind of damage it is: the weapon's Quick or Charged Damage Type. Null = none set.</summary>
        public GameplayTag DamageType;
        /// <summary>
        /// When it landed on the swinger's screen, on the shared server timeline (Hindsight's NetClock.ViewTime: the
        /// moment of other players the swinger was looking at). Lets the target's guard be judged at that moment.
        /// NaN = unknown (judge it now).
        /// </summary>
        public double ViewTime;
    }
}
