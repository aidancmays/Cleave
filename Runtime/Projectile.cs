using System;
using System.Collections.Generic;
using UnityEngine;

namespace Cleave
{
    /// <summary>What a flying shot does when it touches something.</summary>
    public enum ContactResult : byte
    {
        /// <summary>It flies on through (something that can't be hit now, the shooter).</summary>
        PassThrough,
        /// <summary>It stops there (and sticks where it stopped until it is cleared away).</summary>
        Stop,
    }

    /// <summary>
    /// One arrow (or bolt) in the air, on one machine: a picture moved along its exact ballistic path each frame
    /// (Ballistics), swept with a sphere cast from where it was to where it is so nothing is skipped. What it touches is
    /// handed to <see cref="Contact"/> (the Archer that shot it decides what that means on this machine); when it
    /// stops it stays stuck there, following what it stuck in, for Linger seconds. Not networked: every machine flies
    /// its own copy from the same start.
    /// </summary>
    public sealed class Projectile : MonoBehaviour
    {
        static readonly RaycastHit[] casts = new RaycastHit[16];
        static readonly IComparer<RaycastHit> byDistance = Comparer<RaycastHit>.Create((a, b) => a.distance.CompareTo(b.distance));

        Vector3 velocity;
        Vector3 gravity;
        float radius;
        float age;
        float maxTime;
        LayerMask hitMask;
        LayerMask hurtboxMask;
        Transform ignore;
        float linger;
        bool stopped;
        float stoppedAt;
        Transform stuckIn;
        bool stuck;
        Vector3 stuckPosition;
        Quaternion stuckRotation;

        /// <summary>Asked about each thing it touches, nearest first.</summary>
        public Func<Projectile, RaycastHit, ContactResult> Contact;

        /// <summary>It stopped (Contact said so) at this hit. Null collider = it flew too long and was given up.</summary>
        public event Action<Projectile, RaycastHit> Stopped;

        /// <summary>The Archer's number for the shot (the same on every machine).</summary>
        public int ShotId { get; private set; }

        /// <summary>0..1 how far the bow was drawn.</summary>
        public float Draw { get; private set; }

        public Vector3 Velocity => velocity;
        public bool IsStopped => stopped;
        public float Age => age;

        /// <summary>Sets it flying from where it is now.</summary>
        public void Launch(int shotId, float draw, Vector3 startVelocity, Vector3 startGravity, float castRadius, float maxFlightTime,
            LayerMask mask, LayerMask hurtboxes, Transform shooter, float lingerAfterStop)
        {
            ShotId = shotId;
            Draw = draw;
            velocity = startVelocity;
            gravity = startGravity;
            radius = castRadius;
            maxTime = maxFlightTime;
            hitMask = mask;
            hurtboxMask = hurtboxes;
            ignore = shooter;
            linger = lingerAfterStop;
            age = 0f;
            stopped = false;
            Face(velocity);
        }

        /// <summary>Flies it on by <paramref name="dt"/> straight away (to catch up a copy that started late).</summary>
        public void Advance(float dt)
        {
            if (dt > 0f) Fly(dt);
        }

        void Update()
        {
            if (stopped)
            {
                if (Time.time - stoppedAt >= linger) Destroy(gameObject);
                return;
            }
            Fly(Time.deltaTime);
        }

        void LateUpdate()
        {
            // Follows what it stuck in (without being parented to it, so a stretched collider doesn't stretch it).
            if (!stopped || !stuck) return;
            // What it was in has gone (a monster killed and removed): it goes too rather than hang in the air.
            if (stuckIn == null)
            {
                Destroy(gameObject);
                return;
            }
            transform.SetPositionAndRotation(stuckIn.TransformPoint(stuckPosition), stuckIn.rotation * stuckRotation);
        }

        void Fly(float dt)
        {
            // Fast shots are cut into pieces no longer than a metre or so, so the cast follows the curve.
            float distance = velocity.magnitude * dt;
            int steps = Mathf.Clamp(Mathf.CeilToInt(distance / 1.5f), 1, 16);
            float piece = dt / steps;
            for (int i = 0; i < steps && !stopped; i++)
            {
                Vector3 from = transform.position;
                Vector3 to = from, v = velocity;
                Ballistics.Step(ref to, ref v, gravity, piece);
                if (Sweep(from, to)) return;
                transform.position = to;
                velocity = v;
                age += piece;
                Face(velocity);
            }
            if (!stopped && age >= maxTime)
            {
                StopAt(default);
            }
        }

        // True when it stopped on something between from and to.
        bool Sweep(Vector3 from, Vector3 to)
        {
            Vector3 along = to - from;
            float length = along.magnitude;
            if (length < 1e-5f) return false;
            along /= length;
            int count = Physics.SphereCastNonAlloc(from, radius, along, casts, length, hitMask, QueryTriggerInteraction.Ignore);
            if (hurtboxMask != 0 && count < casts.Length)
            {
                // Hurtbox triggers (zones that follow a posed body) count too, if they carry a Hurtbox.
                var more = Physics.SphereCastAll(from, radius, along, length, hurtboxMask, QueryTriggerInteraction.Collide);
                foreach (RaycastHit hit in more)
                {
                    if (count >= casts.Length) break;
                    if (hit.collider != null && hit.collider.TryGetComponent(out Hurtbox box) && box.isActiveAndEnabled) casts[count++] = hit;
                }
            }
            Array.Sort(casts, 0, count, byDistance);
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = casts[i];
                if (hit.collider == null) continue;
                if (ignore != null && hit.collider.transform.IsChildOf(ignore)) continue;
                // A cast that starts inside a collider reports no point.
                if (hit.distance <= 0f && hit.point == Vector3.zero)
                {
                    hit.point = from;
                    hit.normal = -along;
                }
                ContactResult result = Contact != null ? Contact(this, hit) : ContactResult.Stop;
                if (result == ContactResult.PassThrough) continue;
                // Nose at the point, a little in.
                transform.position = hit.point + along * 0.05f;
                Face(along);
                StopAt(hit);
                return true;
            }
            return false;
        }

        void StopAt(RaycastHit hit)
        {
            stopped = true;
            stoppedAt = Time.time;
            // Stays stuck in what it hit as that moves (a monster walking off with it).
            if (hit.collider != null)
            {
                stuckIn = hit.collider.transform;
                stuck = true;
                stuckPosition = stuckIn.InverseTransformPoint(transform.position);
                stuckRotation = Quaternion.Inverse(stuckIn.rotation) * transform.rotation;
            }
            Stopped?.Invoke(this, hit);
            if (hit.collider == null) Destroy(gameObject);
        }

        void Face(Vector3 direction)
        {
            if (direction.sqrMagnitude > 1e-8f) transform.rotation = Quaternion.LookRotation(direction);
        }

        /// <summary>Takes it away now (another copy has taken its place).</summary>
        public void Clear() => Destroy(gameObject);
    }
}
