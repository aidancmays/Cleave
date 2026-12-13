using System;
using System.Collections.Generic;
using GameplayTags;
using Hindsight;
using Unity.Netcode;
using UnityEngine;

namespace Cleave
{
    /// <summary>Where a Blocker's guard is.</summary>
    public enum GuardPhase : byte
    {
        Down,
        /// <summary>Coming up (the profile's Raise Time). Stops nothing yet.</summary>
        Raising,
        Up,
        /// <summary>Inside the parry window: the guard follows through toward its hand's side of the screen.</summary>
        Parrying,
        /// <summary>After a parry, landed or missed: coming back from the follow-through (Parry Recovery). It stops
        /// nothing until it is back, and is up again then if the block is still held.</summary>
        Recovering,
        /// <summary>A block it couldn't pay for: down for Parry Recovery.</summary>
        Broken,
    }

    /// <summary>
    /// Lets a networked player block and parry, next to their Attacker. Nothing here reads input: the owner's input
    /// code sets <see cref="GuardHeld"/> every frame, and pressing the Attacker's trigger while the guard is up parries
    /// instead of swinging. The guard is the held shield (<see cref="HoldShield"/>, every machine) or, without one, the
    /// held weapon's Block Profile; with neither there is no guard.
    ///
    /// The guard only comes up once the last attack is done, or within Interrupt Window of its end; attacking waits
    /// the same way for a parry's recovery. While it is up, a hit from in front at the right height is blocked (part
    /// of it, for stamina); while parrying, it is stopped (up to the profile's cap). Hits are resolved on the owner,
    /// who spends their own health and stamina: call <see cref="Resolve"/> with each hit before applying it. The
    /// server can work out the damage type's share with <see cref="ShareFor"/> and send it along.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Attacker))]
    public class Blocker : NetworkBehaviour
    {
        [Tooltip("The eyes the guard covers from. Empty = the Attacker's Aim.")]
        [SerializeField] Transform aim;
        [Tooltip("The guard can come up this fraction from the end of an attack (its swing and recovery), and an attack can start this fraction from the end of a parry's recovery.")]
        [Range(0f, 1f)] [SerializeField] float interruptWindow = 0.25f;
        [Tooltip("The guard can come up as soon as a swing ends, during its recovery, before the next attack could start. Off = only within Interrupt Window of the attack's end.")]
        [SerializeField] bool guardDuringRecovery = true;
        [Tooltip("Seconds after a parry lands (its ding) before an attack can cut the parry short. Missed parries still wait for Parry Recovery.")]
        [Min(0f)] [SerializeField] float riposteDelay = 0.05f;
        [Tooltip("How quickly a shield follows its pose.")]
        [Min(1f)] [SerializeField] float follow = 22f;

        [Header("Tags")]
        [Tooltip("Optional. Held on every machine while the guard is up or parrying.")]
        [SerializeField] GameplayTag guardingTag;
        [Tooltip("Holding any of these (or their children) drops the guard: knocked out, dead...")]
        [SerializeField] List<GameplayTag> blockedBy = new List<GameplayTag>();

