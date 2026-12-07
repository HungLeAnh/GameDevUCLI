using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>A shader property's type name and a material's current value of it, in the shapes `mat get-material-info` answers.</summary>
    internal static class ShaderPropertyTypes
    {
        /// <summary>
        /// The type's name: Color, Vector, Float, Range, Int, and for a texture `Texture` (Unity 6) or `TexEnv` (the name the
        /// Editor's shader utility gave it before Unity 6, which the output keeps there).
        /// </summary>
        public static string Name(Shader shader, int index)
        {
            var type = shader.GetPropertyType(index);
#if !UNITY_6000_0_OR_NEWER
            if (type == ShaderPropertyType.Texture) return "TexEnv";
#endif
            return type.ToString();
        }

        /// <summary>`{r,g,b,a}` for a color, `{x,y,z,w}` for a vector, the number for a float or range, the texture's name (or "null") for a texture; null for the rest or when the material lacks the property.</summary>
        public static JToken CurrentValue(Material material, Shader shader, int index)
        {
            var name = shader.GetPropertyName(index);
            if (!material.HasProperty(name)) return JValue.CreateNull();
            try
            {
                switch (shader.GetPropertyType(index))
                {
                    case ShaderPropertyType.Color:
                        var c = material.GetColor(name);
                        return new JObject { ["r"] = c.r, ["g"] = c.g, ["b"] = c.b, ["a"] = c.a };
                    case ShaderPropertyType.Vector:
                        var v = material.GetVector(name);
                        return new JObject { ["x"] = v.x, ["y"] = v.y, ["z"] = v.z, ["w"] = v.w };
                    case ShaderPropertyType.Float:
                    case ShaderPropertyType.Range:
                        return new JValue(material.GetFloat(name));
                    case ShaderPropertyType.Texture:
                        var texture = material.GetTexture(name);
                        return new JValue(texture == null ? "null" : texture.name);
                    default:
                        return JValue.CreateNull();
                }
            }
            catch (System.Exception ex)
            {
                return new JValue($"<error: {ex.Message}>");
            }
        }
    }
}
