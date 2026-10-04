using PenguinLauncher.Models.Library;

namespace PenguinLauncher.Services.Library;

public interface IInstallationProbe
{
    Task<InstallationStatus> CheckAsync(string path, CancellationToken cancellationToken);
}

public sealed class InstallationProbe : IInstallationProbe
{
    public Task<InstallationStatus> CheckAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            return Task.FromResult(InstallationStatus.Unknown);
        try
        {
            File.GetAttributes(path);
            return Task.FromResult(InstallationStatus.Installed);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            // Missing paths only establish absence after an ancestor is accessible and the root is ready.
            try
            {
                var root = Path.GetPathRoot(path)!;
                if (!new DriveInfo(root).IsReady) return Task.FromResult(InstallationStatus.Unknown);
                var ancestor = Path.GetDirectoryName(Path.GetFullPath(path));
                while (!string.IsNullOrEmpty(ancestor))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        using var entries = Directory.EnumerateFileSystemEntries(ancestor).GetEnumerator();
                        entries.MoveNext();
                        return Task.FromResult(InstallationStatus.NotInstalled);
                    }
                    catch (DirectoryNotFoundException) { ancestor = Path.GetDirectoryName(ancestor); }
                }
            }
            catch (Exception unavailable) when (unavailable is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
            return Task.FromResult(InstallationStatus.Unknown);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Task.FromResult(InstallationStatus.Unknown);
        }
    }
}
