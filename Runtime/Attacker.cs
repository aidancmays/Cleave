using System;
using System.Collections.Generic;
using GameplayTags;
using Hindsight;
using Unity.Netcode;
using UnityEngine;

namespace Cleave
{
    /// <summary>Where an Attacker is in an attack.</summary>
    public enum AttackPhase : byte
    {
        Idle,
        /// <summary>The attack is held down: pulling back, and charging once past the weapon's Tap Time.</summary>
        WindingUp,
        Swinging,
        /// <summary>After a swing, before the next one can start.</summary>
        Recovering,
    }

    /// <summary>
    /// Lets a networked player swing a melee weapon: tap the attack for a quick swing, hold it to wind up a charged
    /// one. Put it on the player root (with a NetworkObject) and give it the eyes (Aim). Nothing here reads input:
    /// the owner's input code sets <see cref="TriggerHeld"/> every frame, and whatever equips weapons calls
    /// <see cref="Hold"/> on every machine with the weapon's floating prefab (a WeaponView).
    ///
    /// The owner runs the attack, so it answers at once. Hits are physical: each frame of a swing the drawn blade
    /// (the WeaponView's hilt to tip, stretched to the weapon's Reach) is swept from where it was to where it is, in
    /// sub-steps so a fast swing can't pass through anything, and a hit lands where the blade meets a collider. A wall
    /// stops the swing and throws it back (recoil). The owner tells the server what it hit; the server checks it
    /// loosely and applies it to the target's Hittable (or knocks a loose rigidbody about). A Hittable with
    /// ServerDecides is swept by the server instead, on its own copy of the swing. Everyone else is told when a
    /// charge starts and when a swing goes, and moves their copy of the floating weapon the same way. Every blow is
    /// raised on every machine through <see cref="Impacts"/>, for sounds and effects.
    ///
    /// Stamina: set <see cref="PayStamina"/> (owner) to pay each swing's cost; returning false cancels the swing.
    /// <see cref="CanStart"/> can refuse a wind-up (exhausted, say).
    /// </summary>
    [DisallowMultipleComponent]
    public class Attacker : NetworkBehaviour
    {
        [Tooltip("The eyes: swings sweep from here, and the weapon floats in front of it. Usually the head or camera.")]
        [SerializeField] Transform aim;
        [Tooltip("Optional. The weapon goes in here (a child of Aim). Empty = one is made under Aim.")]
        [SerializeField] Transform weaponAnchor;
        [Tooltip("What swings can hit (walls included, so they stop swings).")]
        [SerializeField] LayerMask hitMask = Physics.DefaultRaycastLayers;
        [Tooltip("Layers that Hurtbox colliders (trigger hit zones that follow a body's pose) are on. Only colliders with a Hurtbox count on these layers.")]
        [SerializeField] LayerMask hurtboxMask = 1 << 2; // Ignore Raycast
        [Tooltip("Knock networked rigidbodies that have no Hittable (loose props) about when hit.")]
        [SerializeField] bool pushLooseBodies = true;
        [Tooltip("The server accepts hits this much further than the weapon's reach, for lag.")]
        [Min(0f)] [SerializeField] float reachTolerance = 1.5f;

        [Header("Swept Blade")]
        [Tooltip("Stretch the swept blade along its own line until its tip is the weapon's Reach from the eyes (the floating weapon is drawn small, close to the view). Off: only the blade as drawn hits (and the crosshair check reaches as far as it does).")]
        [SerializeField] bool stretchToReach = true;
        [Tooltip("Most degrees the blade turns between two sweeps; faster swings are cut into more sub-steps.")]
        [Range(0.5f, 20f)] [SerializeField] float maxStepDegrees = 4f;
        [Tooltip("A wall in the blade's way stops the swing and throws it back.")]
        [SerializeField] bool recoilOnWalls = true;
        [Tooltip("How far back (in swing progress) a recoil throws the weapon.")]
        [Range(0f, 0.5f)] [SerializeField] float recoilBack = 0.12f;
        [Tooltip("Surfaces facing up more than this (normal's y) are floors: they end the swing's hits but don't throw it back.")]
        [Range(0f, 1f)] [SerializeField] float floorNormalY = 0.65f;

        [Header("Aim")]
        [Tooltip("A charged swing also hits whatever takes damage on the crosshair (within Reach, nothing solid in the way) as soon as it can hit, at full damage, as well as what the blade sweeps through.")]
        [SerializeField] bool aimChargedSwings = true;
        [Tooltip("The same for quick swings.")]
        [SerializeField] bool aimQuickSwings;
        [Tooltip("Quick swings hit whatever takes damage on the crosshair (within Reach, nothing solid in the way) as the blade crosses the middle of the view, so a swing at what is aimed at never slips past it. (Aim Quick Swings does it at once instead.)")]
        [SerializeField] bool aimQuickSwingsAtCentre = true;
        [Tooltip("Radius (metres) of the cast along the crosshair.")]
        [Min(0.01f)] [SerializeField] float aimRadius = 0.15f;
        [Tooltip("An attack pressed this long before the last one has recovered still starts once it has.")]
        [Min(0f)] [SerializeField] float queueTime = 0.25f;

        [Header("Look")]
        [Tooltip("What a Spin turns round. Empty = this object (the player root).")]
        [SerializeField] Transform spinBody;

