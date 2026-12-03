using UnityEditor;

namespace Ucli.Editor
{
    /// <summary>
    /// Pumps the in-game agent from editor updates, which keep running when Play mode's player loop is frozen
    /// (a game with Run In Background off, in an unfocused Editor). Outside Play mode the pump does nothing.
    /// </summary>
    [InitializeOnLoad]
    public static class UcliAgentEditorPump
    {
        static UcliAgentEditorPump()
        {
            EditorApplication.update += UcliAgent.PumpFromEditor;
        }
    }
}
