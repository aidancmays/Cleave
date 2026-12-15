# Changelog

## 0.15.0

Bows (ranged weapons).

- `RangedWeapon` (asset): draw time, Min Draw (letting go under it shoots nothing), damage, speed and knockback from
  Min Draw to full draw, gravity scale, radius, max flight time, damage type, stamina for starting a draw and for holding
  at full draw, aim sway that builds up when held past full draw, hold and drawn poses. `ShotFor(held)`, `DrawFor`,
  `SwayFor`, `Fires`.
- `BowView`: a bow's floating prefab (standing along +Y, shooting along +Z): its Ranged Weapon, the nock (pulled back
  as it draws), the nocked arrow (shown while drawing), optional string line renderers, and the projectile model.
- `Archer` (NetworkBehaviour, next to the Attacker): hold the attack to draw, let go to shoot. The owner runs the draw;
  the server checks each shot (`ServerCanShoot`, origin, speed, rate) and flies it on every other machine. The
  shooter's copy decides its hits (reported and checked against the shot's path, `Ballistics.DistanceToPath`), except
  Hittables with ServerDecides, which the server's copy decides. Hits reach Hittables as MeleeHits (the Attacker as
  attacker, no melee weapon) and are raised through `Impacts` on every machine. `ServerShot`, `ServerHitLanded`,
  `ServerLanded` (where an arrow stopped in the world, stuck or loose), `DrawStarted`, `DrawEnded`, `Fired`,
  `ShotStopped`, `DryFired`; `HasAmmo`, `CanStart`, `PayStamina`, `DamageMultiplier`, `WeaponDamageMultiplier`.
- `Projectile`: one shot in the air on one machine, flown along its exact parabola and swept with sphere casts (Hurtbox
  triggers count); stops where it hits and follows what it stuck in for a while.
- `Ballistics` (tested): `PositionAt`, `VelocityAt`, `Step`, `FlatRange`, `Apex`, `DropAt`, `DistanceToPath`, `Sway`,
  `Swayed`.

## Unreleased

- `Hurtbox`: marks a trigger collider as a hit zone of the Hittable above it, for zones that follow a posed body
  (a monster leaning into a leap or lying on the ground) while its upright collider does the walking. Triggers don't
  block anyone. `Hurtbox.Add(go, padding, layer)` fits a trigger box to a mesh. Swings cast a second time on the
  Attacker's Hurtbox Mask (Ignore Raycast by default) and count triggers there only when they carry a Hurtbox.
- Quick swings hit what is on the crosshair as the blade crosses the middle of the view (Attacker Aim Quick Swings At
  Centre, on by default; within Reach, nothing solid in the way, once a swing), so a swing at what is aimed at no
  longer slips past it. `SwingMath.CentreProgress(style)`.
- The swing hit buffer holds 32 hits (was 16).

- Ripostes: after a parry lands, an attack can start Blocker Riposte Delay (0.05 s) after the parry sound, cutting
  the parry's window and recovery short; the guard drops for the swing. Holding block through it doesn't cancel the
  riposte's wind-up; the guard comes back up once that swing ends. A missed parry still waits for Parry Recovery.
  `Blocker.CanRiposte`.
- The guard can come up as soon as a swing ends, during its recovery, before the next attack could start
  (Blocker Guard During Recovery, on by default). The weapon eases from its recovery pose into the guard.

- A spin no longer starts turning the player on release: the blade first slashes in to the middle of the view with
  the player standing still, so it lands on what is aimed at, and only then does the turn start (over the rest of
  the swing's time, easing out like the swing). The blade is then held in the middle of the view through the turn
  (`SwingMath.SpinHold` 0.5, was 0.4). `SwingMath.SpinTurn(start, progress, sharpness)` (tested).

## 0.14.0

Defender-first guards (needs Hindsight 0.1.0).

- `MeleeHit.ViewTime`: when the hit landed on the swinger's screen, on the shared timeline (Hindsight
  `NetClock.ViewTime`). Every hit carries it: the owner sends it with its report, and the host stamps the hits it
  decides itself.
