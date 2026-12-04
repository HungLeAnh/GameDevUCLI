namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The Editor-state wire types.</summary>
    internal static class EditorTools
    {
        public const string Status = "status";

        public static void Register(BridgeToolTable table)
        {
            table.Register(Status, StatusOps.Status);
        }
    }
}
