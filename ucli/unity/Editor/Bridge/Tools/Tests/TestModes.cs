using System;
using Newtonsoft.Json.Linq;
using UnityEditor.TestTools.TestRunner.Api;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `mode` param of the test wire types: EditMode or PlayMode, in any case.</summary>
    internal static class TestModes
    {
        /// <summary>False with an error naming the value for anything else; an absent mode gives <paramref name="fallback"/>.</summary>
        public static bool TryParse(JToken token, TestMode? fallback, out TestMode? mode, out string error)
        {
            error = null;
            mode = fallback;
            var text = token == null || token.Type == JTokenType.Null ? "" : token.ToString().Trim();
            if (text.Length == 0) return true;
            if (string.Equals(text, "EditMode", StringComparison.OrdinalIgnoreCase)) mode = TestMode.EditMode;
            else if (string.Equals(text, "PlayMode", StringComparison.OrdinalIgnoreCase)) mode = TestMode.PlayMode;
            else error = $"Unknown test mode: '{text}'. Use 'EditMode' or 'PlayMode'";
            return error == null;
        }
    }
}
