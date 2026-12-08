using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The probe positions of a light probe group: a grid of x by y by z probes, `spacing` apart, centred on the group.</summary>
    internal static class ProbeGrid
    {
        public static Vector3[] Positions(int x, int y, int z, float spacing)
        {
            var half = new Vector3((x - 1) * spacing * 0.5f, (y - 1) * spacing * 0.5f, (z - 1) * spacing * 0.5f);
            var positions = new Vector3[Mathf.Max(0, x) * Mathf.Max(0, y) * Mathf.Max(0, z)];
            var n = 0;
            for (var i = 0; i < x; i++)
            {
                for (var j = 0; j < y; j++)
                {
                    for (var k = 0; k < z; k++) positions[n++] = new Vector3(i * spacing - half.x, j * spacing - half.y, k * spacing - half.z);
                }
            }
            return positions;
        }
    }
}
