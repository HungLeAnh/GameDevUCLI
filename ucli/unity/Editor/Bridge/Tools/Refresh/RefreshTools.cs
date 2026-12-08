namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `refresh` wire type.</summary>
    internal static class RefreshTools
    {
        public const string Refresh = "refresh";

        public static void Register(BridgeToolTable table)
        {
            table.Register(Refresh, RefreshOps.Run, "mode", "scope", "compile");
        }
    }
}
