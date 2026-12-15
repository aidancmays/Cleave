using System;
using System.Collections.Generic;
using Hindsight;
using Unity.Netcode;
using UnityEngine;

namespace Cleave
{
    /// <summary>Where an Archer is in a shot.</summary>
    public enum DrawPhase : byte
    {
        Idle,
        /// <summary>The attack is held: the string is coming back (and past full draw, held there).</summary>
        Drawing,
        /// <summary>After a shot, before the next draw can start.</summary>
        Recovering,
    }

    /// <summary>Where a shot ended up on the server's word, for the game to leave an arrow there.</summary>
    public struct ShotLanding
    {
        public int ShotId;
        public Vector3 Point;
        /// <summary>Which way it was flying (unit length).</summary>
        public Vector3 Direction;
        /// <summary>The surface's facing there.</summary>
        public Vector3 Normal;
        /// <summary>It went into something that stays put (a wall, the ground), so it can stay where it is. False: it
        /// hit something loose and falls.</summary>
        public bool Stuck;
        /// <summary>0..1 how far the bow was drawn.</summary>
        public float Draw;
    }

    /// <summary>
    /// Lets a networked player shoot a bow: hold the attack to draw, let go to shoot. Put it on the player root (with a
    /// NetworkObject) next to the Attacker, and give it the eyes (Aim). Nothing here reads input: the owner's input code
    /// sets <see cref="TriggerHeld"/> every frame, and whatever equips weapons calls <see cref="Hold"/> on every machine
    /// with the bow's floating prefab (a BowView).
    ///
    /// The owner runs the draw, so it answers at once. Letting go after Min Draw shoots from the eyes along the view
    /// (plus the sway of a bow held too long). The shot is a Projectile flown on every machine from the same start:
    /// the owner's copy decides what it hits (as a melee swing does, reported to the server and checked loosely against
    /// the shot's path), except Hittables with ServerDecides, which the server's own copy decides. Everyone else's copy
    /// is only a picture. The server is asked before every shot (<see cref="ServerCanShoot"/>: ammo, say) and hears where
    /// each one landed (<see cref="ServerLanded"/>), to leave the arrow there. Hits go to Hittables as MeleeHits (the
    /// Attacker on this object as their attacker, no melee weapon) and are raised on every machine through
    /// <see cref="Impacts"/>.
    /// </summary>
    [DisallowMultipleComponent]
    public class Archer : NetworkBehaviour
    {
        [Tooltip("The eyes: shots leave from here along its forward. Usually the head or camera.")]
        [SerializeField] Transform aim;
        [Tooltip("Optional. The bow goes in here. Empty = the Attacker's weapon anchor if there is one, else one is made under Aim.")]
        [SerializeField] Transform weaponAnchor;
        [Tooltip("What shots can hit (walls included, so they stop shots).")]
        [SerializeField] LayerMask hitMask = Physics.DefaultRaycastLayers;
        [Tooltip("Layers Hurtbox triggers are on (only colliders with a Hurtbox count there).")]
        [SerializeField] LayerMask hurtboxMask = 1 << 2; // Ignore Raycast
        [Tooltip("Knock networked rigidbodies with no Hittable (loose props) about when hit.")]
        [SerializeField] bool pushLooseBodies = true;
        [Tooltip("The server accepts a reported hit up to this many metres from the shot's path (lag, moving targets).")]
        [Min(0f)] [SerializeField] float claimTolerance = 2f;
        [Tooltip("The server accepts a shot from up to this far from the shooter's eyes.")]
        [Min(0f)] [SerializeField] float originTolerance = 1.5f;
        [Tooltip("Seconds a stopped arrow stays stuck where it hit before it is cleared away (the game may leave its own in its place).")]
        [Min(0f)] [SerializeField] float linger = 1.5f;

        [Header("Look")]
        [Tooltip("How quickly the bow follows its pose.")]
        [Min(1f)] [SerializeField] float follow = 16f;
        [Tooltip("How far (metres) the bow shakes at its hardest sway.")]
        [Min(0f)] [SerializeField] float maxShake = 0.012f;
        [Tooltip("How far (metres) the idle bow drifts.")]
        [Min(0f)] [SerializeField] float idleSway = 0.008f;

