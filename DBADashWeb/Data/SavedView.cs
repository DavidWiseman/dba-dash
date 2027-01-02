namespace DBADashWeb.Data;

/// <summary>What a saved view is of, as the Windows app numbers them</summary>
public enum ViewTypes : byte
{
    Metric = 0
}

/// <param name="IsGlobal">It is for everyone, rather than the person's own</param>
/// <param name="Json">What was saved.  Anyone who can save a view could have written it</param>
public sealed record SavedView(string Name, bool IsGlobal, string Json)
{
    /// <summary>The view with this name is the one that is opened first</summary>
    public const string DefaultName = "Default";

    public const int MaxNameLength = 50;

    /// <summary>The user that the views for everyone belong to</summary>
    internal const int GlobalUserID = -1;
}
