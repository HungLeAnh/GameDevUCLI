namespace Bench
{
    public static class BenchMath
    {
        // Sum of the values, each clamped to [0, 1].
        public static float Clamp01Sum(float[] values)
        {
            float total = 0
            foreach (var v in values) total += Mathf.Clamp(v, 0f, 1f);
            return total;
        }

        // Average of the values that are zero or more. 0 when there are none.
        public static float AverageNonNegative(int[] values)
        {
            int sum = 0, count = 0;
            foreach (var v in values)
            {
                if (v > 0) { sum += v; count++; }
            }
            return sum / count;
        }
    }
}