        readonly NetworkVariable<bool> drawing = new(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        BowView view;
        RangedWeapon weapon;
        Attacker attacker;
        DrawPhase phase;
        float phaseStart;
        float drawStart;
        bool lastTrigger;
        int nextShot;
        int swaySeed;
        float holdPaidUntil;
        Vector3 shownPosition;
        Quaternion shownRotation = Quaternion.identity;
        bool hasShown;

        // Server: shots it has let go, by id, so reported hits can be checked against them.
        sealed class Shot
        {
            public Vector3 Origin, Velocity, Gravity;
            public float At, Draw, Damage, Knockback;
            public bool Hit, Landed;
            public Projectile Copy;
        }
        readonly Dictionary<int, Shot> shots = new Dictionary<int, Shot>();
        readonly List<int> stale = new List<int>();
        float lastServerShot = float.NegativeInfinity;

        // Every machine: this machine's copies of shots in the air, by id.
        readonly Dictionary<int, Projectile> flying = new Dictionary<int, Projectile>();

        /// <summary>Owner: is the attack button down this frame? Set it every frame from input.</summary>
        public bool TriggerHeld { get; set; }

        /// <summary>Owner: while true no draw starts and a draw is dropped without shooting (carrying, a menu open...).</summary>
        public bool Suppressed { get; set; }

        /// <summary>Owner: pays a stamina cost (the draw, and holding at full draw). False = it can't be paid: no draw, or
        /// a held draw is let go.</summary>
        public Func<float, bool> PayStamina { get; set; }

        /// <summary>Owner: asked before a draw starts. False = no draw.</summary>
        public Func<bool> CanStart { get; set; }

        /// <summary>Owner: is there anything to shoot? False = pressing the attack only dry-fires (<see cref="DryFired"/>).</summary>
        public Func<bool> HasAmmo { get; set; }

        /// <summary>Owner: multiplies every shot's damage (stats).</summary>
        public float DamageMultiplier { get; set; } = 1f;

        /// <summary>Owner: multiplies every shot's damage on top, for the held bow's own quality (material, blessing).</summary>
        public float WeaponDamageMultiplier { get; set; } = 1f;

        /// <summary>Server: a reported hit's damage is capped at this many times the bow's Full Damage.</summary>
        public float DamageClaimLimit { get; set; } = 2f;

        /// <summary>Server: asked before accepting each shot (has ammo, say). False = the shot is refused: it flies on
        /// no other machine and can't hit anything.</summary>
        public Func<bool> ServerCanShoot { get; set; }

        /// <summary>Server: a shot was accepted (spend the ammo, wear the bow).</summary>
        public event Action<ShotSpec> ServerShot;

        /// <summary>Server: one of this archer's shots struck a Hittable (after the hit was checked).</summary>
        public event Action<MeleeHit> ServerHitLanded;

        /// <summary>Server: a shot stopped in the world (as the shooter saw it, checked against its path). Leave an arrow there.</summary>
        public event Action<ShotLanding> ServerLanded;

        /// <summary>Every machine: a draw started.</summary>
        public event Action DrawStarted;

        /// <summary>Every machine: a draw ended, with a shot (true) or without.</summary>
        public event Action<bool> DrawEnded;

        /// <summary>Every machine: a shot left the bow (this machine's copy of it).</summary>
        public event Action<Projectile> Fired;

        /// <summary>Every machine: this machine's copy of a shot stopped (hit is default if it flew too long).</summary>
        public event Action<Projectile, RaycastHit> ShotStopped;

        /// <summary>Owner: the attack was pressed with nothing to shoot.</summary>
        public event Action DryFired;

        public Transform Aim => aim != null ? aim : transform;
        public RangedWeapon Weapon => weapon;
        public BowView Held => view;
        public DrawPhase Phase => phase;

        /// <summary>Every machine: the bow is being drawn (or held drawn).</summary>
        public bool IsDrawing => phase == DrawPhase.Drawing;

        /// <summary>Seconds the current draw has been held (0 when not drawing).</summary>
        public float HeldFor => phase == DrawPhase.Drawing ? Time.time - drawStart : 0f;

        /// <summary>0..1 how far the bow is drawn now.</summary>
        public float Draw => weapon != null ? weapon.DrawFor(HeldFor) : 0f;

        /// <summary>Walk speed multiplier (slower while drawing).</summary>
        public float SpeedMultiplier => IsDrawing && weapon != null ? weapon.DrawingSpeed : 1f;

        /// <summary>False while drawing.</summary>
        public bool CanSprint => !IsDrawing;

        void Awake()
        {
            attacker = GetComponent<Attacker>();
        }

        Transform Anchor()
        {
            if (weaponAnchor != null) return weaponAnchor;
            if (attacker != null && attacker.WeaponAnchor != null) return weaponAnchor = attacker.WeaponAnchor;
            weaponAnchor = new GameObject("Bow Anchor").transform;
            weaponAnchor.SetParent(Aim, false);
            return weaponAnchor;
        }

        public override void OnNetworkSpawn()
        {
            if (!IsOwner) drawing.OnValueChanged += OnDrawingChanged;
        }

        public override void OnNetworkDespawn()
        {
            drawing.OnValueChanged -= OnDrawingChanged;
            foreach (Projectile p in flying.Values)
                if (p != null) p.Clear();
            flying.Clear();
            shots.Clear();
        }

        /// <summary>
        /// Every machine: puts a bow's floating prefab in view (an instance, without its colliders and rigidbodies), or
        /// takes the current one away with null. Drops any draw. Returns the instance.
        /// </summary>
        public BowView Hold(BowView prefab)
        {
            Drop();
            if (view != null) Destroy(view.gameObject);
            view = null;
            weapon = null;
            hasShown = false;
            if (prefab == null) return null;

            view = Instantiate(prefab, Anchor(), false);
            view.name = prefab.name;
            foreach (Joint joint in view.GetComponentsInChildren<Joint>(true)) DestroyImmediate(joint);
            foreach (Collider collider in view.GetComponentsInChildren<Collider>(true)) DestroyImmediate(collider);
            foreach (Rigidbody body in view.GetComponentsInChildren<Rigidbody>(true)) DestroyImmediate(body);
            weapon = view.Weapon;
            if (weapon == null) Debug.LogWarning($"Cleave: '{prefab.name}' has no Ranged Weapon on its Bow View, so it can't shoot.", prefab);
            else
            {
                shownPosition = weapon.HoldOffset;
                shownRotation = weapon.HoldRotation;
                hasShown = true;
                view.transform.SetLocalPositionAndRotation(shownPosition, shownRotation);
            }
            view.Pose(0f, false);
            return view;
        }

        void Update()
        {
            if (!IsSpawned) return;
            if (IsOwner) UpdateOwner();
            else if (phase == DrawPhase.Recovering && weapon != null && Time.time - phaseStart >= weapon.RecoveryTime) phase = DrawPhase.Idle;
            if (IsServer) ForgetOldShots();
        }

        // ---- Owner ----

        void UpdateOwner()
        {
            bool trigger = TriggerHeld;
            bool pressed = trigger && !lastTrigger;
            lastTrigger = trigger;
            bool blocked = Suppressed || weapon == null;

            switch (phase)
            {
                case DrawPhase.Idle:
                    if (!pressed || blocked) break;
                    if (HasAmmo != null && !HasAmmo())
                    {
                        DryFired?.Invoke();
                        break;
                    }
                    if (CanStart != null && !CanStart()) break;
                    if (PayStamina != null && !PayStamina(weapon.DrawStaminaCost)) break;
                    BeginDraw();
                    drawing.Value = true;
                    break;

                case DrawPhase.Drawing:
                    if (blocked || (HasAmmo != null && !HasAmmo()))
                    {
                        EndDraw(false);
                        break;
                    }
                    float held = Time.time - drawStart;
                    // Holding at full draw costs stamina; when it can't be paid, the string slips and the arrow goes.
                    if (held > weapon.DrawTime && weapon.HoldStaminaPerSecond > 0f && PayStamina != null)
                    {
                        float from = Mathf.Max(holdPaidUntil, drawStart + weapon.DrawTime);
                        float due = (Time.time - from) * weapon.HoldStaminaPerSecond;
                        if (due >= 0.25f)
                        {
                            if (!PayStamina(due))
                            {
                                LetGo(held);
                                break;
                            }
                            holdPaidUntil = Time.time;
                        }
                    }
                    if (!trigger) LetGo(held);
                    break;

                case DrawPhase.Recovering:
                    if (Time.time - phaseStart >= weapon.RecoveryTime) phase = DrawPhase.Idle;
                    break;
            }
        }

        void BeginDraw()
        {
            phase = DrawPhase.Drawing;
            drawStart = Time.time;
            phaseStart = Time.time;
            holdPaidUntil = float.NegativeInfinity;
            swaySeed = UnityEngine.Random.Range(0, 1000);
            DrawStarted?.Invoke();
        }

        // Owner: let go after holding for held seconds. Under Min Draw nothing is shot.
        void LetGo(float held)
        {
            if (!weapon.Fires(held))
            {
                EndDraw(false);
                return;
            }
            ShotSpec spec = weapon.ShotFor(held);
            spec.Damage *= DamageMultiplier * WeaponDamageMultiplier;
            Vector2 sway = Ballistics.Sway(Time.time, weapon.SwayFor(held), weapon.MaxSway, weapon.SwayRate, swaySeed);
            Transform eyes = Aim;
            Vector3 direction = Ballistics.Swayed(eyes.forward, eyes.up, sway).normalized;
            Vector3 origin = eyes.position;
            Vector3 velocity = direction * spec.Speed;
            int id = ++nextShot;
            ownDamage[id] = spec.Damage;
            if (ownDamage.Count > 32) ownDamage.Remove(id - 32);

            EndDraw(true);
            Launch(id, spec.Draw, origin, velocity, weapon.Gravity, 0f, true);
            ShotRpc(id, origin, velocity, spec.Draw, spec.Damage, spec.Knockback);
        }

        void EndDraw(bool shot)
        {
            bool was = phase == DrawPhase.Drawing;
            if (shot)
            {
                phase = DrawPhase.Recovering;
                phaseStart = Time.time;
            }
            else phase = DrawPhase.Idle;
            if (IsSpawned && IsOwner && drawing.Value) drawing.Value = false;
            if (was) DrawEnded?.Invoke(shot);
        }

        /// <summary>Owner: drops a draw without shooting.</summary>
        public void CancelDraw()
        {
            if (phase == DrawPhase.Drawing) EndDraw(false);
        }

        void Drop()
        {
            if (phase == DrawPhase.Drawing) EndDraw(false);
            phase = DrawPhase.Idle;
        }

        // ---- Flying ----

        enum Copy : byte
        {
            /// <summary>The shooter's own: decides what it hits (but targets the server decides).</summary>
            Owner,
            /// <summary>The server's, for someone else's shot: decides only targets the server decides.</summary>
            Server,
            /// <summary>Anyone else's: only a picture.</summary>
            Picture,
        }

        void Launch(int id, float draw, Vector3 origin, Vector3 velocity, Vector3 gravity, float lateBy, bool mine)
        {
            Copy copy = mine ? Copy.Owner : IsServer ? Copy.Server : Copy.Picture;
            GameObject model = view != null ? view.Projectile : null;
            GameObject go = model != null ? Instantiate(model, origin, Quaternion.LookRotation(velocity)) : new GameObject("Shot");
            go.transform.position = origin;
            foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) DestroyImmediate(c);
            foreach (Rigidbody b in go.GetComponentsInChildren<Rigidbody>(true)) DestroyImmediate(b);
            Projectile p = go.GetComponent<Projectile>();
            if (p == null) p = go.AddComponent<Projectile>();
            float radius = weapon != null ? weapon.Radius : 0.03f;
            float maxTime = weapon != null ? weapon.MaxFlightTime : 6f;
            p.Launch(id, draw, velocity, gravity, radius, maxTime, hitMask, hurtboxMask, transform, linger);
            p.Contact = (shot, hit) => Contact(shot, hit, copy);
            p.Stopped += (shot, hit) => OnStopped(shot, hit, copy);
            flying[id] = p;
            if (IsServer && shots.TryGetValue(id, out Shot record)) record.Copy = p;
            Fired?.Invoke(p);
            if (lateBy > 0f) p.Advance(Mathf.Min(lateBy, 0.5f));
        }

