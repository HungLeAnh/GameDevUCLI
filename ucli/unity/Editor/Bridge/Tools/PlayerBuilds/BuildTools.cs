namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `build.*` wire types.</summary>
    internal static class BuildTools
    {
        public static void Register(BridgeToolTable table)
        {
            table.RegisterPending("build.run", BuildOps.Run, "target", "subtarget", "output_path", "scenes", "development", "scripting_backend", "profile", "options");
            table.RegisterPending(BuildOps.StatusType, BuildOps.Status, "job_id");
            table.Register("build.platform", BuildOps.Platform, "target", "subtarget");
            table.Register("build.settings", BuildOps.Settings, "property", "target", "value");
            table.Register("build.scenes", BuildOps.Scenes, "scenes");
            table.Register("build.profiles", BuildOps.Profiles, "profile", "activate");
            table.RegisterPending("build.batch", BuildOps.Batch, "targets", "profiles", "output_dir", "development", "options");
            table.Register("build.cancel", BuildOps.Cancel, "job_id");
        }
    }
}
