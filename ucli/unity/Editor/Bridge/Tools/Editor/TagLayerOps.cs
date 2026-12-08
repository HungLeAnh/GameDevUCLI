using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>`tag list|add|remove` and `layer list|add|remove`: the project's tags and its user layers (slots 8-31).</summary>
    internal static class TagLayerOps
    {
        private const int FirstUserLayer = 8;
        private const int LayerCount = 32;
        private const string TagManagerPath = "ProjectSettings/TagManager.asset";

        public static UcliToolResult TagList(JObject p) => UcliToolResult.Ok(new JArray(InternalEditorUtility.tags), "Retrieved current tags.");

        public static UcliToolResult TagAdd(JObject p)
        {
            var tag = ParamReader.TextOf(p, "tagName");
            if (string.IsNullOrWhiteSpace(tag)) return UcliToolResult.Fail("Tag name cannot be empty or whitespace.");
            if (InternalEditorUtility.tags.Contains(tag)) return UcliToolResult.Fail($"Tag '{tag}' already exists.");
            try
            {
                InternalEditorUtility.AddTag(tag);
                return UcliToolResult.Ok(null, $"Tag '{tag}' added successfully.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to add tag '{tag}': {ex.Message}");
            }
        }

        public static UcliToolResult TagRemove(JObject p)
        {
            var tag = ParamReader.TextOf(p, "tagName");
            if (string.IsNullOrWhiteSpace(tag)) return UcliToolResult.Fail("Tag name cannot be empty or whitespace.");
            if (tag == "Untagged") return UcliToolResult.Fail("Cannot remove the built-in 'Untagged' tag.");
            if (!InternalEditorUtility.tags.Contains(tag)) return UcliToolResult.Fail($"Tag '{tag}' does not exist.");
            try
            {
                InternalEditorUtility.RemoveTag(tag);
                return UcliToolResult.Ok(null, $"Tag '{tag}' removed successfully.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to remove tag '{tag}': {ex.Message}");
            }
        }

        /// <summary>Slot number (as text) to name, ascending, for the layers that have a name.</summary>
        public static UcliToolResult LayerList(JObject p)
        {
            var layers = new JObject();
            for (var slot = 0; slot < LayerCount; slot++)
            {
                var name = LayerMask.LayerToName(slot);
                if (!string.IsNullOrEmpty(name)) layers[slot.ToString()] = name;
            }
            return UcliToolResult.Ok(layers, "Retrieved current named layers.");
        }

        public static UcliToolResult LayerAdd(JObject p)
        {
            var name = ParamReader.TextOf(p, "layerName");
            if (string.IsNullOrWhiteSpace(name)) return UcliToolResult.Fail("Layer name cannot be empty or whitespace.");
            using (var manager = OpenTagManager(out var layers))
            {
                if (layers == null) return UcliToolResult.Fail("Could not access the 'layers' of TagManager.asset.");
                var names = NamesOf(layers);
                var existing = Array.IndexOf(names, name);
                if (existing >= 0) return UcliToolResult.Fail($"Layer '{name}' already exists at index {existing}.");
                var slot = FirstFreeUserSlot(names);
                if (slot < 0) return UcliToolResult.Fail("No empty User Layer slots available (8-31 are full).");
                layers.GetArrayElementAtIndex(slot).stringValue = name;
                manager.ApplyModifiedProperties();
                return UcliToolResult.Ok(null, $"Layer '{name}' added successfully to slot {slot}.");
            }
        }

        public static UcliToolResult LayerRemove(JObject p)
        {
            var name = ParamReader.TextOf(p, "layerName");
            if (string.IsNullOrWhiteSpace(name)) return UcliToolResult.Fail("Layer name cannot be empty or whitespace.");
            using (var manager = OpenTagManager(out var layers))
            {
                if (layers == null) return UcliToolResult.Fail("Could not access the 'layers' of TagManager.asset.");
                var names = NamesOf(layers);
                var slot = -1;
                for (var i = FirstUserLayer; i < LayerCount; i++)
                {
                    if (names[i] == name) { slot = i; break; }
                }
                if (slot < 0) return UcliToolResult.Fail($"User layer '{name}' not found.");
                layers.GetArrayElementAtIndex(slot).stringValue = string.Empty;
                manager.ApplyModifiedProperties();
                return UcliToolResult.Ok(null, $"Layer '{name}' (slot {slot}) removed successfully.");
            }
        }

        /// <summary>The lowest empty user slot (8-31) in a 32-entry list of layer names; -1 when all are named.</summary>
        public static int FirstFreeUserSlot(string[] names)
        {
            for (var slot = FirstUserLayer; slot < LayerCount; slot++)
            {
                if (string.IsNullOrEmpty(names[slot])) return slot;
            }
            return -1;
        }

        private static SerializedObject OpenTagManager(out SerializedProperty layers)
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath(TagManagerPath);
            var manager = assets != null && assets.Length > 0 ? new SerializedObject(assets[0]) : null;
            layers = manager?.FindProperty("layers");
            return manager;
        }

        private static string[] NamesOf(SerializedProperty layers)
        {
            var names = new string[LayerCount];
            for (var i = 0; i < LayerCount && i < layers.arraySize; i++) names[i] = layers.GetArrayElementAtIndex(i).stringValue;
            return names;
        }
    }
}
