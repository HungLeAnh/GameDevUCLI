using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Patches on a SerializedObject: `{propertyPath, op: set|array_resize, value}`. A path may use `list[3]` for
    /// `list.Array.data[3]`; setting past the end of an array grows it. One result per patch, in the order given:
    /// `{propertyPath, op, ok, resolvedPropertyType, message}`.
    /// </summary>
    internal static class SerializedPatcher
    {
        public const string Set = "set";
        public const string ArrayResize = "array_resize";
        private static readonly Regex Indexer = new Regex(@"(\w+)\[(\d+)\]");
        private static readonly Regex ArrayElement = new Regex(@"^(.+?)\.Array\.data\[(\d+)\]");
        private const string ArraySizeSuffix = ".Array.size";

        /// <summary>Applies the patches and saves the object when any changed. Returns the per-patch results.</summary>
        public static JArray Apply(UnityEngine.Object target, JArray patches)
        {
            var results = new JArray();
            var serialized = new SerializedObject(target);
            serialized.Update();
            var anyChanged = false;
            for (var i = 0; i < patches.Count; i++)
            {
                if (!(patches[i] is JObject patch))
                {
                    results.Add(Result("", "", false, null, $"Patch at index {i} must be an object."));
                    continue;
                }
                var path = PathOf(patch);
                var op = (patch["op"]?.ToString() ?? Set).Trim();
                if (string.IsNullOrWhiteSpace(path))
                {
                    results.Add(Result(path ?? "", op, false, null, "Missing required field: propertyPath"));
                    continue;
                }
                var result = ApplyOne(serialized, Normalize(path), string.IsNullOrWhiteSpace(op) ? Set : op, patch, out var changed);
                anyChanged |= changed;
                results.Add(result);
                if (changed && string.Equals(op, ArrayResize, StringComparison.OrdinalIgnoreCase))
                {
                    serialized.ApplyModifiedProperties();
                    serialized.Update();
                }
            }
            if (anyChanged)
            {
                serialized.ApplyModifiedProperties();
                EditorUtility.SetDirty(target);
                AssetDatabase.SaveAssetIfDirty(target);
            }
            return results;
        }

        /// <summary>Checks the patches against the object without changing anything: `{index, propertyPath, op, ok, message, ...}` each.</summary>
        public static JArray Validate(UnityEngine.Object target, JArray patches)
        {
            var results = new JArray();
            var serialized = new SerializedObject(target);
            serialized.Update();
            for (var i = 0; i < patches.Count; i++)
            {
                if (!(patches[i] is JObject patch))
                {
                    results.Add(Checked(i, "", "", false, $"Patch at index {i} must be an object."));
                    continue;
                }
                var path = PathOf(patch);
                var op = (patch["op"]?.ToString() ?? Set).Trim();
                results.Add(string.IsNullOrWhiteSpace(path) ? Checked(i, path ?? "", op, false, "Missing required field: propertyPath") : ValidateOne(serialized, i, Normalize(path), op, patch));
            }
            return results;
        }

        /// <summary>`list[5]` becomes `list.Array.data[5]`; paths already in Unity's form are left alone.</summary>
        public static string Normalize(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            return Indexer.Replace(path, match =>
            {
                var follows = match.Index >= 7 && path.Substring(match.Index - 7, 7) == ".Array.";
                return match.Groups[1].Value == "data" && follows ? match.Value : $"{match.Groups[1].Value}.Array.data[{match.Groups[2].Value}]";
            });
        }

        private static string PathOf(JObject patch) =>
            patch["propertyPath"]?.ToString() ?? patch["property_path"]?.ToString() ?? patch["path"]?.ToString();

        private static JObject ApplyOne(SerializedObject serialized, string path, string op, JObject patch, out bool changed)
        {
            changed = false;
            try
            {
                return string.Equals(op.Trim(), ArrayResize, StringComparison.OrdinalIgnoreCase)
                    ? Resize(serialized, path, patch, out changed)
                    : SetValue(serialized, path, patch, out changed);
            }
            catch (Exception ex)
            {
                return Result(path, op, false, null, ex.Message);
            }
        }

        private static JObject SetValue(SerializedObject serialized, string path, JObject patch, out bool changed)
        {
            changed = false;
            var grown = GrowToFit(serialized, path, out var growProblem);
            var property = serialized.FindProperty(path);
            if (property == null) return Result(path, Set, false, null, growProblem ?? $"Property not found: {path}");
            changed = grown;
            var type = property.propertyType.ToString();

            if (property.propertyType == SerializedPropertyType.ObjectReference)
            {
                var reference = patch["ref"] ?? patch["value"];
                if (reference == null) return Result(path, Set, false, type, "ObjectReference patch requires a 'ref' or 'value' key.");
                if (!ObjectReferences.TryResolve(reference, out var target, out var problem)) return Result(path, Set, false, type, problem);
                property.objectReferenceValue = target;
                changed = true;
                return Result(path, Set, true, type, target == null ? "Cleared reference." : $"Set reference to '{target.name}'.");
            }
            if (patch["value"] == null) return Result(path, Set, false, type, "Missing required field: value");
            var ok = SerializedValues.TrySet(property, patch["value"], out var message);
            changed |= ok;
            return Result(path, Set, ok, type, message);
        }

        private static JObject Resize(SerializedObject serialized, string path, JObject patch, out bool changed)
        {
            changed = false;
            var value = patch["value"];
            if (value == null || value.Type == JTokenType.Null || !TryInt(value, out var size) || size < 0)
            {
                return Result(path, ArrayResize, false, null, "array_resize requires integer 'value'.");
            }
            var arrayPath = path.EndsWith(ArraySizeSuffix, StringComparison.Ordinal) ? path.Substring(0, path.Length - ArraySizeSuffix.Length) : path;
            var array = serialized.FindProperty(arrayPath);
            if (array == null) return Result(path, ArrayResize, false, null, $"Property not found: {path}");
            if (!array.isArray) return Result(path, ArrayResize, false, array.propertyType.ToString(), $"Property is not an array or array-size field: {path}");
            if (array.arraySize != size)
            {
                array.arraySize = size;
                changed = true;
            }
            return Result(path, ArrayResize, true, "Array", $"Set array size to {size}.");
        }

        private static JObject ValidateOne(SerializedObject serialized, int index, string path, string op, JObject patch)
        {
            if (string.Equals(op, ArrayResize, StringComparison.OrdinalIgnoreCase))
            {
                if (!TryInt(patch["value"], out var size) || size < 0) return Checked(index, path, op, false, "array_resize requires non-negative integer 'value'.");
                var arrayPath = path.EndsWith(ArraySizeSuffix, StringComparison.Ordinal) ? path.Substring(0, path.Length - ArraySizeSuffix.Length) : path;
                var array = serialized.FindProperty(arrayPath);
                if (array == null) return Checked(index, path, op, false, $"Array not found: {arrayPath}");
                if (!array.isArray) return Checked(index, path, op, false, $"Property is not an array: {arrayPath}");
                var resize = Checked(index, path, op, true, $"Will resize to {size}.");
                resize["currentSize"] = array.arraySize;
                return resize;
            }
            var property = serialized.FindProperty(path);
            if (property != null)
            {
                var found = Checked(index, path, op, true, "Property found.");
                found["propertyType"] = property.propertyType.ToString();
                found["isArray"] = property.isArray;
                return found;
            }
            var element = ArrayElement.Match(path);
            var parent = element.Success ? serialized.FindProperty(element.Groups[1].Value) : null;
            if (parent != null && parent.isArray)
            {
                var wanted = int.Parse(element.Groups[2].Value) + 1;
                return Checked(index, path, op, true, parent.arraySize == 0 ? $"Will auto-grow empty array to size {wanted}." : $"Will auto-grow array from {parent.arraySize} to {wanted}.");
            }
            return Checked(index, path, op, false, $"Property not found: {path}");
        }

        /// <summary>Grows the array an element path points into so the element exists. False with <paramref name="problem"/> when the array cannot be found.</summary>
        private static bool GrowToFit(SerializedObject serialized, string path, out string problem)
        {
            problem = null;
            var element = ArrayElement.Match(path);
            if (!element.Success) return false;
            var array = serialized.FindProperty(element.Groups[1].Value);
            if (array == null)
            {
                problem = $"Array property not found: {element.Groups[1].Value}";
                return false;
            }
            if (!array.isArray)
            {
                problem = $"Property is not an array: {element.Groups[1].Value}";
                return false;
            }
            var wanted = int.Parse(element.Groups[2].Value) + 1;
            if (array.arraySize >= wanted) return false;
            array.arraySize = wanted;
            serialized.ApplyModifiedProperties();
            serialized.Update();
            return true;
        }

        private static bool TryInt(JToken token, out int value)
        {
            value = 0;
            if (token == null) return false;
            if (token.Type == JTokenType.Integer)
            {
                value = token.Value<int>();
                return true;
            }
            return int.TryParse(token.ToString(), out value);
        }

        private static JObject Result(string path, string op, bool ok, string type, string message)
        {
            var result = new JObject { ["propertyPath"] = path, ["op"] = op, ["ok"] = ok };
            if (type != null) result["resolvedPropertyType"] = type;
            result["message"] = message;
            return result;
        }

        private static JObject Checked(int index, string path, string op, bool ok, string message) =>
            new JObject { ["index"] = index, ["propertyPath"] = path, ["op"] = op, ["ok"] = ok, ["message"] = message };
    }
}