        [Tooltip("How far (metres) the idle weapon drifts.")]
        [Min(0f)] [SerializeField] float idleSway = 0.008f;
        [Tooltip("How far (metres) the weapon shakes at its hardest, just before a held charge swings by itself. It builds up from nothing as the charge is held.")]
        [Min(0f)] [SerializeField] float maxShake = 0.02f;
        [Tooltip("How far (degrees) the weapon twists as it shakes at its hardest.")]
        [Min(0f)] [SerializeField] float maxShakeTwist = 4f;
        [Tooltip("How quickly the drawn weapon follows its pose while swinging, and otherwise.")]
        [Min(1f)] [SerializeField] float swingFollow = 45f;
        [Min(1f)] [SerializeField] float follow = 18f;
        [Tooltip("Draw each swing's swept blade in the Scene view (green: a target, red: something solid).")]
        [SerializeField] bool drawCasts;

        [Header("Tags")]
        [Tooltip("Optional. Held on every machine while winding up or swinging.")]
        [SerializeField] GameplayTag attackingTag;
        [Tooltip("Holding any of these (or their children) stops attacks and cancels a wind-up: knocked out, dead...")]
        [SerializeField] List<GameplayTag> blockedBy = new List<GameplayTag>();

        readonly NetworkVariable<bool> windingUp = new(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        TagHolder tags;
        Blocker blocker;
        bool attackingTagAdded;
        WeaponView view;
        MeleeWeapon weapon;

        AttackPhase phase;
        float phaseStart;
        float windStart;
        SwingSpec spec;
        bool mirrored;
        bool nextMirrored;
        float startProgress;
        float progress;
        float lastProgress;
        float spun;
        int landed;
        bool sweepDone;
        bool lastTrigger;
        float queuedAt = float.NegativeInfinity;
        WeaponPose shown;
        bool hasShown;
        readonly HashSet<Component> struck = new HashSet<Component>();
        readonly HashSet<ulong> serverHits = new HashSet<ulong>();
        BladeFrame lastBlade;
        bool hasLastBlade;
        bool aimed;
        float frozenUntil = float.NegativeInfinity;
        WeaponPose recoverFrom;
        static readonly RaycastHit[] casts = new RaycastHit[32];
        static readonly RaycastHit[] hurtboxCasts = new RaycastHit[16];
        static readonly IComparer<RaycastHit> byDistance = Comparer<RaycastHit>.Create((a, b) => a.distance.CompareTo(b.distance));

        /// <summary>Owner: is the attack button down this frame? Set it every frame from input.</summary>
        public bool TriggerHeld { get; set; }

        /// <summary>Owner: while true no attack starts and a wind-up is dropped without swinging (carrying something,
        /// a menu open...).</summary>
        public bool Suppressed { get; set; }

        /// <summary>Owner: pays a swing's stamina cost when it is let go. False = it can't be paid, no swing.</summary>
        public Func<float, bool> PayStamina { get; set; }

        /// <summary>Owner: asked before a wind-up starts. False = no attack.</summary>
        public Func<bool> CanStart { get; set; }

        /// <summary>Owner: multiplies every swing's damage (a strength bonus, a buff).</summary>
        public float DamageMultiplier { get; set; } = 1f;

        /// <summary>
        /// Owner: multiplies every swing's damage on top of <see cref="DamageMultiplier"/>, for what the held weapon is
        /// like (its material, a blessing or curse), so stat scaling and item quality can be set by different code.
        /// </summary>
        public float WeaponDamageMultiplier { get; set; } = 1f;

        /// <summary>
        /// Server: a reported hit's damage is capped at this many times the weapon's strongest swing (full charge plus
        /// overcharge), so a client can't claim wild numbers. Raise it when multipliers can stack higher.
        /// </summary>
        public float DamageClaimLimit { get; set; } = 2f;

        /// <summary>A swing went (every machine), for sounds and effects.</summary>
        public event Action<SwingSpec> Swung;

        /// <summary>Owner: a swing touched something. True = a target (Hittable or loose body), false = something solid
        /// that stopped it there (a wall). For hit sounds, sparks and screen shake (or use <see cref="Impacts"/>, which
        /// every machine hears).</summary>
        public event Action<Collider, Vector3, bool> Contact;

        /// <summary>Server: one of this attacker's swings struck a Hittable (after the hit was checked), for wearing the
        /// weapon down and the like.</summary>
        public event Action<MeleeHit> ServerLanded;

        /// <summary>Every machine: a wall threw the swing back, at this point.</summary>
        public event Action<Vector3> Recoiled;

        /// <summary>Every machine: <see cref="ServerInterrupt"/> threw this attacker off for that many seconds.</summary>
        public event Action<float> Interrupted;

        /// <summary>Stretch the swept blade to the weapon's Reach (true), or hit only with the blade as drawn (false), when
        /// the weapon models are drawn at their real size.</summary>
        public bool StretchToReach
        {
            get => stretchToReach;
            set => stretchToReach = value;
        }

        /// <summary>The blade as drawn now, hilt to tip (stretched to Reach), in world space. False with no weapon.</summary>
        public bool TryGetBlade(out BladeFrame blade)
        {
            blade = default;
            if (view == null || weapon == null) return false;
            view.Blade(out Vector3 hilt, out Vector3 tip);
            Vector3 eye = Aim.position;
            if (stretchToReach)
            {
                float reach = spec.Style == SwingStyle.Thrust && phase == AttackPhase.Swinging ? weapon.Reach + weapon.ThrustReachBonus : weapon.Reach;
                tip = SwingMath.StretchToReach(eye, hilt, tip, reach);
            }
            blade = new BladeFrame(eye, hilt, tip);
            return true;
        }

        /// <summary>Owner: holds the swing still for a moment (hitstop). Only this machine's view of it stops.</summary>
        public void Freeze(float seconds)
        {
            if (seconds <= 0f) return;
            frozenUntil = Mathf.Max(frozenUntil, Time.time + seconds);
        }

        /// <summary>The swing is held still by <see cref="Freeze"/>.</summary>
        public bool Frozen => Time.time < frozenUntil;

        public Transform Aim => aim != null ? aim : transform;

        /// <summary>What the held weapon (and a Blocker's shield) floats in, under Aim.</summary>
        public Transform WeaponAnchor => weaponAnchor;

        /// <summary>0..1 how far the current attack is through its swing and recovery together (1 when idle, 0 while
        /// winding up). A Blocker lets the guard come up near the end of it.</summary>
        public float AttackDone => BlockMath.AttackDone(phase, Time.time - phaseStart, spec.Duration, spec.Recovery);

        /// <summary>Every machine (a Blocker sets these): 0..1 how far the idle weapon is moved to Guard Pose.</summary>
        public float GuardBlend { get; set; }

        /// <summary>Where the weapon is held while guarding (from the eyes), with Guard Blend.</summary>
        public WeaponPose GuardPose { get; set; }
        public AttackPhase Phase => phase;
        public MeleeWeapon Weapon => weapon;
        public WeaponView Held => view;

        /// <summary>Seconds the current wind-up has been held (0 when not winding up).</summary>
        public float HeldFor => phase == AttackPhase.WindingUp ? Time.time - windStart : 0f;

        /// <summary>0..1 how full the charge is while winding up (0 otherwise).</summary>
        public float Charge => phase == AttackPhase.WindingUp && weapon != null ? SwingMath.Charge(HeldFor, weapon.TapTime, weapon.ChargeTime) : 0f;

        /// <summary>Winding up past Tap Time: the swing will be a charged one.</summary>
        public bool IsCharging => phase == AttackPhase.WindingUp && weapon != null && HeldFor >= weapon.TapTime;

        /// <summary>Walk speed multiplier for the attack (slower while charging).</summary>
        public float SpeedMultiplier => IsCharging ? weapon.ChargingSpeed : 1f;

        /// <summary>False while winding up or swinging.</summary>
        public bool CanSprint => phase == AttackPhase.Idle || phase == AttackPhase.Recovering;

        /// <summary>False while the player has a Blocked By tag.</summary>
        public bool CanAttack
        {
            get
            {
                if (tags == null) return true;
                foreach (GameplayTag tag in blockedBy)
                    if (tags.Has(tag)) return false;
                return true;
            }
        }

        void Awake()
        {
            tags = GetComponent<TagHolder>();
            blocker = GetComponent<Blocker>();
            if (weaponAnchor == null)
            {
                weaponAnchor = new GameObject("Weapon Anchor").transform;
                weaponAnchor.SetParent(Aim, false);
            }
        }

        public override void OnNetworkSpawn()
        {
            if (!IsOwner) windingUp.OnValueChanged += OnWindingUpChanged;
        }

        public override void OnNetworkDespawn()
        {
            windingUp.OnValueChanged -= OnWindingUpChanged;
        }

        /// <summary>
        /// Every machine: puts a weapon's floating prefab in view (an instance of it, without its colliders and
        /// rigidbodies), or takes the current one away with null. Drops any attack in progress. Returns the instance.
        /// </summary>
        public WeaponView Hold(WeaponView prefab)
        {
            DropAttack();
            if (view != null) Destroy(view.gameObject);
            view = null;
            weapon = null;
            hasShown = false;
            if (prefab == null) return null;

            view = Instantiate(prefab, weaponAnchor, false);
            view.name = prefab.name;
            foreach (Joint joint in view.GetComponentsInChildren<Joint>(true)) DestroyImmediate(joint);
            foreach (Collider collider in view.GetComponentsInChildren<Collider>(true)) DestroyImmediate(collider);
            foreach (Rigidbody body in view.GetComponentsInChildren<Rigidbody>(true)) DestroyImmediate(body);
            weapon = view.Weapon;
            if (weapon == null) Debug.LogWarning($"Cleave: '{prefab.name}' has no Melee Weapon on its Weapon View, so it can't swing.", prefab);
            else
            {
                shown = SwingMath.Idle(weapon);
                hasShown = true;
                Apply(shown);
            }
            return view;
        }

        void Update()
        {
            if (!IsSpawned) return;
            // Hitstop: the swing's clock stands still.
            if (Frozen && phase == AttackPhase.Swinging) phaseStart += Time.deltaTime;
            if (IsOwner) UpdateOwner();
            else
            {
                UpdateProgress();
                if (phase == AttackPhase.Recovering && Time.time - phaseStart >= spec.Recovery) phase = AttackPhase.Idle;
            }
            UpdateTag();
        }

        void LateUpdate()
        {
            if (view == null || weapon == null) return;
            if (!Frozen || phase != AttackPhase.Swinging)
            {
                WeaponPose target = TargetPose();
                float rate = phase == AttackPhase.Swinging ? swingFollow : follow;
                shown = hasShown ? WeaponPose.Lerp(shown, target, 1f - Mathf.Exp(-rate * Time.deltaTime)) : target;
                hasShown = true;
                Apply(shown);
            }

            // The blade is swept where it is drawn, once it has been moved this frame.
            if (phase != AttackPhase.Swinging || !IsSpawned)
            {
                hasLastBlade = false;
                return;
            }
            bool sweeps = IsOwner || (IsServer && Hittable.AnyServerDecides);
            if (sweeps && !Frozen) SweepBlade();
        }

        void Apply(WeaponPose pose) => view.transform.SetLocalPositionAndRotation(pose.Position, pose.Rotation);

        // ---- Owner ----

        void UpdateOwner()
        {
            bool trigger = TriggerHeld;
            bool pressed = trigger && !lastTrigger;
            lastTrigger = trigger;
            bool blocked = Suppressed || !CanAttack || weapon == null || (blocker != null && !blocker.AllowsAttack);

            if (blocked && phase == AttackPhase.WindingUp) DropAttack();
            if (pressed && !blocked)
            {
                if (phase == AttackPhase.Idle) BeginWindUp();
                else queuedAt = Time.time;
            }

            switch (phase)
            {
                case AttackPhase.WindingUp:
                    // Let go, or held so long it swings by itself.
                    if (!trigger || (weapon.AutoSwingTime > 0f && Time.time - windStart >= weapon.AutoSwingTime)) LetGo();
                    break;
                case AttackPhase.Swinging:
                    UpdateProgress();
                    break;
                case AttackPhase.Recovering:
                    if (Time.time - phaseStart >= spec.Recovery)
                    {
                        phase = AttackPhase.Idle;
                        if (!blocked && Time.time - queuedAt <= queueTime + spec.Recovery)
                        {
                            queuedAt = float.NegativeInfinity;
                            BeginWindUp();
                            if (!trigger) LetGo();
                        }
                    }
                    break;
            }
        }

        void BeginWindUp()
        {
            if (CanStart != null && !CanStart()) return;
            phase = AttackPhase.WindingUp;
            windStart = Time.time;
            windingUp.Value = true;
        }

        void LetGo()
        {
            float held = Time.time - windStart;
            windingUp.Value = false;
            SwingSpec next = weapon.SpecFor(held);
            next.Damage *= DamageMultiplier * WeaponDamageMultiplier;
            if (PayStamina != null && !PayStamina(next.StaminaCost))
            {
                phase = AttackPhase.Idle;
                return;
            }

            // Quick slashes and spins alternate direction.
            bool alternates = Alternates(next.Style, next.Charged);
            bool flip = alternates && nextMirrored;
            if (alternates) nextMirrored = !nextMirrored;
            float start = SwingMath.WindUpProgress(next.Charge);
            BeginSwing(next, flip, start);
            SwingRpc((byte)next.Style, next.Charged, next.Charge, flip, start, next.Duration, next.Recovery, next.SpinArc, next.Damage, next.Knockback);
        }

        static bool Alternates(SwingStyle style, bool charged) => style == SwingStyle.Spin || (style == SwingStyle.Slash && !charged);

        /// <summary>Owner: drops a wind-up without swinging (a swing already going finishes).</summary>
        public void CancelWindUp()
        {
            if (phase == AttackPhase.WindingUp) DropAttack();
        }

        void DropAttack()
        {
            if (phase == AttackPhase.WindingUp && IsSpawned && IsOwner) windingUp.Value = false;
            phase = AttackPhase.Idle;
            queuedAt = float.NegativeInfinity;
        }

        void BeginSwing(SwingSpec next, bool flip, float start)
        {
            spec = next;
            mirrored = flip;
            startProgress = start;
            progress = lastProgress = start;
            spun = 0f;
            phase = AttackPhase.Swinging;
            phaseStart = Time.time;
            landed = 0;
            sweepDone = false;
            struck.Clear();
            serverHits.Clear();
            hasLastBlade = false;
            aimed = false;
            frozenUntil = float.NegativeInfinity;
            Swung?.Invoke(spec);
        }

        // Every machine: moves the swing on; the owner also sweeps it for hits.
        void UpdateProgress()
        {
            if (phase != AttackPhase.Swinging) return;
            float t = (Time.time - phaseStart) / Mathf.Max(0.01f, spec.Duration);
            progress = SwingMath.SwingProgress(startProgress, t, spec.Charged ? SwingMath.ChargedSharpness : 2f);
            if (IsOwner && spec.Style == SwingStyle.Spin) Spin();
            lastProgress = progress;
            if (t >= 1f)
            {
                phase = AttackPhase.Recovering;
                phaseStart = Time.time;
                if (weapon != null) recoverFrom = Twisted(SwingMath.Swing(spec.Style, 1f, weapon.Arc, mirrored), spec.Style);
            }
        }

        // Owner: turns the player on round the spin (right to left, or left to right when mirrored), once the blade
        // has slashed in to the middle of the view. The blade, held out there, is swept as the body turns.
        void Spin()
        {
            float target = SwingMath.SpinTurn(startProgress, progress, spec.Charged ? SwingMath.ChargedSharpness : 2f) * spec.SpinArc;
            float delta = target - spun;
            if (delta <= 0f) return;
            spun = target;
            float turn = mirrored ? 1f : -1f;
            Transform body = spinBody != null ? spinBody : transform;
            body.Rotate(0f, turn * delta, 0f, Space.World);
        }

        // Owner (and the server, for targets it decides): the blade from where it was last frame to where it is now,
        // in sub-steps, each one a sphere cast from hilt to tip.
        void SweepBlade()
        {
            if (!TryGetBlade(out BladeFrame now)) return;
            bool canHit = !sweepDone && SwingMath.CanHit(spec.Style, progress);
            BladeFrame before = hasLastBlade ? lastBlade : now;
            bool first = !hasLastBlade;
            lastBlade = now;
            hasLastBlade = true;
            if (!canHit) return;

            // What is on the crosshair is hit the moment the swing can hit, or for a quick swing as the blade crosses
            // the middle of the view (owner only).
            if (!aimed && IsOwner)
            {
                if (spec.Charged ? aimChargedSwings : aimQuickSwings)
                {
                    aimed = true;
                    AimStrike();
                }
                else if (!spec.Charged && aimQuickSwingsAtCentre && progress >= SwingMath.CentreProgress(spec.Style))
                {
                    aimed = true;
                    AimStrike();
                }
            }

            int steps = first ? 1 : SwingMath.SweepSteps(before, now, Mathf.Max(0.02f, weapon.HitRadius), maxStepDegrees);
            BladeFrame previous = before;
            for (int i = first ? 0 : 1; i <= steps && !sweepDone; i++)
            {
                BladeFrame frame = first ? now : SwingMath.Between(before, now, (float)i / steps);
                CastBlade(previous, frame);
                previous = frame;
                if (first) break;
            }
        }

        // One sub-step: everything the blade passes through, nearest the hilt first. Targets are each hit once; the
        // first solid thing stops the swing there (nothing past it along the blade is hit).
        void CastBlade(BladeFrame before, BladeFrame frame)
        {
            Vector3 along = frame.Tip - frame.Hilt;
            float length = along.magnitude;
            if (length < 1e-4f) return;
            along /= length;
            int count = Cast(frame.Hilt, weapon.HitRadius, along, length);
            Array.Sort(casts, 0, count, byDistance);
            bool serverPass = !IsOwner;
            bool any = false;

            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = casts[i];
                Collider collider = hit.collider;
                if (collider == null || collider.transform.IsChildOf(transform) || !Counts(collider)) continue;
                // A cast that starts inside a collider reports no point.
                bool inside = hit.distance <= 0f && hit.point == Vector3.zero;
                Vector3 point = inside ? frame.Hilt : hit.point;
                Vector3 normal = inside ? -along : hit.normal;

                Component target = TargetOf(collider, out NetworkObject network, out bool passes);
                if (passes) continue;
                if (target == null)
                {
                    if (drawCasts) Debug.DrawLine(frame.Hilt, point, Color.red, 1f);
                    sweepDone = true;
                    if (!serverPass) HitWorld(collider, point, normal, SwingMath.BladeKnock(before, frame, point));
                    return;
                }

                // Who decides this one: the server sweeps targets that want it; the owner the rest (the host both).
                bool serverDecides = target is Hittable decided && decided.ServerDecides;
                bool mine = serverPass ? serverDecides : (!serverDecides || IsServer);
                if (!mine) continue;
                any = true;
                if (drawCasts) Debug.DrawLine(frame.Hilt, point, Color.green, 1f);
                if (struck.Contains(target)) continue;
                struck.Add(target);

                Vector3 knock = SwingMath.BladeKnock(before, frame, point);
                // What is aimed at takes most of it; things caught off to the side take less (not for a spin).
                float share = spec.Style == SwingStyle.Spin ? 1f
                    : SwingMath.CentreFalloff(Vector3.Angle(Aim.forward, point - frame.Eye), weapon.HalfDamageAngle);
                share *= SwingMath.HitFalloff(landed++, weapon.HitFalloff);
                if (serverPass) ServerApply(network, target, point, knock, spec.Damage * share, spec.Knockback);
                else
                {
                    Contact?.Invoke(collider, point, true);
                    Impact impact = MakeImpact(ImpactKind.Target, point, normal, knock, target.gameObject);
                    impact.Damage = spec.Damage * share;
                    Impacts.Raise(impact);
                    Report(target, network, point, knock, share);
                }
            }
            if (drawCasts && !any) Debug.DrawLine(frame.Hilt, frame.Tip, new Color(1f, 1f, 1f, 0.3f), 1f);
        }

