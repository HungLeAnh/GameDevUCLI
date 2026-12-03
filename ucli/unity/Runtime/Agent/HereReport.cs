using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ucli
{
    /// <summary>
    /// The one-line "where am I": `scene=A,B t=123.4s fps=58 ts=1 top=PopupX>PopupY>MainCanvas`, then each
    /// client-sent extra field as `name=value`. Everything is generic; project knowledge arrives only as UcliPath
    /// expressions in `extra` (from the project config).
    /// </summary>
    public static class HereReport
    {
        private const int MaxTopCanvases = 3;
        private const int MaxValueChars = 60;
        private const string FailedValue = "?";

        /// <summary>The reply data of a request that answers with the report: `{here: "line"}`.</summary>
        internal static JObject DataFor(AgentRequest request)
        {
            return new JObject { ["here"] = Build(request.ExtraFields()) };
        }

        public static string Build(IReadOnlyDictionary<string, string> extra)
        {
            var parts = new List<string>
            {
                "scene=" + LoadedSceneNames(),
                "t=" + Time.realtimeSinceStartup.ToString("0.#", CultureInfo.InvariantCulture) + "s",
                "fps=" + Mathf.RoundToInt(UcliAgent.Fps),
                "ts=" + Time.timeScale.ToString("0.##", CultureInfo.InvariantCulture),
            };
            var top = TopCanvases();
            if (top.Length > 0) parts.Add("top=" + top);
            if (extra != null) parts.AddRange(extra.Select(field => field.Key + "=" + Evaluate(field.Value)));
            return string.Join(" ", parts);
        }

        private static string LoadedSceneNames()
        {
            var names = new List<string>();
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded) names.Add(string.IsNullOrEmpty(scene.name) ? "untitled" : scene.name);
            }
            return string.Join(",", names);
        }

        /// <summary>Sorting canvases that show at least one element, topmost first.</summary>
        private static string TopCanvases()
        {
            var scan = UiScanner.Scan(new UiScanOptions { SkipOcclusion = true });
            var canvases = scan.Elements
                .GroupBy(e => e.GroupIndex)
                .Select(group => group.First().CanvasRoot)
                .Take(MaxTopCanvases);
            return string.Join(">", canvases);
        }

        /// <summary>One line, at most 60 characters; any failure to resolve prints `?` (the field is best effort by design).</summary>
        private static string Evaluate(string expr)
        {
            string value;
            try
            {
                value = UcliDump.FormatValue(UcliPath.Resolve(expr));
            }
            catch (Exception)
            {
                return FailedValue;
            }
            return value.Length <= MaxValueChars ? value : value.Substring(0, MaxValueChars - 1) + "…";
        }
    }
}
