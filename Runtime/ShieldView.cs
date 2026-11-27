using UnityEngine;

namespace Cleave
{
    /// <summary>
    /// The root of a shield's floating prefab: what is drawn in the off hand while it is held, and how it guards. Model
    /// it with the handle at the origin, its face toward +Z and its top toward +Y; the Blocker moves it between its
    /// Block Profile's rest and guard poses. Colliders and rigidbodies on it are removed when it is put in view
    /// (Blocker.HoldShield).
    /// </summary>
    [DisallowMultipleComponent]
    public class ShieldView : MonoBehaviour
    {
        [SerializeField] BlockProfile profile;

        public BlockProfile Profile
        {
            get => profile;
            set => profile = value;
        }
    }
}