        readonly NetworkVariable<GuardPhase> synced = new(GuardPhase.Down, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        Attacker attacker;
        TagHolder tags;
        bool guardingTagAdded;
        ShieldView shield;
        GuardPhase phase;
        float phaseStart;
        // Owner: when the guard changed phase, on the shared timeline, so a hit can be judged at the moment it landed
        // on the attacker's screen (Resolve with a hit time). A couple of seconds of changes at most.
        readonly History<GuardPhase> history = new(64);
        bool lastTrigger;
        // Owner: a parry landed during this parry (window or recovery), and when, so an attack may cut it short.
        bool parryLanded;
        float parryLandedAt;
        // Owner: the guard dropped for a riposte; holding block doesn't drop that attack's wind-up for the guard.
        bool riposting;
        WeaponPose shown;
        bool hasShown;

        /// <summary>Owner: is the block button down this frame? Set it every frame from input.</summary>
        public bool GuardHeld { get; set; }

        /// <summary>Owner: while true the guard stays down (carrying something, a menu open...).</summary>
        public bool Suppressed { get; set; }

        /// <summary>Owner: pays stamina for a block or a parry. False = it can't be paid (a block breaks, a parry
        /// doesn't start).</summary>
        public Func<float, bool> PayStamina { get; set; }

        /// <summary>Owner: asked before the guard comes up. False = it doesn't.</summary>
        public Func<bool> CanStart { get; set; }

        /// <summary>Owner: a hit met the guard (blocked, parried or broke it). For sounds, sparks and screen shake.</summary>
        public event Action<BlockResult> Resolved;

        /// <summary>Every machine: a hit met this player's guard (blocked, parried or broke it).</summary>
        public event Action<BlockOutcome> Deflected;

        public GuardPhase Phase => phase;
        public ShieldView Shield => shield;
        public Transform Aim => aim != null ? aim : attacker.Aim;

        /// <summary>What guards: the shield's profile, else the weapon's. Null = no guard.</summary>
        public BlockProfile Profile => shield != null && shield.Profile != null ? shield.Profile : attacker.Weapon != null ? attacker.Weapon.BlockProfile : null;

        /// <summary>The guard is up or parrying (it stops hits).</summary>
        public bool IsGuarding => phase == GuardPhase.Up || phase == GuardPhase.Parrying;

        /// <summary>Seconds since the guard's phase last changed.</summary>
        public float PhaseTime => Time.time - phaseStart;

        /// <summary>Owner: may the Attacker start an attack? Not while the guard is up (attacking parries) or until
        /// near the end of a parry's recovery.</summary>
        public bool AllowsAttack
        {
            get
            {
                switch (phase)
                {
                    case GuardPhase.Down: return true;
                    case GuardPhase.Parrying:
                        return CanRiposte;
                    case GuardPhase.Recovering:
                        if (CanRiposte) return true;
                        goto case GuardPhase.Broken;
                    case GuardPhase.Broken:
                        float recovery = Profile != null ? Profile.ParryRecovery : 0f;
                        return PhaseTime >= recovery * (1f - interruptWindow);
                    default: return false;
                }
            }
        }

        /// <summary>Owner: a parry landed and Riposte Delay has passed, so an attack can cut the parry short.</summary>
        public bool CanRiposte => parryLanded && Time.time - parryLandedAt >= riposteDelay
            && (phase == GuardPhase.Parrying || phase == GuardPhase.Recovering);

        /// <summary>False while the player has a Blocked By tag.</summary>
        public bool CanBlock
        {
            get
            {
                if (tags == null) return true;
                foreach (GameplayTag tag in blockedBy)
                    if (tags.Has(tag)) return false;
                return true;
            }
        }

        /// <summary>Any machine: the share of damage of <paramref name="type"/> the current guard would stop (0 with
        /// no guard). The server sends it to the owner with the hit.</summary>
        public float ShareFor(GameplayTag type) => Profile != null ? Profile.ShareFor(type) : 0f;

        void Awake()
        {
            attacker = GetComponent<Attacker>();
            tags = GetComponent<TagHolder>();
        }

        public override void OnNetworkSpawn()
        {
            history.Clear();
            if (IsOwner) history.Record(NetClock.Now, phase);
            if (!IsOwner) synced.OnValueChanged += OnSyncedChanged;
        }

        public override void OnNetworkDespawn()
        {
            synced.OnValueChanged -= OnSyncedChanged;
        }

        /// <summary>
        /// Every machine: puts a shield's floating prefab in the off hand (an instance of it, without its colliders and
        /// rigidbodies), or takes the current one away with null. Drops the guard. Returns the instance.
        /// </summary>
        public ShieldView HoldShield(ShieldView prefab)
        {
            if (IsSpawned && IsOwner) SetPhase(GuardPhase.Down);
            if (shield != null) Destroy(shield.gameObject);
            shield = null;
            hasShown = false;
            if (prefab == null) return null;

            Transform anchor = attacker.WeaponAnchor != null ? attacker.WeaponAnchor : Aim;
            shield = Instantiate(prefab, anchor, false);
            shield.name = prefab.name;
            foreach (Joint joint in shield.GetComponentsInChildren<Joint>(true)) DestroyImmediate(joint);
            foreach (Collider collider in shield.GetComponentsInChildren<Collider>(true)) DestroyImmediate(collider);
            foreach (Rigidbody body in shield.GetComponentsInChildren<Rigidbody>(true)) DestroyImmediate(body);
            if (shield.Profile == null) Debug.LogWarning($"Cleave: '{prefab.name}' has no Block Profile on its Shield View, so it can't block.", prefab);
            else
            {
                shown = shield.Profile.RestPose;
                hasShown = true;
                shield.transform.SetLocalPositionAndRotation(shown.Position, shown.Rotation);
            }
            return shield;
        }

        void Update()
        {
            if (!IsSpawned) return;
            if (IsOwner) UpdateOwner();
            UpdateTag();
        }

        // ---- Owner ----

        void UpdateOwner()
        {
            bool trigger = attacker.TriggerHeld;
            bool pressed = trigger && !lastTrigger;
            lastTrigger = trigger;
            BlockProfile profile = Profile;
            bool held = GuardHeld && !Suppressed && CanBlock && profile != null;

            switch (phase)
            {
                case GuardPhase.Down:
                    // A riposte goes ahead while block is still held; the guard comes back once its swing ends.
                    if (riposting && (!GuardHeld || (attacker.Phase != AttackPhase.WindingUp && attacker.Phase != AttackPhase.Swinging)))
                        riposting = false;
                    if (riposting) break;
                    // A wind-up is dropped for the guard; a swing has to (nearly) finish first.
                    if (held && (attacker.Phase == AttackPhase.WindingUp || attacker.AttackDone >= 1f - interruptWindow
                            || (guardDuringRecovery && attacker.Phase == AttackPhase.Recovering))
                        && (CanStart == null || CanStart()))
                    {
                        attacker.CancelWindUp();
                        SetPhase(GuardPhase.Raising);
                    }
                    break;
                case GuardPhase.Raising:
                    if (!held) SetPhase(GuardPhase.Down);
                    else if (PhaseTime >= profile.RaiseTime) SetPhase(GuardPhase.Up);
                    break;
                case GuardPhase.Up:
                    if (!held) SetPhase(GuardPhase.Down);
                    else if (pressed && (PayStamina == null || PayStamina(profile.ParryStamina))) SetPhase(GuardPhase.Parrying);
                    break;
                case GuardPhase.Parrying:
                    // An attack after a landed parry (riposte) drops the guard for the swing.
                    if (Riposted) Riposte();
                    // Landed or missed, it follows through, then comes back.
                    else if (profile == null || PhaseTime >= profile.ParryWindow) SetPhase(GuardPhase.Recovering);
                    break;
                case GuardPhase.Recovering:
                    if (Riposted) Riposte();
                    // Back from the follow-through: up again straight away if still held.
                    else if (profile == null || PhaseTime >= profile.ParryRecovery) SetPhase(held ? GuardPhase.Up : GuardPhase.Down);
                    break;
                case GuardPhase.Broken:
                    if (profile == null || PhaseTime >= profile.ParryRecovery) SetPhase(GuardPhase.Down);
                    break;
            }
        }

        void Riposte()
        {
            riposting = true;
            SetPhase(GuardPhase.Down);
        }

        bool Riposted => parryLanded && (attacker.Phase == AttackPhase.WindingUp || attacker.Phase == AttackPhase.Swinging);

        void SetPhase(GuardPhase next)
        {
            if (next == phase) return;
            if (next != GuardPhase.Recovering) parryLanded = false;
            phase = next;
            phaseStart = Time.time;
            if (IsSpawned && IsOwner)
            {
                synced.Value = next;
                history.Record(NetClock.Now, next);
            }
        }

        /// <summary>
        /// Owner: puts a hit through the guard. <paramref name="share"/> is the fraction a block stops (from
        /// <see cref="ShareFor"/>, for the hit's damage type), <paramref name="point"/> where it lands and
        /// <paramref name="from"/> where it comes from (the attacker). Returns what still comes through; apply that
        /// instead of the hit. A parry carries on through its window either way; a broken guard is down for the
        /// profile's Parry Recovery.
        /// </summary>
        public BlockResult Resolve(float damage, float share, Vector3 point, Vector3 from) =>
            Resolve(damage, share, point, from, double.NaN);

        /// <summary>
        /// Owner: as <see cref="Resolve(float, float, Vector3, Vector3)"/>, judged in the defender's favour over the
        /// time the hit was on its way: <paramref name="hitTime"/> is when it landed on the attacker's screen (shared
        /// timeline, see <see cref="MeleeHit.ViewTime"/>). A parry made at any point from then until now parries it;
        /// otherwise a guard up at any point then blocks it. Times older than Hindsight's rewind cap count from the
        /// cap. NaN = judge the guard as it is now.
        /// </summary>
        public BlockResult Resolve(float damage, float share, Vector3 point, Vector3 from, double hitTime)
        {
            BlockProfile profile = Profile;
            GuardPhase judged = PhaseForHit(hitTime);
            bool guarding = judged == GuardPhase.Up || judged == GuardPhase.Parrying;
            if (!guarding || profile == null) return BlockResult.Through(damage);
            Transform eyes = Aim;
            if (!BlockMath.Covers(eyes.position, eyes.forward, from, point, profile.GuardAngle, profile.CoversAbove, profile.CoversBelow))
                return BlockResult.Through(damage);

            BlockResult result = judged == GuardPhase.Parrying
                ? BlockMath.Parry(profile, damage)
                : BlockMath.Block(profile, damage, share, PayStamina);
            if (result.Outcome == BlockOutcome.GuardBroken) SetPhase(GuardPhase.Broken);
            if (result.Outcome == BlockOutcome.Parried && (phase == GuardPhase.Parrying || phase == GuardPhase.Recovering) && !parryLanded)
            {
                parryLanded = true;
                parryLandedAt = Time.time;
            }
            Resolved?.Invoke(result);
            OnDeflected(result.Outcome, point, from);
            DeflectedRpc(result.Outcome, point, from);
            return result;
        }

        /// <summary>
        /// Owner: the guard a hit that landed at <paramref name="hitTime"/> meets, in the defender's favour: Parrying if
        /// a parry was in force at any moment from then until now, else Up if the guard was up at any moment, else the
        /// guard as it is now. NaN = the guard as it is now.
        /// </summary>
        public GuardPhase PhaseForHit(double hitTime)
        {
            if (double.IsNaN(hitTime) || history.Count == 0) return phase;
            double now = NetClock.Now;
            double since = NetClock.Clamp(hitTime, now);
            return BlockMath.FavourDefender(history, since, now, phase);
        }

        [Rpc(SendTo.NotMe)]
        void DeflectedRpc(BlockOutcome outcome, Vector3 point, Vector3 from) => OnDeflected(outcome, point, from);

        // Every machine: the guard met a hit. A block or parry is heard where the guard is (a broken guard lets the hit
        // through, which is heard as a hit instead).
        void OnDeflected(BlockOutcome outcome, Vector3 point, Vector3 from)
        {
            Deflected?.Invoke(outcome);
            if (outcome != BlockOutcome.Blocked && outcome != BlockOutcome.Parried) return;
            Vector3 eyes = Aim.position;
            Vector3 toward = from - eyes;
            Vector3 facing = toward.sqrMagnitude > 1e-6f ? toward.normalized : Aim.forward;
            // Just in front of the eyes, toward the blow, at its height.
            Vector3 at = eyes + facing * 0.5f;
            at.y = Mathf.Lerp(eyes.y, point.y, 0.5f);
            Impacts.Raise(new Impact
            {
                Kind = outcome == BlockOutcome.Parried ? ImpactKind.Parried : ImpactKind.Blocked,
                Point = at,
                Normal = facing,
                Direction = -facing,
                Target = gameObject,
            });
        }

        void OnSyncedChanged(GuardPhase previous, GuardPhase current)
        {
            phase = current;
            phaseStart = Time.time;
        }

        void UpdateTag()
        {
            if (guardingTag == null || tags == null) return;
            bool guarding = IsGuarding;
            if (guarding == guardingTagAdded) return;
            guardingTagAdded = guarding;
            if (guarding) tags.Add(guardingTag);
            else tags.Remove(guardingTag);
        }

        // ---- Look ----

        /// <summary>0..1 how far up the guard is drawn (it eases up while raising and drops at once when lowered).</summary>
        public float Raised
        {
            get
            {
                BlockProfile profile = Profile;
                switch (phase)
                {
                    case GuardPhase.Raising: return SwingMath.Smooth(profile != null && profile.RaiseTime > 0f ? PhaseTime / profile.RaiseTime : 1f);
                    case GuardPhase.Up:
                    case GuardPhase.Parrying:
                    case GuardPhase.Recovering: return 1f;
                    default: return 0f;
                }
            }
        }

        /// <summary>0..1 how far through a parry's follow-through the guard is drawn: out over the window, back over
        /// Parry Recovery.</summary>
        public float FollowThrough
        {
            get
            {
                BlockProfile profile = Profile;
                if (profile == null) return 0f;
                if (phase == GuardPhase.Parrying)
                    return SwingMath.Smooth(profile.ParryWindow > 0f ? PhaseTime / profile.ParryWindow : 1f);
                if (phase == GuardPhase.Recovering)
                    return 1f - SwingMath.Smooth(profile.ParryRecovery > 0f ? PhaseTime / profile.ParryRecovery : 1f);
                return 0f;
            }
        }

        void LateUpdate()
        {
            BlockProfile profile = Profile;
            float raised = Raised;
            float through = FollowThrough;
            bool weaponGuards = shield == null && profile != null && attacker.Weapon != null;
            attacker.GuardBlend = weaponGuards ? raised : 0f;
            // A weapon is in the right hand, so it parries toward the right edge; a shield toward the left.
            if (weaponGuards)
                attacker.GuardPose = profile.ParryPose(profile.WeaponGuardPose(attacker.Weapon.HoldOffset), 1f, through);

            if (shield == null || shield.Profile == null) return;
            WeaponPose guard = shield.Profile.ParryPose(shield.Profile.GuardPose, -1f, through);
            WeaponPose target = WeaponPose.Lerp(shield.Profile.RestPose, guard, raised);
            shown = hasShown ? WeaponPose.Lerp(shown, target, 1f - Mathf.Exp(-follow * Time.deltaTime)) : target;
            hasShown = true;
            shield.transform.SetLocalPositionAndRotation(shown.Position, shown.Rotation);
        }

        public override void OnDestroy()
        {
            if (guardingTagAdded && tags != null) tags.Remove(guardingTag);
            base.OnDestroy();
        }
    }
}