        // Owner: whatever takes damage on the crosshair, within Reach and with nothing solid before it, at full damage
        // (less Hit Falloff if the blade already got something). Targets the server decides are left to it.
        void AimStrike()
        {
            Transform eyes = Aim;
            // As far as the blade reaches: the weapon's Reach when stretched to it, else the drawn blade's own length.
            float reach = weapon.Reach + (spec.Style == SwingStyle.Thrust ? weapon.ThrustReachBonus : 0f);
            if (!stretchToReach && TryGetBlade(out BladeFrame drawn)) reach = Vector3.Distance(drawn.Eye, drawn.Tip);
            int count = Cast(eyes.position, aimRadius, eyes.forward, reach);
            Array.Sort(casts, 0, count, byDistance);
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = casts[i];
                Collider collider = hit.collider;
                if (collider == null || collider.transform.IsChildOf(transform) || !Counts(collider)) continue;
                Component target = TargetOf(collider, out NetworkObject network, out bool passes);
                if (passes) continue;
                if (!(target is Hittable hittable)) return; // something solid (or a loose prop) is in the way
                if (hittable.ServerDecides && !IsServer) continue;
                if (!struck.Add(target)) return;
                bool inside = hit.distance <= 0f && hit.point == Vector3.zero;
                Vector3 point = inside ? eyes.position + eyes.forward * Mathf.Min(0.5f, reach) : hit.point;
                Vector3 normal = inside ? -eyes.forward : hit.normal;
                float share = SwingMath.HitFalloff(landed++, weapon.HitFalloff);
                if (drawCasts) Debug.DrawLine(eyes.position, point, Color.cyan, 1f);
                Contact?.Invoke(collider, point, true);
                Impact impact = MakeImpact(ImpactKind.Target, point, normal, eyes.forward, target.gameObject);
                impact.Damage = spec.Damage * share;
                Impacts.Raise(impact);
                Report(target, network, point, eyes.forward, share);
                return;
            }
        }

