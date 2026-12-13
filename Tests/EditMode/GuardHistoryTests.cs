using Hindsight;
using NUnit.Framework;

namespace Cleave.Tests
{
    public class GuardHistoryTests
    {
        // Down until 1.0, up 1.0-2.0, parrying 2.0-2.1, recovering 2.1-2.4, down from 2.4.
        static History<GuardPhase> Timeline()
        {
            var h = new History<GuardPhase>(16);
            h.Record(0.0, GuardPhase.Down);
            h.Record(1.0, GuardPhase.Up);
            h.Record(2.0, GuardPhase.Parrying);
            h.Record(2.1, GuardPhase.Recovering);
            h.Record(2.4, GuardPhase.Down);
            return h;
        }

        [TestCase(0.2, 0.4, GuardPhase.Down, GuardPhase.Down)]       // never up
        [TestCase(0.9, 1.1, GuardPhase.Up, GuardPhase.Up)]           // raised while the hit was on its way
        [TestCase(1.5, 1.95, GuardPhase.Up, GuardPhase.Up)]          // up the whole time
        [TestCase(1.9, 2.05, GuardPhase.Parrying, GuardPhase.Parrying)] // parried before it arrived: a parry
        [TestCase(2.05, 2.3, GuardPhase.Recovering, GuardPhase.Parrying)] // parry was in force when it landed
        [TestCase(2.2, 2.5, GuardPhase.Down, GuardPhase.Down)]       // only recovering/down in the window
        [TestCase(1.8, 2.6, GuardPhase.Down, GuardPhase.Parrying)]   // dropped since, but parried in time
        public void FavourDefender_TakesTheBestGuardInTheWindow(double since, double now, GuardPhase current, GuardPhase expected)
        {
            Assert.AreEqual(expected, BlockMath.FavourDefender(Timeline(), since, now, current));
        }

        [Test]
        public void FavourDefender_NoHistory_UsesCurrent()
        {
            Assert.AreEqual(GuardPhase.Up, BlockMath.FavourDefender(new History<GuardPhase>(4), 0, 1, GuardPhase.Up));
            Assert.AreEqual(GuardPhase.Down, BlockMath.FavourDefender(null, 0, 1, GuardPhase.Down));
        }
    }
}
