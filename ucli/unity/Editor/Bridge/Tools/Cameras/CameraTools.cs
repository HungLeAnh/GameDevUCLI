namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `cam.*` wire types. Commands that need Cinemachine answer that they require it when the package is missing.</summary>
    internal static class CameraTools
    {
        public static void Register(BridgeToolTable table)
        {
            table.Register("cam.create-camera", CameraOps.Create, "name", "preset", "priority", "follow", "lookAt", "fieldOfView", "nearClipPlane", "farClipPlane", "properties");
            table.Register("cam.set-target", CameraOps.SetTarget, "target", "searchMethod", "follow", "look_at", "lookAt", "properties");
            table.Register("cam.set-lens", CameraOps.SetLens, "target", "searchMethod", "fieldOfView", "nearClipPlane", "farClipPlane", "orthographicSize", "dutch", "properties");
            table.Register("cam.set-priority", CameraOps.SetPriority, "target", "searchMethod", "priority", "properties");
            table.Register("cam.list-cameras", CameraListing.List);
            table.Register("cam.screenshot", CameraShots.Screenshot, "fileName", "superSize", "includeImage", "outputFolder");
            table.Register("cam.shot", CameraShots.Screenshot, "fileName", "superSize", "includeImage", "outputFolder");
            table.Register("cam.screenshot-multiview", CameraShots.Multiview, "fileName", "superSize", "includeImage", "maxResolution");

            table.Register("cam.ensure-brain", p => CinemachineBrains.Guarded("ensure_brain", CinemachineBrains.EnsureBrain, p),
                "camera", "defaultBlendStyle", "defaultBlendDuration", "properties");
            table.Register("cam.get-brain-status", p => CinemachineBrains.Guarded("get_brain_status", CinemachineBrains.GetStatus, p));
            table.Register("cam.set-body", p => CinemachineBrains.Guarded("set_body", CinemachineCameras.SetBody, p), "target", "searchMethod", "bodyType", "properties");
            table.Register("cam.set-aim", p => CinemachineBrains.Guarded("set_aim", CinemachineCameras.SetAim, p), "target", "searchMethod", "aimType", "properties");
            table.Register("cam.set-noise", p => CinemachineBrains.Guarded("set_noise", CinemachineCameras.SetNoise, p), "target", "searchMethod", "properties");
            table.Register("cam.add-extension", p => CinemachineBrains.Guarded("add_extension", CinemachineCameras.AddExtension, p), "target", "searchMethod", "extensionType", "properties");
            table.Register("cam.remove-extension", p => CinemachineBrains.Guarded("remove_extension", CinemachineCameras.RemoveExtension, p), "target", "searchMethod", "extensionType", "properties");
            table.Register("cam.set-blend", p => CinemachineBrains.Guarded("set_blend", CinemachineBrains.SetBlend, p), "duration", "style", "properties");
            table.Register("cam.force-camera", p => CinemachineBrains.Guarded("force_camera", CinemachineBrains.ForceCamera, p), "target", "searchMethod");
            table.Register("cam.release-override", p => CinemachineBrains.Guarded("release_override", CinemachineBrains.ReleaseOverride, p));
        }
    }
}