        // What a copy of a shot does on touching something, on this machine.
        ContactResult Contact(Projectile shot, RaycastHit hit, Copy copy)
        {
            Collider collider = hit.collider;
            Component target = TargetOf(collider, out NetworkObject network, out bool passes);
            if (passes) return ContactResult.PassThrough;
            if (target == null) return ContactResult.Stop; // the world: OnStopped deals with it

            bool serverDecides = target is Hittable decided && decided.ServerDecides;
            switch (copy)
            {
                case Copy.Owner:
                    // The server decides this one (it has its own copy); here the arrow only stops.
                    if (serverDecides && !IsServer) return ContactResult.Stop;
                    OwnerHit(shot, target, network, hit);
                    return ContactResult.Stop;
                case Copy.Server:
                    if (serverDecides) ServerDecideHit(shot, target, network, hit);
                    // Anything else the shooter decides; the server's copy stops there all the same.
                    return ContactResult.Stop;
                default:
                    return ContactResult.Stop;
            }
        }

        // A Hittable, a loose networked body, nothing (passes: a Hittable that can't be hit now, a loose body it may not
        // push), or null: solid.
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
            if (body != null && !body.isKinematic && network != null && pushLooseBodies) return body;
            return null;
        }

        void OwnerHit(Projectile shot, Component target, NetworkObject network, RaycastHit hit)
        {
            Vector3 direction = shot.Velocity.sqrMagnitude > 0f ? shot.Velocity.normalized : Aim.forward;
            if (target is Hittable)
            {
                Impact impact = MakeImpact(ImpactKind.Target, hit.point, hit.normal, direction, target.gameObject, shot.Draw);
                impact.Damage = ShotDamage(shot.ShotId);
                Impacts.Raise(impact);
            }
            if (network != null) HitRpc(shot.ShotId, network, hit.point, direction, NetClock.ViewTime);
            else if (IsServer && target is Hittable local) ServerApply(shot.ShotId, local, null, hit.point, direction, NetClock.ViewTime, false);
            // A loose body: it falls where it hit.
            if (target is Rigidbody) LandRpc(shot.ShotId, hit.point, direction, hit.normal, false);
        }

