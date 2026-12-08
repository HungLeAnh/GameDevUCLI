using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Profiler categories by name (any case; `UI` is the Gui category) and the counters each one has.</summary>
    internal static class ProfilerCategories
    {
        private static readonly KeyValuePair<string, ProfilerCategory>[] Known =
        {
            Entry("Render", ProfilerCategory.Render),
            Entry("Scripts", ProfilerCategory.Scripts),
            Entry("Memory", ProfilerCategory.Memory),
            Entry("Physics", ProfilerCategory.Physics),
            Entry("Physics2D", ProfilerCategory.Physics2D),
            Entry("Animation", ProfilerCategory.Animation),
            Entry("Audio", ProfilerCategory.Audio),
            Entry("Lighting", ProfilerCategory.Lighting),
            Entry("Network", ProfilerCategory.Network),
            Entry("Gui", ProfilerCategory.Gui),
            Entry("UI", ProfilerCategory.Gui),
            Entry("Ai", ProfilerCategory.Ai),
            Entry("Video", ProfilerCategory.Video),
            Entry("Loading", ProfilerCategory.Loading),
            Entry("Input", ProfilerCategory.Input),
            Entry("Vr", ProfilerCategory.Vr),
            Entry("Internal", ProfilerCategory.Internal),
            Entry("Particles", ProfilerCategory.Particles),
            Entry("FileIO", ProfilerCategory.FileIO),
            Entry("VirtualTexturing", ProfilerCategory.VirtualTexturing),
        };

        public static bool TryResolve(string name, out ProfilerCategory category, out string error)
        {
            category = default(ProfilerCategory);
            error = null;
            foreach (var entry in Known)
            {
                if (!string.Equals(entry.Key, name?.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                category = entry.Value;
                return true;
            }
            error = $"Unknown category '{name}'. Valid: {string.Join(", ", Known.Select(entry => entry.Key))}";
            return false;
        }

        /// <summary>The counters of a category, sorted by name as the Editor's culture sorts text.</summary>
        public static List<ProfilerRecorderDescription> Counters(ProfilerCategory category)
        {
            var handles = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(handles);
            return handles.Select(ProfilerRecorderHandle.GetDescription)
                .Where(description => string.Equals(description.Category.Name, category.Name, StringComparison.OrdinalIgnoreCase))
                .OrderBy(description => description.Name, StringComparer.CurrentCulture)
                .ToList();
        }

        private static KeyValuePair<string, ProfilerCategory> Entry(string name, ProfilerCategory category) =>
            new KeyValuePair<string, ProfilerCategory>(name, category);
    }
}
