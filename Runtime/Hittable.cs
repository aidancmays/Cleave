using System;
using UnityEngine;

namespace Cleave
{
    /// <summary>
    /// Something melee swings can land on: a monster, a training dummy, a breakable urn. Put it on the root of a
    /// networked object (with a NetworkObject); its colliders, children included, take the hits. The server raises
    /// Struck for each hit, and your code decides what it does (spend health, flinch, break). With Push Rigidbody on,
    /// a non-kinematic Rigidbody here is knocked back too.
    ///
    /// Networked rigidbodies without a Hittable (loose props) are still knocked about by swings, if the Attacker
    /// allows it.
    /// </summary>
    [DisallowMultipleComponent]
    public class Hittable : MonoBehaviour
    {
        [Tooltip("Knock this object's Rigidbody back when hit (server).")]
        [SerializeField] bool pushRigidbody = true;
        [Tooltip("Multiplies the knockback impulse it takes.")]
        [Min(0f)] [SerializeField] float knockbackScale = 1f;
        [Tooltip("Off: swings pass through it as if it weren't there (dead, say).")]
        [SerializeField] bool canBeHit = true;

        Rigidbody body;

        /// <summary>Server: a swing landed on it.</summary>
        public event Action<MeleeHit> Struck;

        /// <summary>Server: a swing landed on any Hittable (for debug panels, hit sounds and the like).</summary>
        public static event Action<Hittable, MeleeHit> AnyStruck;

        public bool CanBeHit
        {
            get => canBeHit && isActiveAndEnabled;
            set => canBeHit = value;
        }

        static int serverDecidesCount;
        bool serverDecides;

        /// <summary>
        /// Who decides whether a swing touches this. False (the default): the attacker's own machine, so hits always
        /// land where they are seen to. True: the server, sweeping its own copy of the swing (fairer between players,
        /// for player-versus-player). Set it the same on every machine.
        /// </summary>
        public bool ServerDecides
        {
            get => serverDecides;
            set
            {
                if (value == serverDecides) return;
                serverDecides = value;
                serverDecidesCount += value ? 1 : -1;
            }
        }

        /// <summary>Some Hittable wants the server to decide its hits (so the server sweeps others' swings).</summary>
        public static bool AnyServerDecides => serverDecidesCount > 0;

        void OnDestroy() => ServerDecides = false;

        void Awake() => body = GetComponent<Rigidbody>();

        /// <summary>Server: applies a hit (the Attacker calls this once it has checked the owner's report).</summary>
        public void ServerStrike(MeleeHit hit)
        {
            if (!CanBeHit) return;
            if (pushRigidbody && body != null && !body.isKinematic && hit.Knockback > 0f)
                body.AddForceAtPosition(hit.Direction * hit.Knockback * knockbackScale, hit.Point, ForceMode.Impulse);
            Struck?.Invoke(hit);
            AnyStruck?.Invoke(this, hit);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            AnyStruck = null;
            serverDecidesCount = 0;
        }
    }
}