        // Owner: this shot's damage (for the impact it raises at once; the server works out its own).
        float ShotDamage(int id) => ownDamage.TryGetValue(id, out float d) ? d : 0f;
        readonly Dictionary<int, float> ownDamage = new Dictionary<int, float>();

        void OnStopped(Projectile shot, RaycastHit hit, Copy copy)
        {
            if (flying.TryGetValue(shot.ShotId, out Projectile known) && known == shot) flying.Remove(shot.ShotId);
            ShotStopped?.Invoke(shot, hit);
            if (copy != Copy.Owner || hit.collider == null) return;
            // The shooter's arrow went into the world (not a target): the server leaves one there.
            // Anything with a Hittable is a target even if it can't be hit any more: the hit just landed may have
            // killed it, and an arrow left there would hang in the air where it stood.
            Component target = TargetOf(hit.collider, out _, out _);
            if (target != null || hit.collider.GetComponentInParent<Hittable>() != null) return;
            Vector3 direction = shot.Velocity.sqrMagnitude > 0f ? shot.Velocity.normalized : Aim.forward;
            Rigidbody body = hit.collider.attachedRigidbody;
            bool stays = body == null || body.isKinematic;
            LandRpc(shot.ShotId, hit.point, direction, hit.normal, stays);
        }

        Impact MakeImpact(ImpactKind kind, Vector3 point, Vector3 normal, Vector3 direction, GameObject target, float draw) => new Impact
        {
            Kind = kind,
            Point = point,
            Normal = normal,
            Direction = direction,
            DamageType = weapon != null ? weapon.DamageType : null,
            Charged = draw >= 0.99f,
            Attacker = attacker,
            Target = target,
        };

