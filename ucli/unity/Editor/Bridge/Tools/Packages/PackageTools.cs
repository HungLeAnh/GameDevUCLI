namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `pkg.*` wire types.</summary>
    internal static class PackageTools
    {
        public static void Register(BridgeToolTable table)
        {
            table.RegisterPending("pkg.add-package", PackageOps.Add, "package");
            table.RegisterPending("pkg.remove-package", PackageOps.Remove, "package", "force");
            table.RegisterPending("pkg.status", PackageOps.Status, "job_id");
            table.RegisterPending("pkg.list-packages", PackageOps.List);
            table.RegisterPending("pkg.search-packages", PackageOps.Search, "query");
            table.Register("pkg.get-package-info", PackageOps.Info, "package");
            table.Register("pkg.list-registries", PackageOps.Registries);
            table.Register("pkg.add-registry", PackageOps.AddRegistry, "name", "url", "scopes");
            table.Register("pkg.remove-registry", PackageOps.RemoveRegistry, "name", "url");
            table.RegisterPending("pkg.embed-package", PackageOps.Embed, "package");
            table.Register("pkg.resolve-packages", PackageOps.Resolve);
        }
    }
}