        // Owner: the blade met something solid. Floors end the swing's hits; walls also throw it back.
        void HitWorld(Collider collider, Vector3 point, Vector3 normal, Vector3 direction)
        {
            Contact?.Invoke(collider, point, false);
            Impacts.Raise(MakeImpact(ImpactKind.World, point, normal, direction, null));
            bool floor = normal.y >= floorNormalY;
            if (recoilOnWalls && !floor)
            {
                Recoil(progress, point);
                RecoilRpc(progress, point, normal, direction);
            }
            else WorldImpactRpc(point, normal, direction);
        }

        // Every machine: the swing stops where it is and is thrown back, then comes home over its recovery.
        void Recoil(float at, Vector3 point)
        {
            if (phase != AttackPhase.Swinging) return;
            recoverFrom = weapon != null
                ? Twisted(SwingMath.Swing(spec.Style, at - recoilBack, weapon.Arc, mirrored), spec.Style)
                : shown;
            phase = AttackPhase.Recovering;
            phaseStart = Time.time;
            sweepDone = true;
            Recoiled?.Invoke(point);
        }

        Impact MakeImpact(ImpactKind kind, Vector3 point, Vector3 normal, Vector3 direction, GameObject target) => new Impact
        {
            Kind = kind,
            Point = point,
            Normal = normal,
            Direction = direction,
            DamageType = weapon != null ? weapon.DamageTypeFor(spec.Charged) : null,
            Charged = spec.Charged,
            Attacker = this,
            Target = target,
        };