        // ---- Network ----

        // Server: the owner let a shot go. Checked (from near their eyes, no faster than the bow shoots, not too often,
        // and ServerCanShoot), remembered for checking its hits, then flown on every other machine.
        [Rpc(SendTo.Server)]
        void ShotRpc(int id, Vector3 origin, Vector3 velocity, float draw, float damage, float knockback)
        {
            bool ok = weapon != null
                      && (origin - Aim.position).sqrMagnitude <= originTolerance * originTolerance
                      && velocity.magnitude <= weapon.FullSpeed * 1.05f + 0.1f
                      && Time.time - lastServerShot >= weapon.RecoveryTime * 0.5f
                      && (ServerCanShoot == null || ServerCanShoot());
            if (!ok)
            {
                if (IsOwner) return; // the host's own: nothing to take back
                RefusedRpc(id);
                return;
            }
            lastServerShot = Time.time;
            draw = Mathf.Clamp01(draw);
            damage = Mathf.Clamp(damage, 0f, weapon.FullDamage * Mathf.Max(1f, DamageClaimLimit));
            knockback = Mathf.Clamp(knockback, 0f, weapon.FullKnockback * 2f);
            var record = new Shot
            {
                Origin = origin, Velocity = velocity, Gravity = weapon.Gravity, At = Time.time,
                Draw = draw, Damage = damage, Knockback = knockback,
            };
            shots[id] = record;
            if (IsOwner && flying.TryGetValue(id, out Projectile own)) record.Copy = own;
            else Launch(id, draw, origin, velocity, weapon.Gravity, 0f, false);
            ServerShot?.Invoke(new ShotSpec { Draw = draw, Damage = damage, Knockback = knockback, Speed = velocity.magnitude, ShotId = id });
            FlyRpc(id, origin, velocity, draw);
        }

