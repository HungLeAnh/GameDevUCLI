using Bench;
using NUnit.Framework;

namespace BenchTests
{
    public class BenchMathTests
    {
        [Test]
        public void Clamp01Sum_ClampsEachValue()
        {
            Assert.AreEqual(1.5f, BenchMath.Clamp01Sum(new[] { -1f, 0.5f, 2f }), 1e-5f);
        }

        [Test]
        public void AverageNonNegative_CountsZeroAndIgnoresNegatives()
        {
            Assert.AreEqual(5f / 3f, BenchMath.AverageNonNegative(new[] { 0, 2, 3, -5 }), 1e-4f);
        }

        [Test]
        public void AverageNonNegative_EmptyIsZero()
        {
            Assert.AreEqual(0f, BenchMath.AverageNonNegative(new int[0]), 1e-6f);
        }

        [Test]
        public void AverageNonNegative_AllNegativeIsZero()
        {
            Assert.AreEqual(0f, BenchMath.AverageNonNegative(new[] { -1, -2 }), 1e-6f);
        }
    }
}