        // One sphere cast for a swing: solid things on Hit Mask (triggers ignored), then Hurtbox triggers on Hurtbox
        // Mask, together in casts (unsorted).
        int Cast(Vector3 origin, float radius, Vector3 direction, float length)
        {
            int count = Physics.SphereCastNonAlloc(origin, radius, direction, casts, length, hitMask, QueryTriggerInteraction.Ignore);
            if (hurtboxMask == 0 || count >= casts.Length) return count;
            int more = Physics.SphereCastNonAlloc(origin, radius, direction, hurtboxCasts, length, hurtboxMask, QueryTriggerInteraction.Collide);
            for (int i = 0; i < more && count < casts.Length; i++)
                casts[count++] = hurtboxCasts[i];
            return count;
        }

        // Triggers, and anything on a layer swings don't hit, count only as Hurtboxes (hit zones that follow a pose).
        bool Counts(Collider collider)
        {
            bool plain = !collider.isTrigger && (hitMask & (1 << collider.gameObject.layer)) != 0;
            if (plain) return true;
            return collider.TryGetComponent(out Hurtbox hurtbox) && hurtbox.isActiveAndEnabled;
        }

        // What a collider counts as: a Hittable, a loose networked body, nothing to the blade (a Hittable that can't be
        // hit now, a loose body it may not push: it passes through), or null: solid, it stops the swing.
        Component TargetOf(Collider collider, out NetworkObject network, out bool passes)
        {
            passes = false;
            network = collider.GetComponentInParent<NetworkObject>();
            Hittable hittable = collider.GetComponentInParent<Hittable>();
            if (hittable != null)
            {
                passes = !hittable.CanBeHit;
                return passes ? null : hittable;
            }
            Rigidbody body = collider.attachedRigidbody;
            if (body != null && !body.isKinematic)
            {
                if (pushLooseBodies && network != null) return body;
                passes = true;
            }
            return null;
        }

