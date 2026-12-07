namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>How a finished build ended.</summary>
    internal sealed class BuildOutcome
    {
        public bool Succeeded { get; set; }
        public double SizeMb { get; set; }
        public int Errors { get; set; }
        public int Warnings { get; set; }
        public string Error { get; set; }
    }
}
