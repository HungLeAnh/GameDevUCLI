using System.Text;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The source a new shader file starts with when none is given: a Built-in pipeline unlit shader with one texture.</summary>
    internal static class ShaderTemplate
    {
        public static string Unlit(string name)
        {
            var text = new StringBuilder();
            text.AppendLine($"Shader \"{name}\"");
            text.AppendLine("{");
            text.AppendLine("    Properties");
            text.AppendLine("    {");
            text.AppendLine("        _MainTex (\"Texture\", 2D) = \"white\" {}");
            text.AppendLine("    }");
            text.AppendLine("    SubShader");
            text.AppendLine("    {");
            text.AppendLine("        Tags { \"RenderType\"=\"Opaque\" }");
            text.AppendLine("        LOD 100");
            text.AppendLine();
            text.AppendLine("        Pass");
            text.AppendLine("        {");
            text.AppendLine("            CGPROGRAM");
            text.AppendLine("            #pragma vertex vert");
            text.AppendLine("            #pragma fragment frag");
            text.AppendLine("            #include \"UnityCG.cginc\"");
            text.AppendLine();
            text.AppendLine("            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };");
            text.AppendLine("            struct v2f { float2 uv : TEXCOORD0; float4 vertex : SV_POSITION; };");
            text.AppendLine();
            text.AppendLine("            sampler2D _MainTex;");
            text.AppendLine("            float4 _MainTex_ST;");
            text.AppendLine();
            text.AppendLine("            v2f vert (appdata v)");
            text.AppendLine("            {");
            text.AppendLine("                v2f o;");
            text.AppendLine("                o.vertex = UnityObjectToClipPos(v.vertex);");
            text.AppendLine("                o.uv = TRANSFORM_TEX(v.uv, _MainTex);");
            text.AppendLine("                return o;");
            text.AppendLine("            }");
            text.AppendLine();
            text.AppendLine("            fixed4 frag (v2f i) : SV_Target");
            text.AppendLine("            {");
            text.AppendLine("                return tex2D(_MainTex, i.uv);");
            text.AppendLine("            }");
            text.AppendLine("            ENDCG");
            text.AppendLine("        }");
            text.AppendLine("    }");
            text.AppendLine("}");
            return text.ToString();
        }
    }
}