        // Owner: the server refused a shot; take its arrow back.
        [Rpc(SendTo.Owner)]
        void RefusedRpc(int id)
        {
            if (flying.TryGetValue(id, out Projectile p) && p != null) p.Clear();
            flying.Remove(id);
        }

        // Everyone but the server and the shooter: fly a picture of the shot.
        [Rpc(SendTo.NotServer)]
        void FlyRpc(int id, Vector3 origin, Vector3 velocity, float draw)
        {
            if (IsOwner || weapon == null) return;
            Launch(id, draw, origin, velocity, weapon.Gravity, 0f, false);
        }

        // Server: the owner's shot hit something they decide. Checked against the shot's path.
        [Rpc(SendTo.Server)]
        void HitRpc(int id, NetworkObjectReference target, Vector3 point, Vector3 direction, double viewTime)
        {
            if (!target.TryGet(out NetworkObject network)) return;
            Hittable hittable = network.GetComponentInChildren<Hittable>();
            if (hittable != null && hittable.ServerDecides && !IsOwner) return;
            if (hittable != null) ServerApply(id, hittable, network, point, direction, viewTime, true);
            else if (pushLooseBodies && network.TryGetComponent(out Rigidbody body) && !body.isKinematic
                     && shots.TryGetValue(id, out Shot shot) && OnPath(shot, point))
                body.AddForceAtPosition(direction.normalized * shot.Knockback, point, ForceMode.Impulse);
        }

        // Server: a hit by one of this archer's shots (once a shot: arrows don't go through).
        void ServerApply(int id, Hittable hittable, NetworkObject network, Vector3 point, Vector3 direction, double viewTime, bool tellOthers)
        {
            if (!shots.TryGetValue(id, out Shot shot) || shot.Hit) return;
            if (!OnPath(shot, point)) return;
            shot.Hit = true;
            // The server's copy has had its turn: the shooter's word stands.
            if (shot.Copy != null && !IsOwner) shot.Copy.Clear();
            MeleeHit hit = MakeHit(shot, point, direction, viewTime);
            hittable.ServerStrike(hit);
            ServerHitLanded?.Invoke(hit);
            if (tellOthers && network != null) ImpactRpc(network, point, direction, shot.Draw, false, hit.Damage);
        }

        // Server (its own copy of someone else's shot): a target the server decides.
        void ServerDecideHit(Projectile copy, Component target, NetworkObject network, RaycastHit contact)
        {
            if (!(target is Hittable hittable) || network == null) return;
            if (!shots.TryGetValue(copy.ShotId, out Shot shot) || shot.Hit) return;
            shot.Hit = true;
            Vector3 direction = copy.Velocity.sqrMagnitude > 0f ? copy.Velocity.normalized : shot.Velocity.normalized;
            MeleeHit hit = MakeHit(shot, contact.point, direction, NetClock.ViewTime);
            hittable.ServerStrike(hit);
            ServerHitLanded?.Invoke(hit);
            ImpactRpc(network, contact.point, direction, shot.Draw, true, hit.Damage);
        }

        MeleeHit MakeHit(Shot shot, Vector3 point, Vector3 direction, double viewTime) => new MeleeHit
        {
            Attacker = attacker,
            Weapon = null,
            Point = point,
            Direction = direction.sqrMagnitude > 0f ? direction.normalized : shot.Velocity.normalized,
            Damage = shot.Damage,
            Knockback = shot.Knockback,
            Charged = shot.Draw >= 0.99f,
            Charge = shot.Draw,
            DamageType = weapon != null ? weapon.DamageType : null,
            ViewTime = viewTime,
        };

