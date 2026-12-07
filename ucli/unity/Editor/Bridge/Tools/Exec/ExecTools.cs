namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `exec` wire type.</summary>
    internal static class ExecTools
    {
        public const string Exec = "exec";

        public static void Register(BridgeToolTable table)
        {
            table.Register(Exec, ExecOps.Run, "code", "safety_checks");
        }
    }
}
