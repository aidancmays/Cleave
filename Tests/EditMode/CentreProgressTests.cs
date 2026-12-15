using Cleave;
using NUnit.Framework;
using UnityEngine;

namespace Cleave.Tests
{
    public class CentreProgressTests
    {
        [TestCase(SwingStyle.Slash, false)]
        [TestCase(SwingStyle.Slash, true)]
        [TestCase(SwingStyle.Overhead, false)]
        public void BladePointsStraightAheadAtCentreProgress(SwingStyle style, bool mirrored)
        {
            foreach (float arc in new[] { 90f, 110f, 140f })
            {
                Vector3 direction = SwingMath.Direction(style, SwingMath.CentreProgress(style), arc, mirrored);
                Assert.Less(Vector3.Angle(direction, Vector3.forward), 0.5f, $"{style} arc {arc}");
            }
        }

        [Test]
        public void ThrustCentreIsWhenItCanFirstHit()
        {
            float centre = SwingMath.CentreProgress(SwingStyle.Thrust);
            Assert.IsTrue(SwingMath.CanHit(SwingStyle.Thrust, centre));
            Assert.IsFalse(SwingMath.CanHit(SwingStyle.Thrust, centre - 0.01f));
        }
    }
}
