namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// One place a provider's API key may be stored. Read-only by design: ucli never writes, lists or deletes keys, so
    /// no source offers a way to.
    /// </summary>
    internal interface IKeySource
    {
        /// <summary>The key for a provider id ("fal", "tripo", …); false when this source has none (or cannot be read).</summary>
        bool TryGet(string providerId, out string key);
    }
}