        // Server: the owner's arrow stopped in the world.
        [Rpc(SendTo.Server)]
        void LandRpc(int id, Vector3 point, Vector3 direction, Vector3 normal, bool stuck)
        {
            if (!shots.TryGetValue(id, out Shot shot) || shot.Landed) return;
            if (!OnPath(shot, point)) return;
            shot.Landed = true;
            ServerLanded?.Invoke(new ShotLanding
            {
                ShotId = id, Point = point, Direction = direction.sqrMagnitude > 0f ? direction.normalized : shot.Velocity.normalized,
                Normal = normal, Stuck = stuck, Draw = shot.Draw,
            });
        }

        bool OnPath(Shot shot, Vector3 point)
        {
            float maxTime = weapon != null ? weapon.MaxFlightTime : 6f;
            float d = Ballistics.DistanceToPath(shot.Origin, shot.Velocity, shot.Gravity, point, maxTime, out _);
            return d <= claimTolerance + (weapon != null ? weapon.Radius : 0f);
        }

        // A hit landed: every machine but the shooter's (unless the server decided it).
        [Rpc(SendTo.Everyone)]
        void ImpactRpc(NetworkObjectReference target, Vector3 point, Vector3 direction, float draw, bool serverDecided, float damage)
        {
            if (IsOwner && !serverDecided) return;
            GameObject struck = target.TryGet(out NetworkObject network) ? network.gameObject : null;
            Hittable hittable = network != null ? network.GetComponentInChildren<Hittable>() : null;
            if (hittable != null) struck = hittable.gameObject;
            Impact impact = MakeImpact(ImpactKind.Target, point, -direction, direction, struck, draw);
            impact.Damage = damage;
            Impacts.Raise(impact);
        }

        void ForgetOldShots()
        {
            if (shots.Count == 0) return;
            float keep = (weapon != null ? weapon.MaxFlightTime : 6f) + 3f;
            stale.Clear();
            foreach (var pair in shots)
                if (Time.time - pair.Value.At > keep) stale.Add(pair.Key);
            foreach (int id in stale) shots.Remove(id);
        }

        void OnDrawingChanged(bool previous, bool current)
        {
            if (current)
            {
                if (phase != DrawPhase.Drawing) BeginDraw();
            }
            else if (phase == DrawPhase.Drawing)
            {
                // Dropped, or the shot is on its way (FlyRpc): it recovers either way.
                phase = DrawPhase.Recovering;
                phaseStart = Time.time;
                DrawEnded?.Invoke(false);
            }
        }

        // ---- Look ----

        void LateUpdate()
        {
            if (view == null || weapon == null) return;
            float held = HeldFor;
            float draw = weapon.DrawFor(held);
            Vector3 position = Vector3.Lerp(weapon.HoldOffset, weapon.DrawnOffset, Smooth(Mathf.Clamp01(draw * 2.5f)));
            Quaternion rotation = Quaternion.Slerp(weapon.HoldRotation, weapon.DrawnRotation, Smooth(Mathf.Clamp01(draw * 2.5f)));
            if (phase == DrawPhase.Drawing)
            {
                float sway = weapon.SwayFor(held);
                if (sway > 0f)
                {
                    // The bow wanders with the aim, and trembles.
                    Vector2 off = Ballistics.Sway(Time.time, sway, weapon.MaxSway, weapon.SwayRate, swaySeed);
                    rotation = Quaternion.Euler(-off.x, off.y, 0f) * rotation;
                    float t = Time.time * 30f;
                    position += new Vector3(Mathf.PerlinNoise(t, 0.2f) - 0.5f, Mathf.PerlinNoise(0.9f, t) - 0.5f, 0f) * (2f * maxShake * sway);
                }
            }
            else
            {
                float t = Time.time;
                position += new Vector3(Mathf.Sin(t * 1.3f), Mathf.Sin(t * 2.1f) * 0.7f, 0f) * idleSway;
            }
            float k = hasShown ? 1f - Mathf.Exp(-follow * Time.deltaTime) : 1f;
            shownPosition = Vector3.Lerp(shownPosition, position, k);
            shownRotation = Quaternion.Slerp(shownRotation, rotation, k);
            hasShown = true;
            view.transform.SetLocalPositionAndRotation(shownPosition, shownRotation);
            view.Pose(draw, phase == DrawPhase.Drawing);
        }

        static float Smooth(float t) => t * t * (3f - 2f * t);
    }
}
