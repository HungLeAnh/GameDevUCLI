namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `tex.*` wire types.</summary>
    internal static class TextureTools
    {
        public static void Register(BridgeToolTable table)
        {
            table.Register("tex.create", TextureOps.Create, "path", "width", "height", "pattern", "fillColor", "patternSize", "palette", "pixels", "imagePath", "import_settings", "spriteSettings");
            table.Register("tex.create-sprite", TextureOps.CreateSprite, "path", "width", "height", "pattern", "fillColor", "patternSize", "palette", "pixels", "imagePath", "import_settings", "spriteSettings");
            table.Register("tex.modify", TextureOps.Modify, "path", "setPixels", "import_settings", "as_sprite", "spriteSettings");
            table.Register("tex.delete", TextureOps.Delete, "path");
            table.Register("tex.apply-pattern", TextureOps.ApplyPattern, "path", "width", "height", "pattern", "patternSize", "palette", "fillColor", "pixels", "import_settings", "spriteSettings");
            table.Register("tex.apply-gradient", TextureOps.ApplyGradient, "path", "width", "height", "gradientType", "gradientAngle", "palette", "spriteSettings");
            table.Register("tex.apply-noise", TextureOps.ApplyNoise, "path", "width", "height", "noiseScale", "octaves", "palette", "spriteSettings");
            table.Register("tex.set-import-settings", TextureOps.SetImportSettings, "path", "import_settings", "as_sprite", "spriteSettings");
        }
    }
}