        void Report(Component target, NetworkObject network, Vector3 point, Vector3 direction, float share)
        {
            float damage = spec.Damage * share;
            if (network != null)
                HitRpc(network, point, direction, damage, spec.Knockback, spec.Charged, spec.Charge, NetClock.ViewTime);
            else if (IsServer && target is Hittable local)
            {
                MeleeHit hit = MakeHit(point, direction, damage, spec.Knockback, spec.Charged, spec.Charge, NetClock.ViewTime);
                local.ServerStrike(hit);
                ServerLanded?.Invoke(hit);
            }
        }

        // Server: a hit it decided itself (its own sweep of someone else's swing). Everyone hears of it, the owner too.
        void ServerApply(NetworkObject network, Component target, Vector3 point, Vector3 direction, float damage, float knockback)
        {
            if (network == null || !serverHits.Add(network.NetworkObjectId)) return;
            MeleeHit hit = MakeHit(point, direction, damage, knockback, spec.Charged, spec.Charge, NetClock.ViewTime);
            if (target is Hittable hittable)
            {
                hittable.ServerStrike(hit);
                ServerLanded?.Invoke(hit);
            }
            else if (target is Rigidbody body) body.AddForceAtPosition(hit.Direction * hit.Knockback, point, ForceMode.Impulse);
            ImpactRpc(network, point, direction, spec.Charged, true, hit.Damage);
        }

