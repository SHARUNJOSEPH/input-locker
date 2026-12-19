namespace InputLocker.Core.Settings;

/// <summary>
/// Decides whether a chosen file is acceptable as the lock-screen background image.
/// </summary>
public static class WallpaperPolicy
{
    private static readonly string[] AllowedExtensions =
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff",
    };

    /// <summary>
    /// Returns a user-facing reason the path is not a usable image, or null when it is acceptable.
    /// An empty path means "no wallpaper" and is not a rejection.
    /// </summary>
    public static string? DescribeRejection(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        string extension = Path.GetExtension(path);
        if (string.IsNullOrEmpty(extension))
            return "That file has no extension, so it cannot be recognised as an image.";

        foreach (string allowed in AllowedExtensions)
        {
            if (string.Equals(extension, allowed, StringComparison.OrdinalIgnoreCase))
                return null;
        }

        return $"That is not a supported image type ({extension}). Choose a PNG, JPEG, BMP, GIF or TIFF.";
    }
}
