namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The single entry the tool table calls for slice 8a: the `anim.*` and `cam.*` wire types.</summary>
    internal static class AnimationCameraTools
    {
        public static void Register(BridgeToolTable table)
        {
            AnimationTools.Register(table);
            CameraTools.Register(table);
        }
    }
}
