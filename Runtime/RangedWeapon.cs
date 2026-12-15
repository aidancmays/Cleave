using GameplayTags;
using UnityEngine;

namespace Cleave
{
    /// <summary>
    /// One kind of bow (or anything drawn and loosed): how long it takes to draw, how hard and fast a shot flies at each
    /// draw, how the aim wanders when held too long, and what drawing costs. Shared asset; put it on the bow's floating
    /// prefab (BowView). An Archer shoots it.
    ///
    /// Holding the attack draws: the draw fills over Draw Time. Letting go shoots, unless the draw is under Min Draw
    /// (then nothing is shot). Damage, speed and knockback go from their low values at Min Draw to their full ones at
    /// full draw. Holding on past full draw makes the aim sway more and more (Sway Build Time), and costs stamina.
    /// </summary>
    [CreateAssetMenu(menuName = "Cleave/Ranged Weapon", fileName = "Ranged Weapon")]
    public class RangedWeapon : ScriptableObject
    {
        [Header("Drawing")]
        [Tooltip("Seconds to draw fully.")]
        [Min(0.05f)] [SerializeField] float drawTime = 0.8f;
        [Tooltip("Letting go with less than this much of a draw (0..1) shoots nothing.")]
        [Range(0f, 1f)] [SerializeField] float minDraw = 0.3f;
        [Tooltip("After a shot, before the next draw can start.")]
        [Min(0f)] [SerializeField] float recoveryTime = 0.35f;
        [Tooltip("Walk speed multiplier while drawing.")]
        [Range(0.1f, 1f)] [SerializeField] float drawingSpeed = 0.6f;

        [Header("Sway (held past full draw)")]
        [Tooltip("Most degrees the aim wanders either way, reached Sway Build Time after full draw.")]
        [Min(0f)] [SerializeField] float maxSway = 2f;
        [Tooltip("Seconds after full draw for the sway to build up to Max Sway.")]
        [Min(0.01f)] [SerializeField] float swayBuildTime = 2.5f;
        [Tooltip("How quickly the aim wanders.")]
        [Min(0f)] [SerializeField] float swayRate = 1.6f;

        [Header("Shot")]
        [Tooltip("Damage at Min Draw.")]
        [Min(0f)] [SerializeField] float damage = 3f;
        [Tooltip("Damage at full draw.")]
        [Min(0f)] [SerializeField] float fullDamage = 10f;
        [Tooltip("Metres per second it leaves at, at Min Draw.")]
        [Min(0.1f)] [SerializeField] float speed = 16f;
        [Tooltip("Metres per second at full draw.")]
        [Min(0.1f)] [SerializeField] float fullSpeed = 42f;
        [Tooltip("Impulse (N s) given to what it hits, at Min Draw and at full draw.")]
        [Min(0f)] [SerializeField] float knockback = 0.5f;
        [Min(0f)] [SerializeField] float fullKnockback = 3f;
        [Tooltip("Gravity on the shot, as a multiple of Physics.gravity.")]
        [Min(0f)] [SerializeField] float gravityScale = 1f;
        [Tooltip("How thick the shot is (sphere cast radius).")]
        [Min(0.005f)] [SerializeField] float radius = 0.03f;
        [Tooltip("Seconds a shot flies before it is given up on.")]
        [Min(0.5f)] [SerializeField] float maxFlightTime = 6f;
        [Tooltip("What kind of damage it does (a Gameplay Tag such as Damage.Pierce). Empty = none.")]
        [SerializeField] GameplayTag damageType;

        [Header("Stamina")]
        [Tooltip("Paid when a draw starts.")]
        [Min(0f)] [SerializeField] float drawStaminaCost = 3f;
        [Tooltip("Paid every second the bow is held at full draw.")]
        [Min(0f)] [SerializeField] float holdStaminaPerSecond = 2f;

