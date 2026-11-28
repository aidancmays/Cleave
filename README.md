# Cleave

First-person melee for co-op games on Netcode for GameObjects. Tap the attack for a quick swing; hold it to wind up
a charged swing that hits harder, knocks further and costs more stamina. There are no hands or animations: the
weapon floats in front of the view and is swung procedurally.

## Requirements

- Unity 6.3 (6000.3) or newer
- Netcode for GameObjects 2.7+
- **Gameplay Tags** (`com.aidancmays.gameplay-tags`)

## Pieces

| Piece | What it does |
|---|---|
| **Melee Weapon** (Create > Cleave > Melee Weapon) | A kind of weapon: damage, charged damage multiplier, reach, hit radius, per-hit damage falloff (no cap on targets), knockback, timings (tap time, charge time, swing and recovery times), the quick and charged swing styles (Slash, Overhead, Thrust, or Spin, which turns the player round further the more it is charged) and arc, stamina costs, where it floats, walk speed while charging, and the damage type (a Gameplay Tag) of its quick and charged attacks, passed on in `MeleeHit.DamageType`. |
| **Weapon View** | The root of a weapon's floating prefab, pointing to its Melee Weapon. Model it along +Y with the grip at the origin. Its colliders and rigidbodies are removed when it is put in view. |
| **Attacker** | On the player root (with a NetworkObject). Holds a Weapon View in front of Aim and runs attacks. |
| **Hittable** | On anything swings can land on (with a NetworkObject). The server raises `Struck(MeleeHit)`; your code spends health, flinches, breaks. Optionally knocks its Rigidbody back. |
| **Training Dummy** | Next to a Hittable: rocks when hit and keeps a tally. |
| **Block Profile** (Create > Cleave > Block Profile) | How a shield, or a weapon held up to block, guards: share of damage stopped (per damage type too), the most one block stops, stamina per damage stopped, parry window, flat parry stamina, the most a parry stops, recovery after a parry, raise time, the angle and heights it covers, and its poses. |
| **Shield View** | The root of a shield's floating prefab, pointing to its Block Profile. Handle at the origin, face toward +Z. |
| **Blocker** | Next to the Attacker. Holds the guard up, parries, and resolves hits against it on the owner. |

## How an attack goes

1. Press: the weapon pulls back (wind-up). Let go within the weapon's **Tap Time** for a quick swing.
2. Hold longer and it charges over **Charge Time**, pulling further back. Walk speed drops to **Charging Speed** and
   sprinting stops. The weapon shakes, harder the longer it is held. Holding on past full charge adds up to
   **Overcharge Damage Bonus** more damage, and at **Auto Swing Time** (from the press) it swings by itself.
3. Let go: the stamina cost is paid (`PayStamina`; false = no swing) and the swing sweeps its arc. Damage,
   knockback and cost go from the quick attack's to the full charge's with the charge.
4. After the swing comes **Recovery**. A press during the swing or recovery is queued and starts once it ends.

Quick slashes alternate direction; charged swings use the charged style.

## Wiring it up

Nothing in Cleave reads input or knows your inventory.

- Every frame on the owner: `attacker.TriggerHeld = attackButton.IsPressed()`. Set `Suppressed` while attacks
  shouldn't start (carrying, a menu open): a wind-up in progress is then dropped without swinging.
- On every machine, when the held weapon changes: `attacker.Hold(weaponViewPrefab)` (null to put it away). It
  returns the instance, for adding your own components (a print style, say).
- Optional: `PayStamina = cost => ...`, `CanStart = () => ...`, `DamageMultiplier`, `SpeedMultiplier` and
  `CanSprint` for your movement, the `Swung` and `Contact` events for sounds and effects, Blocked By tags.

## Blocking and parrying

- Every frame on the owner: `blocker.GuardHeld = blockButton.IsPressed()`. The Attacker's trigger, pressed while the
  guard is up, parries. Set `Suppressed`, `PayStamina` and `CanStart` like the Attacker's.
- On every machine, when the off hand changes: `blocker.HoldShield(shieldViewPrefab)` (null for none). Without a
  shield the weapon's Block Profile guards; with neither there is no guard.
- The guard comes up over Raise Time once the last attack is done (or within Interrupt Window of its end). While it
  is up, a hit from in front (Guard Angle) between Covers Below and Covers Above of the eyes is blocked: Blocked
  Share of it, at most Max Blocked, for stamina; the push still comes through. Pressing attack opens the Parry
  Window (flat Parry Stamina): a hit in it is stopped, at most Max Parried. Afterwards, landed or missed, the guard
  is down for Parry Recovery, and attacks wait for it too.
- Hits: on the server, `blocker.ShareFor(damageType)` and send it with the hit to the owner, who calls
  `blocker.Resolve(damage, share, point, from)` and applies the BlockResult instead (its Damage, and Knockback as a
  multiplier on the push). The caps mean a big enough hit still gets through.

## Networking

The owner runs its attack locally, so it feels immediate. Hits are physical: each frame of a swing the drawn blade
(the Weapon View's hilt to tip, stretched to the weapon's Reach) is swept from where it was to where it is, in
sub-steps so a fast swing can't skip through anything. A hit lands where the blade meets a collider; a wall ends the
swing there and throws it back. The owner sends each hit on a networked object to the server, which checks it
loosely (reach plus tolerance, each target once a swing, damage capped) and applies it to the target's Hittable (or
knocks a loose networked rigidbody about). A Hittable with `ServerDecides` on is swept by the server instead, on its
own copy of the swing (for player-versus-player). Wind-ups are synced, and swings are sent to everyone, so other
players see the weapon move the same way.

## Hit feedback

Every blow is raised on every machine through `Impacts.Landed` (Target, World, Blocked or Parried, with where, the
damage type and who swung). Put one **Hit Feedback** in a scene that stays loaded, with a **Hit Feedback Profile**
(Create > Cleave > Hit Feedback Profile): sounds at the contact point by damage type, for walls, blocks and parries;
a flash on what was struck; a burst of sparks; and, for the player who swung, a moment of hitstop and a camera kick.
Each part can be turned off. Set `HitFeedback.PlayClip` to play the sounds through your own audio, and use
`HitFeedback.SparkMade` to add components to the spark objects. Your own attacks (a monster's claw) can raise
impacts too with `Impacts.Raise`.