        MeleeHit MakeHit(Vector3 point, Vector3 direction, float damage, float knockback, bool charged, float charge, double viewTime) => new MeleeHit
        {
            ViewTime = viewTime,
            Attacker = this,
            Weapon = weapon,
            Point = point,
            Direction = direction.sqrMagnitude > 0f ? direction.normalized : Aim.forward,
            Damage = Mathf.Max(0f, damage),
            Knockback = Mathf.Max(0f, knockback),
            Charged = charged,
            Charge = Mathf.Clamp01(charge),
            DamageType = weapon != null ? weapon.DamageTypeFor(charged) : null,
        };

        // ---- Network ----

        // Server: the owner's report of a hit. Its own machine decided it (the player sees what they get), so this
        // only checks it isn't wild: within reach (plus Reach Tolerance), each target once a swing, damage capped.
        [Rpc(SendTo.Server)]
        void HitRpc(NetworkObjectReference target, Vector3 point, Vector3 direction, float damage, float knockback, bool charged, float charge, double viewTime)
        {
            if (!target.TryGet(out NetworkObject network)) return;
            float reach = weapon != null ? Mathf.Max(weapon.Reach + weapon.ThrustReachBonus, 1f) + weapon.HitRadius : 3f;
            reach += reachTolerance;
            if ((point - Aim.position).sqrMagnitude > reach * reach) return;
            Hittable hittable = network.GetComponentInChildren<Hittable>();
            // A target the server decides itself isn't a client's to report.
            if (hittable != null && hittable.ServerDecides && !IsOwner) return;
            if (!serverHits.Add(network.NetworkObjectId)) return;
            if (weapon != null)
            {
                // Trust the owner's sums (co-op), but not wildly.
                damage = Mathf.Min(damage, weapon.Damage * weapon.ChargedDamageMultiplier * (1f + weapon.OverchargeDamageBonus) * Mathf.Max(1f, DamageClaimLimit));
                knockback = Mathf.Min(knockback, Mathf.Max(weapon.Knockback, weapon.ChargedKnockback) * 2f);
            }

            MeleeHit hit = MakeHit(point, direction, damage, knockback, charged, charge, viewTime);
            if (hittable != null)
            {
                hittable.ServerStrike(hit);
                ServerLanded?.Invoke(hit);
            }
            else if (pushLooseBodies && network.TryGetComponent(out Rigidbody body) && !body.isKinematic)
                body.AddForceAtPosition(hit.Direction * hit.Knockback, point, ForceMode.Impulse);
            else return;
            // The owner has had its own; the rest hear of it now.
            ImpactRpc(network, point, direction, charged, false, hit.Damage);
        }

        // A hit landed: every machine but the one that already raised it (the owner, unless the server decided it).
        [Rpc(SendTo.Everyone)]
        void ImpactRpc(NetworkObjectReference target, Vector3 point, Vector3 direction, bool charged, bool serverDecided, float damage)
        {
            if (IsOwner && !serverDecided) return;
            GameObject struckObject = target.TryGet(out NetworkObject network) ? network.gameObject : null;
            Hittable hittable = network != null ? network.GetComponentInChildren<Hittable>() : null;
            if (hittable != null) struckObject = hittable.gameObject;
            Impacts.Raise(new Impact
            {
                Kind = ImpactKind.Target,
                Point = point,
                Normal = -direction,
                Direction = direction,
                DamageType = weapon != null ? weapon.DamageTypeFor(charged) : null,
                Charged = charged,
                Damage = damage,
                Attacker = this,
                Target = struckObject,
            });
        }

        /// <summary>
        /// Server: throws this attacker off their stroke (their blow was parried, say): a wind-up is dropped and a
        /// swing is thrown back as off a wall, and either way they can't attack again for <paramref name="seconds"/>.
        /// Every machine sees it.
        /// </summary>
        public void ServerInterrupt(float seconds)
        {
            if (!IsServer || !IsSpawned) return;
            InterruptRpc(Mathf.Max(0f, seconds));
        }

        [Rpc(SendTo.Everyone)]
        void InterruptRpc(float seconds)
        {
            if (phase == AttackPhase.WindingUp)
            {
                DropAttack();
                spec.Recovery = 0f;
            }
            if (phase == AttackPhase.Swinging) Recoil(progress, Aim.position + Aim.forward);
            if (phase == AttackPhase.Idle)
            {
                // Recovering from nothing: just held off attacking.
                recoverFrom = shown;
                phase = AttackPhase.Recovering;
                phaseStart = Time.time;
            }
            if (phase == AttackPhase.Recovering) spec.Recovery = Mathf.Max(spec.Recovery, seconds + (Time.time - phaseStart));
            queuedAt = float.NegativeInfinity;
            Interrupted?.Invoke(seconds);
        }

