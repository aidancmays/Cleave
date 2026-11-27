using System;
using System.Collections.Generic;
using GameplayTags;
using UnityEngine;

namespace Cleave
{
    /// <summary>
    /// How well something guards: a shield, or a weapon held up to block (Melee Weapon's Block Profile). Shared asset.
    ///
    /// Holding the guard up (Blocker) takes Blocked Share of each hit that lands on it from in front and at the right
    /// height, up to Max Blocked, and costs stamina for the damage it stops; the knockback still comes through.
    /// Attacking while the guard is up parries instead: for Parry Window seconds a hit is stopped outright (up to Max
    /// Parried) for a flat Parry Stamina, after which the guard is down for Parry Recovery while it comes back up.
    /// </summary>
    [CreateAssetMenu(menuName = "Cleave/Block Profile", fileName = "Block Profile")]
    public class BlockProfile : ScriptableObject
    {
        [Serializable]
        public struct TypeShare
        {
            [Tooltip("A damage type (Gameplay Tag). Its children count too, unless they have their own entry.")]
            public GameplayTag type;
            [Range(0f, 1f)] public float share;
        }

        [Header("Blocking")]
        [Tooltip("Fraction of a hit's damage the guard stops (0.15 a knife, 0.9 a big shield).")]
        [Range(0f, 1f)] [SerializeField] float blockedShare = 0.5f;
        [Tooltip("Blocked Share for particular damage types instead (a shield that turns blades but not hammers).")]
        [SerializeField] List<TypeShare> byDamageType = new List<TypeShare>();
        [Tooltip("The most damage one block can stop, however big the hit. The rest comes through.")]
        [Min(0f)] [SerializeField] float maxBlocked = 20f;
        [Tooltip("Stamina spent for each point of damage the guard stops.")]
        [Min(0f)] [SerializeField] float staminaPerDamage = 0.8f;
        [Tooltip("The least stamina a block costs.")]
        [Min(0f)] [SerializeField] float minStamina = 2f;
        [Tooltip("Multiplies the push and stagger of a blocked hit (1 = all of it).")]
        [Range(0f, 2f)] [SerializeField] float blockedKnockback = 1f;

        [Header("Parrying")]
        [Tooltip("Seconds after the parry starts in which a hit is parried.")]
        [Min(0f)] [SerializeField] float parryWindow = 0.2f;
        [Tooltip("Flat stamina a parry costs, paid when it starts, whatever it stops.")]
        [Min(0f)] [SerializeField] float parryStamina = 10f;
        [Tooltip("The most damage a parry can stop. The rest comes through, with its knockback.")]
        [Min(0f)] [SerializeField] float maxParried = 30f;
        [Tooltip("Seconds a parry takes to come back from its follow-through to the guard, landed or missed: the guard is down until then. Also how long the guard is down after a block it couldn't pay for.")]
        [Min(0f)] [SerializeField] float parryRecovery = 0.5f;

        [Header("Guard")]
        [Tooltip("Seconds to bring the guard up. It stops nothing until it is up.")]
        [Min(0f)] [SerializeField] float raiseTime = 0.2f;
        [Tooltip("Degrees either side of where the player faces that the guard covers (across the ground).")]
        [Range(0f, 180f)] [SerializeField] float guardAngle = 60f;
        [Tooltip("Metres above the eyes the guard covers.")]
        [Min(0f)] [SerializeField] float coversAbove = 0.4f;
        [Tooltip("Metres below the eyes the guard covers. Hits lower than this (at the feet) need a crouch.")]
        [Min(0f)] [SerializeField] float coversBelow = 0.8f;

