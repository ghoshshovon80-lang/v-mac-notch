using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VNotch.Interop;

namespace VNotch.Services.Clipboard;

internal sealed record FileShelfArchiveResult(
    string ArchivePath,
    int InputPathCount,
    long UncompressedBytes,
    long ArchiveFileBytes);

internal static class FileShelfArchiveHelper
{
    private const long DefaultMaxArchiveInputBytes = 512L * 1024 * 1024;

    internal static string CreateDefaultArchivePath(string? directoryOverride = null)
    {
        string folder = string.IsNullOrWhiteSpace(directoryOverride)
            ? Path.Combine(Path.GetTempPath(), "V-Notch", "Archives")
            : directoryOverride;
        Directory.CreateDirectory(folder);
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string candidate = Path.Combine(folder, $"VNotch_Shelf_{stamp}.zip");
        int counter = 2;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(folder, $"VNotch_Shelf_{stamp}_{counter}.zip");
            counter++;
        }

        return candidate;
    }

    internal static FileShelfArchiveResult CompressPathsToZip(
        IEnumerable<string> rawPaths,
        string? destinationZipPath = null,
        long maxUncompressedBytes = DefaultMaxArchiveInputBytes)
    {
        ArgumentNullException.ThrowIfNull(rawPaths);

        string[] uniqueValidPaths = rawPaths
            .Where(static p => !string.IsNullOrWhiteSpace(p))
            .Select(static p => p.Trim())
            .Where(static p => File.Exists(p) || Directory.Exists(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (uniqueValidPaths.Length == 0)
        {
            throw new InvalidOperationException("No valid files or folders are staged for archiving.");
        }

        string zipPath = string.IsNullOrWhiteSpace(destinationZipPath)
            ? CreateDefaultArchivePath()
            : destinationZipPath;

        long uncompressedBytes = M08Native.CompressFilesUtf8(uniqueValidPaths, zipPath, maxUncompressedBytes);
        long archiveBytes = File.Exists(zipPath) ? new FileInfo(zipPath).Length : 0;

        return new FileShelfArchiveResult(
            zipPath,
            uniqueValidPaths.Length,
            uncompressedBytes,
            archiveBytes);
    }
}
