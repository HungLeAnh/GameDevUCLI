namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// What a `gen image|audio|model|import` asked for, already validated by <see cref="GenStartOps"/>. It never holds a
    /// key (the key travels next to it, into the job's runner only) and is never persisted.
    /// </summary>
    internal sealed class GenRequest
    {
        /// <summary>image | audio | model | import.</summary>
        public string Family;

        public string Provider;

        /// <summary>text | image.</summary>
        public string Mode = "text";

        public string Prompt;

        /// <summary>A hosted reference image (image mode).</summary>
        public string ImageUrl;

        /// <summary>A local reference image, absolute and checked to lie under Assets/ (image mode).</summary>
        public string ImagePath;

        /// <summary>The provider's model id; null means the provider's default.</summary>
        public string Model;

        public bool Transparent;
        public bool AsSprite = true;
        public int Width;
        public int Height;

        /// <summary>Seconds; 0 means the model's default.</summary>
        public float Duration;

        /// <summary>glb | fbx | obj (model family).</summary>
        public string Format = "glb";

        public float TargetSize = 1f;
        public bool Texture = true;

        /// <summary>Accepted for MCP compatibility; no provider reads it.</summary>
        public string Tier;

        /// <summary>The Sketchfab model (import family).</summary>
        public string Uid;

        /// <summary>The file-name source: the name given, else the prompt (or uid).</summary>
        public string Name;

        /// <summary>The project folder the result is written to (resolved and checked under Assets/).</summary>
        public string OutputFolder;

        /// <summary>True when the request sends a reference image (image mode with a URL or a local file).</summary>
        public bool UsesImage => Mode == "image" && (!string.IsNullOrEmpty(ImageUrl) || !string.IsNullOrEmpty(ImagePath));
    }
}