- `Blocker.Resolve(damage, share, point, from, hitTime)`: judges the guard over the time the hit was on its way. A
  parry at any moment from the hit landing on the attacker's screen until it reaches the defender parries it; a
  guard up at any moment blocks it (capped at Hindsight's rewind cap, 0.2 s). The old overload judges the guard as it
  is now.
- `Blocker.PhaseForHit(hitTime)` and `BlockMath.FavourDefender(history, since, now, current)` (tested). The owner
  keeps a short history of guard phase changes.

## 0.13.0

- `Attacker.WeaponDamageMultiplier` (owner): multiplies swing damage on top of `DamageMultiplier`, for the held weapon's
  own quality (material, blessing), kept apart from stat scaling.
- `Attacker.DamageClaimLimit` (server, default 2): the cap on a reported hit, as a multiple of the weapon's strongest
  swing. Was fixed at 2.
- `Attacker.ServerLanded` (server): a swing struck a Hittable, after the hit was checked (wear the weapon down from
  here).

## 0.12.1

- `Attacker.StretchToReach` (settable from code): off, only the blade as drawn hits, and the crosshair check on
  charged swings reaches as far as the drawn blade does.
- `SwingMath.DrawnReach(bladeEnd)` and `WeaponView.DrawnReach()`: how far a weapon's tip is from the eyes when swung
  straight ahead, to set Reach from the model (tested).

## 0.12.0

- Charged swings hit what is aimed at: as soon as a charged swing can hit, whatever takes damage on the crosshair
  (a sphere cast of Aim Radius along the view out to Reach, nothing solid before it) is hit at full damage, once,
  as well as whatever the blade sweeps through (Aim Charged Swings, on by default; Aim Quick Swings, off).
- Charged swings come off the mark faster (ease-out to the power 3.5 instead of 2), so the blade crosses the middle
  of the view at about a quarter of the swing's time instead of about 40%. `SwingMath.SwingProgress(start, t,
  sharpness)`, `ChargedSharpness`, `TimeToReach`.
- A spin holds its blade trailing the turn (SpinHold 0.4), so it crosses the middle of the view just after the
  release instead of nearly a whole turn later.

## 0.11.0

- One rule for clanks (`Impact.Clanks`): a blow clanks (clank sound, bright sparks, hitstop if Hitstop On World)
  whenever what it met doesn't take damage, meaning anything but a Target with a Hittable: walls, floors, props,
  loose bodies, a raised guard. Only damageable targets get the hit sound, flash and dark burst. Walls still throw
  the swing back; floors still don't.
- Hurt camera kick: the player who was hit has their view kicked too (Hurt Kick, Hurt Kick Per Damage, Hurt Kick
  Range; Guard Kick Degrees when the guard takes it). `Impact.Damage` and `Impact.OnMe`.
- `Attacker.ServerInterrupt(seconds)` throws an attacker off their stroke on every machine (a wind-up is dropped,
  a swing thrown back) and keeps them from attacking for that long: for parries. `Attacker.Interrupted` event.

## 0.10.0

- Physical swings. Hits come from the drawn blade, not casts from the eyes: each frame of a swing the Weapon View's
  blade (hilt to tip, stretched along its own line to the weapon's Reach unless Stretch To Reach is off) is swept
  from where it was to where it is, in sub-steps that turn round the eyes (Max Step Degrees, and no more than one
  Hit Radius of travel), each a sphere cast from hilt to tip. Spins are swept the same way as the body turns.
  Damage rules are unchanged (charge, overcharge, centre falloff, Hit Falloff per extra target, damage types,
  knockback, each target once a swing); knockback follows the blade's motion where it hit.
- Walls: the first solid thing the blade meets ends the swing's hits there and throws it back (Recoil On Walls,
  Recoil Back), seen on every machine. Floors (Floor Normal Y) end the hits without the recoil. A Hittable that
  can't be hit now, and a loose body that may not be pushed, let the blade through instead of stopping it.
- Weapon View: Blade Start and Blade End (0 = measured from the model). `Blade()`, `BladeSpan()`;
  `Attacker.TryGetBlade`.
- Authority: `Hittable.ServerDecides` makes the server sweep its own copy of others' swings for that target (for
  player-versus-player); everything else is decided by the attacker's machine as before. The server's check of an
  owner's report is loose: reach plus Reach Tolerance, each target once a swing, damage capped.
- Impacts: every blow is raised on every machine (`Impacts.Landed`, an `Impact`: Target, World, Blocked or
  Parried, with point, normal, direction, damage type, attacker and target). Swings raise them; Blocker raises
  Blocked/Parried; game code can raise its own (`Impacts.Raise`). New `Attacker.Recoiled` event.
- Hit Feedback Profile (Create > Cleave > Hit Feedback Profile) and HitFeedback (one per machine): sounds at the
  contact point by damage type (nearest listed parent tag), for the world, blocks and parries; a flash on what was
  struck (HitFlash, MaterialPropertyBlock); a spark burst of small mesh pieces (SparkBurst, so print styles can
  follow them; `HitFeedback.SparkMade`); for the player who swung, hitstop (`Attacker.Freeze`) and a camera kick.
  Each part can be turned off. `HitFeedback.PlayClip` routes the sounds through your own audio.
- SwingMath: BladeFrame, StretchToReach, Between, SweepSteps, ClosestOnSegment, SweptTouches, BladeKnock (tested).
- Breaking: SwingRpc and the Blocker's deflect RPC carry more (all machines need the same version). The old cast
  helpers are gone.

## 0.9.1

- A weapon's guard turns where the weapon is held instead of moving across the view (Guard Offset is now added to
  the weapon's hold position, default zero; shields still use it from the eyes).
- Parries follow through toward the side of the screen the hand is on (right for a weapon, left for a shield),
  landed or missed (Parry Sweep, Parry Side), then come back over Parry Recovery. That return is the downtime: the
  guard is up again as soon as it is back if the block is still held, with no second raise.
- A block that can't be paid for is its own phase, Broken (guard down for Parry Recovery).

## 0.9.0

- Blocking and parrying. A Blocker next to the Attacker holds a guard up while `GuardHeld` is set (owner input);
  pressing the attack while it is up parries instead of swinging. The guard is a shield held with
  `Blocker.HoldShield` (a ShieldView prefab) or, without one, the weapon's new Block Profile.
- Block Profile asset: Blocked Share (overridable per damage type, nearest parent tag wins), Max Blocked, stamina
  per damage stopped, knockback kept on blocks; Parry Window, flat Parry Stamina, Max Parried, Parry Recovery (guard
  down after a parry or a broken guard); Raise Time; Guard Angle and the height it covers above and below the eyes
  (low hits need a crouch); guard and rest poses.
- The guard waits for the last attack to finish, or comes up within Interrupt Window of its end (a wind-up is
  dropped); attacking waits for a parry's recovery the same way.
- Hits are resolved on the owner: `Blocker.Resolve(damage, share, point, from)` returns what comes through
  (BlockResult); `Blocker.ShareFor(type)` gives the server the damage type's share to send along. Caps mean a huge
  hit still gets through.
- Attacker: `WeaponAnchor`, `AttackDone`, `GuardBlend` / `GuardPose` (set by the Blocker).

## 0.8.0

- Damage types: Melee Weapon has a Quick Damage Type and a Charged Damage Type (Gameplay Tags, such as Damage.Slash
  or Damage.Blunt), and each MeleeHit carries the one for its attack in `DamageType` (filled on the server). Empty
  by default, so existing weapons and code are unchanged.

## 0.7.0

- Thrusts (wind-up, swing and recovery) keep the idle Hold Twist about the weapon's length plus a new Thrust Twist
  (default -60 degrees), instead of snapping to a fixed roll that could look flipped.

## 0.6.0

- Spins alternate direction like quick slashes (right to left, then left to right).
- Spin Arc now grows exponentially with charge (default 15 to 360 degrees), so a little charge barely turns and a
  full one goes all the way round. Charged Swing Time is now for a half turn (small spins take at least a third).
- Spin hits: the sweep is level (looking down no longer hits the floor), walls only block the angles they are in
  instead of ending the rest of the spin, and the angle the spin starts from is swept too.

## 0.5.0

- No more Max Targets cap. Melee Weapon's Hit Falloff (default 0.6) instead scales each further thing one swing
  hits: the first takes full damage, the second 60%, the third 36%, and so on (on top of the centre falloff).
  Knockback is not reduced. Walls still stop the swing. Assets that set Max Targets pick up the 0.6 default.

## 0.4.0

- Spin swing style: a horizontal sweep that turns the player round with it (Attacker Spin Body, default the root),
  between Spin Arc's two angles (default 180 to 360 degrees) by charge. Its swing time is for the smallest turn;
  bigger turns take longer at the same speed. Spin hits take full damage (they are always straight ahead).
- Thrust Reach Bonus (default 0.4 m) on Melee Weapon.

## 0.3.0

- The weapon's edge (its X axis) now leads every slash and overhead swing and wind-up; while idle it is turned
  Hold Twist (default 90) degrees about its length so the edge faces the player.
- Damage falls off with how far off the centre of the view a target is hit: it halves every Half Damage Angle
  (default 15) degrees, so swings can catch several things but the one aimed at takes most of it. Max Targets
  default raised to 4. Knockback is not reduced.

## 0.2.1

- Winding up and charging now has its own pose that stays in view (cocked to the side for a slash, raised for an
  overhead, pulled in for a thrust) instead of starting the swing's path, which went off screen. Swings are unchanged.

## 0.2.0

- Overcharge: holding on past full charge adds up to Overcharge Damage Bonus (default +20%) more damage, reached
  at Auto Swing Time (default 2.5 s from the press), when the charge swings by itself. 0 turns the auto swing off.
- The weapon shakes from the start of a charge, harder and faster the longer it is held (Attacker Max Shake and
  Max Shake Twist), replacing the tremble at full charge. SwingSpec.Overcharge added.

## 0.1.0

- First version: Attacker (quick and charged melee swings, owner-swept hits checked and applied by the server),
  MeleeWeapon profiles with Slash, Overhead and Thrust swings, WeaponView floating weapons posed procedurally,
  Hittable targets and knockback for loose rigidbodies, TrainingDummy.
