namespace Artemis.Plugins.Colorful;

/// <summary>Writes generated layout files, one caller at a time.</summary>
internal static class LayoutFile
{
    private static readonly Lock Gate = new();

    /// <summary>Writes the file only when it is missing or its content differs.</summary>
    public static void EnsureContent(string path, string content)
    {
        lock (Gate)
        {
            if (!File.Exists(path) || File.ReadAllText(path) != content)
                File.WriteAllText(path, content);
        }
    }
}
