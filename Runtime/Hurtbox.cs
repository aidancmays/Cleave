using UnityEngine;

namespace Cleave
{
    /// <summary>
    /// Marks a trigger collider as a hit zone for swings: part of the Hittable above it, usually on a posed limb so
    /// the zone follows what is drawn (a monster leaning, leaping or lying on the ground) while the body's own
    /// upright collider does the walking. Triggers don't block anything, so a hurtbox never pushes players about.
    /// Put it on the Attacker's Hurtbox Mask layer (Ignore Raycast by default, which other raycasts skip).
    /// Swings count a trigger, or any collider on a layer outside their Hit Mask, only when it has one of these.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Collider))]
    public class Hurtbox : MonoBehaviour
    {
        /// <summary>Makes <paramref name="go"/> a hurtbox: a trigger box fitted to its mesh (grown by
        /// <paramref name="padding"/> metres each side), on <paramref name="layer"/>.</summary>
        public static Hurtbox Add(GameObject go, float padding = 0f, int layer = 2)
        {
            if (!go.TryGetComponent(out Collider collider))
            {
                var box = go.AddComponent<BoxCollider>(); // fits itself to the MeshFilter's bounds
                Vector3 scale = go.transform.lossyScale;
                if (padding > 0f)
                    box.size += new Vector3(
                        2f * padding / Mathf.Max(1e-4f, Mathf.Abs(scale.x)),
                        2f * padding / Mathf.Max(1e-4f, Mathf.Abs(scale.y)),
                        2f * padding / Mathf.Max(1e-4f, Mathf.Abs(scale.z)));
                collider = box;
            }
            collider.isTrigger = true;
            go.layer = layer;
            return go.TryGetComponent(out Hurtbox hurtbox) ? hurtbox : go.AddComponent<Hurtbox>();
        }
    }
}
