namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// What `script` commands ask of the asset database besides reading and writing the file: making a folder, importing a
    /// file just written (which starts a compile) and trashing one. A seam so tests can run on files the database never sees.
    /// </summary>
    internal interface IScriptStore
    {
        /// <summary>Makes <paramref name="assetFolder"/> (an Assets/ path) and its missing parents.</summary>
        void EnsureFolder(string assetFolder);

        /// <summary>Tells the asset database about a script written or changed on disk.</summary>
        void Imported(string assetPath);

        /// <summary>Moves the script to the trash; false when that failed.</summary>
        bool Trash(string assetPath);
    }
}
