using NOVA.Contracts.Windows;

namespace NOVA.Windows;

internal interface IKnownFolderResolver
{
    string? GetFolderPath(WindowsKnownFolder folder);
}

internal sealed class EnvironmentKnownFolderResolver : IKnownFolderResolver
{
    public string? GetFolderPath(WindowsKnownFolder folder)
    {
        Environment.SpecialFolder? specialFolder = folder switch
        {
            WindowsKnownFolder.Desktop => Environment.SpecialFolder.DesktopDirectory,
            WindowsKnownFolder.Documents => Environment.SpecialFolder.MyDocuments,
            WindowsKnownFolder.Pictures => Environment.SpecialFolder.MyPictures,
            WindowsKnownFolder.Music => Environment.SpecialFolder.MyMusic,
            WindowsKnownFolder.Videos => Environment.SpecialFolder.MyVideos,
            _ => null
        };

        if (specialFolder is null)
        {
            return null;
        }

        var path = Environment.GetFolderPath(specialFolder.Value);
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }
}
