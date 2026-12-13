using NUnit.Framework;
using UnityEngine;

namespace Cleave.Tests
{
    public class BallisticsTests
    {
        static readonly Vector3 G = new Vector3(0f, -9.81f, 0f);

        [Test]
        public void PositionFollowsTheParabola()
        {
            Vector3 p = Ballistics.PositionAt(Vector3.zero, new Vector3(10f, 10f, 0f), G, 1f);
            Assert.AreEqual(10f, p.x, 1e-4f);
            Assert.AreEqual(10f - 4.905f, p.y, 1e-4f);
        }

        [Test]
        public void SteppingInPiecesLandsWhereOneStepDoes()
        {
            Vector3 v0 = new Vector3(3f, 20f, 30f);
            Vector3 p = Vector3.one, v = v0;
            for (int i = 0; i < 100; i++) Ballistics.Step(ref p, ref v, G, 0.017f);
            Vector3 exact = Ballistics.PositionAt(Vector3.one, v0, G, 1.7f);
            Assert.Less(Vector3.Distance(p, exact), 1e-3f);
            Assert.Less(Vector3.Distance(v, Ballistics.VelocityAt(v0, G, 1.7f)), 1e-3f);
        }

        [Test]
        public void FlatRangeIsFurthestAt45Degrees()
        {
            float at45 = Ballistics.FlatRange(30f, 45f, 9.81f);
            Assert.AreEqual(30f * 30f / 9.81f, at45, 1e-3f);
            Assert.Less(Ballistics.FlatRange(30f, 30f, 9.81f), at45);
            Assert.Less(Ballistics.FlatRange(30f, 60f, 9.81f), at45);
            Assert.AreEqual(Ballistics.FlatRange(30f, 30f, 9.81f), Ballistics.FlatRange(30f, 60f, 9.81f), 1e-3f);
        }

        [Test]
        public void FlatRangeMatchesWhereTheShotComesDown()
        {
            float speed = 25f, angle = 20f;
            Vector3 v = Quaternion.Euler(-angle, 0f, 0f) * Vector3.forward * speed;
            float flight = 2f * v.y / 9.81f;
            Vector3 down = Ballistics.PositionAt(Vector3.zero, v, G, flight);
            Assert.AreEqual(0f, down.y, 1e-3f);
            Assert.AreEqual(Ballistics.FlatRange(speed, angle, 9.81f), down.z, 1e-2f);
        }

        [Test]
        public void ApexAndDrop()
        {
            Assert.AreEqual(20f * 20f / (2f * 9.81f), Ballistics.Apex(20f, 90f, 9.81f), 1e-3f);
            Assert.AreEqual(0f, Ballistics.Apex(20f, -10f, 9.81f));
            // 40 m/s over 20 m is half a second: 0.5 * g * 0.25.
            Assert.AreEqual(0.5f * 9.81f * 0.25f, Ballistics.DropAt(20f, 40f, 9.81f), 1e-4f);
        }

        [Test]
        public void DistanceToPathFindsPointsOnAndOffIt()
        {
            Vector3 v = new Vector3(0f, 5f, 30f);
            Vector3 on = Ballistics.PositionAt(Vector3.zero, v, G, 0.8f);
            Assert.Less(Ballistics.DistanceToPath(Vector3.zero, v, G, on, 6f, out float t), 0.05f);
            Assert.AreEqual(0.8f, t, 0.05f);
            Vector3 off = on + Vector3.right * 3f;
            Assert.AreEqual(3f, Ballistics.DistanceToPath(Vector3.zero, v, G, off, 6f, out _), 0.05f);
            // Past the end of the flight it is measured to the end.
            Assert.Greater(Ballistics.DistanceToPath(Vector3.zero, v, G, on, 0.2f, out _), 10f);
        }

        [Test]
        public void SwayStaysWithinItsLimitAndIsNoneAtZero()
        {
            Assert.AreEqual(Vector2.zero, Ballistics.Sway(3f, 0f, 2f, 1.5f, 7));
            for (int i = 0; i < 200; i++)
            {
                Vector2 s = Ballistics.Sway(i * 0.13f, 1f, 2f, 1.5f, 7);
                Assert.LessOrEqual(Mathf.Abs(s.x), 2f + 1e-4f);
                Assert.LessOrEqual(Mathf.Abs(s.y), 2f + 1e-4f);
            }
            Assert.AreEqual(Ballistics.Sway(1.1f, 0.5f, 2f, 1.5f, 7), Ballistics.Sway(1.1f, 0.5f, 2f, 1.5f, 7));
        }

        [Test]
        public void SwayedTurnsByTheGivenDegrees()
        {
            Vector3 turned = Ballistics.Swayed(Vector3.forward, Vector3.up, new Vector2(0f, 10f));
            Assert.AreEqual(10f, Vector3.Angle(Vector3.forward, turned), 1e-3f);
            Assert.Greater(turned.x, 0f); // y sways right
            Vector3 up = Ballistics.Swayed(Vector3.forward, Vector3.up, new Vector2(5f, 0f));
            Assert.Greater(up.y, 0f); // x sways up
        }
    }

    public class RangedWeaponTests
    {
        RangedWeapon bow;

        [SetUp]
        public void Make()
        {
            bow = ScriptableObject.CreateInstance<RangedWeapon>();
            bow.Setup(3f, 10f, 16f, 42f, null);
        }

        [TearDown]
        public void Clean() => Object.DestroyImmediate(bow);

        [Test]
        public void ShortTapsDontShoot()
        {
            Assert.IsFalse(bow.Fires(bow.DrawTime * bow.MinDraw * 0.5f));
            Assert.IsTrue(bow.Fires(bow.DrawTime * bow.MinDraw));
            Assert.IsTrue(bow.Fires(bow.DrawTime * 3f));
        }

        [Test]
        public void ShotsGrowWithTheDraw()
        {
            ShotSpec weak = bow.ShotFor(bow.DrawTime * bow.MinDraw);
            ShotSpec full = bow.ShotFor(bow.DrawTime);
            ShotSpec held = bow.ShotFor(bow.DrawTime * 4f);
            Assert.AreEqual(3f, weak.Damage, 1e-4f);
            Assert.AreEqual(16f, weak.Speed, 1e-4f);
            Assert.AreEqual(10f, full.Damage, 1e-4f);
            Assert.AreEqual(42f, full.Speed, 1e-4f);
            Assert.AreEqual(1f, full.Draw, 1e-4f);
            // Holding past full draw adds nothing but sway.
            Assert.AreEqual(full.Damage, held.Damage, 1e-4f);
        }

        [Test]
        public void SwayStartsAtFullDraw()
        {
            Assert.AreEqual(0f, bow.SwayFor(bow.DrawTime * 0.5f));
            Assert.AreEqual(0f, bow.SwayFor(bow.DrawTime));
            Assert.Greater(bow.SwayFor(bow.DrawTime + 1f), 0f);
            Assert.AreEqual(1f, bow.SwayFor(bow.DrawTime + 100f), 1e-4f);
        }
    }
}
