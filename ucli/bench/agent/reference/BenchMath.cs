using UnityEngine;

namespace Bench
{
    public static class BenchMath
    {
        public static float Clamp01Sum(float[] values)
        {
            float total = 0;
            foreach (var v in values) total += Mathf.Clamp(v, 0f, 1f);
            return total;
        }

        public static float AverageNonNegative(int[] values)
        {
            int sum = 0, count = 0;
            foreach (var v in values)
            {
                if (v >= 0) { sum += v; count++; }
            }
            return count == 0 ? 0f : (float)sum / count;
        }
    }
}
