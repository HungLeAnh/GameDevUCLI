namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>What an int read does with a JSON number that has a fraction (each area keeps the rule its replies show).</summary>
    internal enum IntFraction
    {
        /// <summary>Only a whole number (`2.0`) reads; `2.5` does not.</summary>
        WholeOnly,

        /// <summary>Drops the fraction toward zero (`2.7` reads 2, `-2.7` reads -2).</summary>
        Truncate,

        /// <summary>Rounds half to even, as Convert.ToInt32 does (`2.5` reads 2, `3.5` reads 4).</summary>
        RoundToEven,
    }
}