        // The owner's blade met a wall: everyone else sees the swing thrown back and hears it.
        [Rpc(SendTo.NotMe)]
        void RecoilRpc(float at, Vector3 point, Vector3 normal, Vector3 direction)
        {
            if (IsOwner) return;
            Recoil(at, point);
            Impacts.Raise(MakeImpact(ImpactKind.World, point, normal, direction, null));
        }

        // The owner's blade met the floor (no recoil): everyone else hears it.
        [Rpc(SendTo.NotMe)]
        void WorldImpactRpc(Vector3 point, Vector3 normal, Vector3 direction)
        {
            if (IsOwner) return;
            Impacts.Raise(MakeImpact(ImpactKind.World, point, normal, direction, null));
        }

        [Rpc(SendTo.NotMe)]
        void SwingRpc(byte style, bool charged, float charge, bool flip, float start, float duration, float recovery, float spinArc, float damage, float knockback)
        {
            if (IsOwner) return;
            BeginSwing(new SwingSpec
            {
                Style = (SwingStyle)style,
                SpinArc = spinArc,
                Charged = charged,
                Charge = charge,
                Duration = duration,
                Recovery = recovery,
                Damage = damage,
                Knockback = knockback,
            }, flip, start);
        }

        void OnWindingUpChanged(bool previous, bool current)
        {
            if (current)
            {
                phase = AttackPhase.WindingUp;
                windStart = Time.time;
            }
            else if (phase == AttackPhase.WindingUp)
            {
                // Dropped, or the swing is on its way (SwingRpc).
                phase = AttackPhase.Idle;
            }
        }

        void UpdateTag()
        {
            if (attackingTag == null || tags == null) return;
            bool attacking = phase == AttackPhase.WindingUp || phase == AttackPhase.Swinging;
            if (attacking == attackingTagAdded) return;
            attackingTagAdded = attacking;
            if (attacking) tags.Add(attackingTag);
            else tags.Remove(attackingTag);
        }

        // ---- Look ----

        // A thrust keeps the idle turn about the weapon's length, plus Thrust Twist.
        WeaponPose Twisted(WeaponPose pose, SwingStyle style)
        {
            if (style == SwingStyle.Thrust)
                pose.Rotation *= Quaternion.AngleAxis(weapon.HoldTwist + weapon.ThrustTwist, Vector3.up);
            return pose;
        }

        WeaponPose TargetPose()
        {
            WeaponPose idle = SwingMath.Idle(weapon);
            switch (phase)
            {
                case AttackPhase.WindingUp:
                {
                    float held = Time.time - windStart;
                    bool charging = held >= weapon.TapTime;
                    float charge = SwingMath.Charge(held, weapon.TapTime, weapon.ChargeTime);
                    SwingStyle style = charging ? weapon.ChargedStyle : weapon.QuickStyle;
                    bool flip = IsOwner && Alternates(style, charging) && nextMirrored;
                    WeaponPose back = Twisted(SwingMath.WindUp(style, charge, flip), style);
                    WeaponPose pose = charging ? back : WeaponPose.Lerp(idle, back, SwingMath.Smooth(held / weapon.TapTime));
                    float shake = weapon.ShakeFor(held);
                    if (shake > 0f) Shake(ref pose, shake);
                    return pose;
                }
                case AttackPhase.Swinging:
                    return Twisted(SwingMath.Swing(spec.Style, progress, weapon.Arc, mirrored), spec.Style);
                case AttackPhase.Recovering:
                {
                    // From the end of the swing, or from where a wall threw it back; toward the guard if it is coming up.
                    WeaponPose back = WeaponPose.Lerp(recoverFrom, idle, SwingMath.Smooth((Time.time - phaseStart) / Mathf.Max(0.01f, spec.Recovery)));
                    return GuardBlend > 0f ? WeaponPose.Lerp(back, GuardPose, GuardBlend) : back;
                }
                default:
                    float t = Time.time;
                    idle.Position += new Vector3(Mathf.Sin(t * 1.3f), Mathf.Sin(t * 2.1f) * 0.7f, 0f) * idleSway;
                    if (GuardBlend > 0f) return WeaponPose.Lerp(idle, GuardPose, GuardBlend);
                    return idle;
            }
        }

        // Shaking gets faster as well as wider the harder it is.
        void Shake(ref WeaponPose pose, float amount)
        {
            float t = Time.time * Mathf.Lerp(20f, 45f, amount);
            Vector3 noise = new Vector3(Mathf.PerlinNoise(t, 0.3f), Mathf.PerlinNoise(0.7f, t), Mathf.PerlinNoise(t, 5.1f)) - Vector3.one * 0.5f;
            pose.Position += new Vector3(noise.x, noise.y, 0f) * (2f * maxShake * amount);
            pose.Rotation *= Quaternion.Euler(noise.y * 2f * maxShakeTwist * amount, 0f, noise.z * 2f * maxShakeTwist * amount);
        }

        public override void OnDestroy()
        {
            if (attackingTagAdded && tags != null) tags.Remove(attackingTag);
            base.OnDestroy();
        }
    }
}