        [Header("Look")]
        [Tooltip("Weapons: added to where the weapon is held idle (zero = it only turns, where it is). Shields: where it is held while guarding, from the eyes (x right, y up, z forward).")]
        [SerializeField] Vector3 guardOffset = Vector3.zero;
        [Tooltip("How it is turned while guarding. For a weapon (pointing along +Y) the default holds it across the view.")]
        [SerializeField] Vector3 guardEuler = new Vector3(10f, 0f, 80f);
        [Tooltip("Degrees it is then turned about its own length (+Y) while guarding.")]
        [SerializeField] float guardTwist = -90f;
        [Tooltip("Shields only: where it is held while not guarding.")]
        [SerializeField] Vector3 restOffset = new Vector3(-0.34f, -0.4f, 0.42f);
        [SerializeField] Vector3 restEuler = new Vector3(25f, 35f, 0f);
        [Tooltip("Metres it is pushed forward during a parry.")]
        [SerializeField] float parryPush = 0.12f;
        [Tooltip("Degrees a parry turns it through, toward the side of the screen its hand is on (right for a weapon, left for a shield).")]
        [SerializeField] float parrySweep = 100f;
        [Tooltip("Metres a parry carries it toward that side of the screen.")]
        [SerializeField] float parrySide = 0.22f;

        public float BlockedShare => blockedShare;
        public IReadOnlyList<TypeShare> ByDamageType => byDamageType;
        public float MaxBlocked => maxBlocked;
        public float StaminaPerDamage => staminaPerDamage;
        public float MinStamina => minStamina;
        public float BlockedKnockback => blockedKnockback;
        public float ParryWindow => parryWindow;
        public float ParryStamina => parryStamina;
        public float MaxParried => maxParried;
        public float ParryRecovery => parryRecovery;
        public float RaiseTime => raiseTime;
        public float GuardAngle => guardAngle;
        public float CoversAbove => coversAbove;
        public float CoversBelow => coversBelow;
        public float ParryPush => parryPush;
        public float ParrySweep => parrySweep;
        public float ParrySide => parrySide;
        public Vector3 GuardOffset => guardOffset;
        public Quaternion GuardRotation => Quaternion.Euler(guardEuler) * Quaternion.AngleAxis(guardTwist, Vector3.up);

        /// <summary>A shield's guard pose (from the eyes).</summary>
        public WeaponPose GuardPose => new WeaponPose(guardOffset, GuardRotation);

        /// <summary>A weapon's guard pose: turned where it is held (<paramref name="holdOffset"/>), plus Guard Offset.</summary>
        public WeaponPose WeaponGuardPose(Vector3 holdOffset) => new WeaponPose(holdOffset + guardOffset, GuardRotation);

        /// <summary>
        /// <paramref name="guard"/> taken <paramref name="t"/> (0..1) of the way through a parry's follow-through,
        /// toward <paramref name="side"/> (+1 right, -1 left): turned about the view's forward axis and carried out.
        /// </summary>
        public WeaponPose ParryPose(WeaponPose guard, float side, float t)
        {
            float push = Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI * 0.5f);
            guard.Position += new Vector3(side * parrySide * t, 0f, parryPush * push);
            guard.Rotation = Quaternion.AngleAxis(-side * parrySweep * t, Vector3.forward) * guard.Rotation;
            return guard;
        }
        public WeaponPose RestPose => new WeaponPose(restOffset, Quaternion.Euler(restEuler));

        /// <summary>Fraction of damage of <paramref name="type"/> the guard stops: the entry for the type or its nearest
        /// listed parent, else Blocked Share.</summary>
        public float ShareFor(GameplayTag type) => BlockMath.ShareFor(type, blockedShare, byDamageType);

        /// <summary>For setting up profiles from code (editor builders).</summary>
        public void Setup(float share, float maxBlocked, float parryWindow, float maxParried, float raiseTime, float guardAngle, float coversBelow)
        {
            blockedShare = share;
            this.maxBlocked = maxBlocked;
            this.parryWindow = parryWindow;
            this.maxParried = maxParried;
            this.raiseTime = raiseTime;
            this.guardAngle = guardAngle;
            this.coversBelow = coversBelow;
        }

        /// <summary>For setting up profiles from code (editor builders).</summary>
        public void SetTypeShares(params TypeShare[] shares)
        {
            byDamageType = new List<TypeShare>(shares);
        }
    }
}
