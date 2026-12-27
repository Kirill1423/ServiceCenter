namespace ServiceCenter;

internal static class BuildInfo
{
    // Keep the ServiceCenter executable, profile and update identifiers stable across upgrades.
    public const string Product = "SINAI";
    public static string Subtitle(string language) => language=="uk" ? "Центр служіння" : "Центр служения";
    public static string WindowTitle(string language) => $"{Product} — {Subtitle(language)} · {Version}";
    public static string Version {get;}=typeof(BuildInfo).Assembly.GetName().Version!.ToString(3);
}