        [Header("Holding")]
        [Tooltip("Where the bow floats while not drawn, from the eyes (x right, y up, z forward). Bow prefabs stand along +Y and shoot along +Z.")]
        [SerializeField] Vector3 holdOffset = new Vector3(-0.04f, -0.28f, 0.5f);
        [SerializeField] Vector3 holdEuler = new Vector3(8f, 0f, 75f);
        [Tooltip("Where it is held at full draw.")]
        [SerializeField] Vector3 drawnOffset = new Vector3(-0.08f, -0.06f, 0.55f);
        [SerializeField] Vector3 drawnEuler = new Vector3(0f, 0f, 10f);

        public float DrawTime => drawTime;
        public float MinDraw => minDraw;
        public float RecoveryTime => recoveryTime;
        public float DrawingSpeed => drawingSpeed;
        public float MaxSway => maxSway;
        public float SwayRate => swayRate;
        public float Damage => damage;
        public float FullDamage => fullDamage;
        public float Speed => speed;
        public float FullSpeed => fullSpeed;
        public float Knockback => knockback;
        public float FullKnockback => fullKnockback;
        public float GravityScale => gravityScale;
        public float Radius => radius;
        public float MaxFlightTime => maxFlightTime;
        public GameplayTag DamageType => damageType;
        public float DrawStaminaCost => drawStaminaCost;
        public float HoldStaminaPerSecond => holdStaminaPerSecond;
        public Vector3 HoldOffset => holdOffset;
        public Quaternion HoldRotation => Quaternion.Euler(holdEuler);
        public Vector3 DrawnOffset => drawnOffset;
        public Quaternion DrawnRotation => Quaternion.Euler(drawnEuler);

        /// <summary>Gravity on a shot (Physics.gravity times Gravity Scale).</summary>
        public Vector3 Gravity => Physics.gravity * gravityScale;

        /// <summary>0..1 how far drawn after holding for <paramref name="held"/> seconds.</summary>
        public float DrawFor(float held) => Mathf.Clamp01(held / drawTime);

        /// <summary>Letting go after <paramref name="held"/> seconds shoots (the draw reached Min Draw).</summary>
        public bool Fires(float held) => DrawFor(held) >= minDraw - 1e-5f;

        /// <summary>0..1 how hard the aim sways after holding for <paramref name="held"/> seconds: nothing until full
        /// draw, then building up (eased in) to full over Sway Build Time.</summary>
        public float SwayFor(float held)
        {
            float t = Mathf.Clamp01((held - drawTime) / swayBuildTime);
            return t * t;
        }

        /// <summary>The numbers for a shot let go after holding for <paramref name="held"/> seconds.</summary>
        public ShotSpec ShotFor(float held)
        {
            float draw = DrawFor(held);
            float t = minDraw >= 1f ? 1f : Mathf.Clamp01((draw - minDraw) / (1f - minDraw));
            return new ShotSpec
            {
                Draw = draw,
                Damage = Mathf.Lerp(damage, fullDamage, t),
                Speed = Mathf.Lerp(speed, fullSpeed, t),
                Knockback = Mathf.Lerp(knockback, fullKnockback, t),
            };
        }

        /// <summary>For setting up stand-in bows from code (editor builders).</summary>
        public void Setup(float damage, float fullDamage, float speed, float fullSpeed, GameplayTag damageType)
        {
            this.damage = damage;
            this.fullDamage = fullDamage;
            this.speed = speed;
            this.fullSpeed = fullSpeed;
            this.damageType = damageType;
        }
    }

    /// <summary>One shot's numbers, worked out when the draw is let go.</summary>
    public struct ShotSpec
    {
        /// <summary>0..1 how far the bow was drawn.</summary>
        public float Draw;
        public float Damage;
        /// <summary>Metres per second it leaves at.</summary>
        public float Speed;
        /// <summary>Impulse along its flight, in N s.</summary>
        public float Knockback;
        /// <summary>The Archer's number for the shot, once it has been let go (0 before).</summary>
        public int ShotId;
    }
}
