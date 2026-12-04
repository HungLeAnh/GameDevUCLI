#if UCLI_MCP_FOR_UNITY
// MCP for Unity is optional: this adapter compiles only while the package is installed (asmdef versionDefines).
using MCPForUnity.Editor.Helpers;
using MCPForUnity.Editor.Tools;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace Ucli.Editor
{
    // The only file that knows MCPForUnity. Each class below is a bridge tool: it names the tool, and its
    // HandleCommand hands the params to the Ops class that does the work and maps the plain UcliToolResult
    // to the bridge's reply. Tool names, params and reply shapes are the wire contract of the ucli client.

    [McpForUnityTool(ToolName, AutoRegister = false)]
    public static class UcliReflectTool
    {
        public const string ToolName = "ucli_reflect";

        public static object HandleCommand(JObject @params) => UcliMcpReply.From(UcliReflectToolOps.Run(@params));
    }

    [McpForUnityTool(ToolName, AutoRegister = false)]
    public static class UcliConsoleTool
    {
        public const string ToolName = "ucli_console";

        public static object HandleCommand(JObject @params) => UcliMcpReply.From(UcliConsoleOps.Run(@params));
    }

    [McpForUnityTool(ToolName, AutoRegister = false)]
    public static class UcliAssetsTool
    {
        public const string ToolName = "ucli_assets";

        public static object HandleCommand(JObject @params) => UcliMcpReply.From(UcliAssetsOps.Run(@params));
    }

    [McpForUnityTool(ToolName, AutoRegister = false)]
    public static class UcliPrefabTool
    {
        public const string ToolName = "ucli_prefab";

        public static object HandleCommand(JObject @params) => UcliMcpReply.From(UcliPrefabOps.Run(@params));
    }

    [McpForUnityTool(ToolName, AutoRegister = false)]
    public static class UcliMissingTool
    {
        public const string ToolName = "ucli_missing";

        public static object HandleCommand(JObject @params) => UcliMcpReply.From(UcliMissingOps.Run(@params));
    }

    /// <summary>Maps a tool's plain result to the bridge's SuccessResponse / ErrorResponse.</summary>
    public static class UcliMcpReply
    {
        public static object From(UcliToolResult result)
        {
            if (!result.IsSuccess) return new ErrorResponse(result.Error);
            return new SuccessResponse(result.Message, result.Data);
        }
    }

    /// <summary>
    /// Switches the ucli bridge tools on: they are not auto-registered with the MCP server, so the Editor
    /// would otherwise refuse them.
    /// </summary>
    [InitializeOnLoad]
    public static class UcliMcpRegistration
    {
        private const string ToolEnabledPrefix = "MCPForUnity.ToolEnabled.";

        public static readonly string[] ToolNames =
        {
            UcliReflectTool.ToolName, UcliConsoleTool.ToolName, UcliAssetsTool.ToolName,
            UcliPrefabTool.ToolName, UcliMissingTool.ToolName,
        };

        static UcliMcpRegistration()
        {
            foreach (var name in ToolNames) EditorPrefs.SetBool(ToolEnabledPrefix + name, true);
        }

        public static bool IsToolEnabled(string toolName) => EditorPrefs.GetBool(ToolEnabledPrefix + toolName, false);
    }
}
#endif
