using Microsoft.Win32.SafeHandles;

namespace AgTerm.Core.Model;

/// <summary>Why <see cref="BoundedFile"/> refused a file.</summary>
internal enum BoundedFileFailure { Unreadable, TooLarge }

/// <summary>Reads a file a page shows, judged by the handle it opened (upstream BoundedFile, #866): a
/// link is measured at its target, and a directory, device, cloud placeholder or file over the byte cap
/// is refused before a read.</summary>
internal static class BoundedFile
{
    // FILE_ATTRIBUTE_RECALL_ON_OPEN and FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS: a placeholder whose data
    // lives in the cloud, which a read would download
    private const FileAttributes Placeholder = FileAttributes.Offline | (FileAttributes)0x40000 | (FileAttributes)0x400000;

    /// <summary>Whether the file at path could be read under maxBytes, without reading it.</summary>
    public static BoundedFileFailure? Check(string path, long maxBytes)
    {
        try
        {
            using var handle = Open(path);
            if (!IsRegularFile(handle)) return BoundedFileFailure.Unreadable;
            return RandomAccess.GetLength(handle) > maxBytes ? BoundedFileFailure.TooLarge : null;
        }
        catch (Exception e) when (IsFileError(e))
        {
            return BoundedFileFailure.Unreadable;
        }
    }

    /// <summary>The bytes of the file at path, or why it cannot be read.</summary>
    public static byte[]? Read(string path, long maxBytes, out BoundedFileFailure? failure)
    {
        failure = null;
        try
        {
            using var handle = Open(path);
            if (!IsRegularFile(handle))
            {
                failure = BoundedFileFailure.Unreadable;
                return null;
            }
            var length = RandomAccess.GetLength(handle);
            if (length > maxBytes)
            {
                failure = BoundedFileFailure.TooLarge;
                return null;
            }
            var bytes = new byte[length];
            var filled = 0;
            while (filled < bytes.Length)
            {
                var count = RandomAccess.Read(handle, bytes.AsSpan(filled), filled);
                if (count <= 0) break;
                filled += count;
            }
            if (filled == bytes.Length) return bytes;
            failure = BoundedFileFailure.Unreadable;
            return null;
        }
        catch (Exception e) when (IsFileError(e))
        {
            failure = BoundedFileFailure.Unreadable;
            return null;
        }
    }

    private static SafeFileHandle Open(string path) =>
        File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);

    private static bool IsFileError(Exception e) =>
        e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    // a pipe or a character device fails RandomAccess, which takes only seekable files
    private static bool IsRegularFile(SafeFileHandle handle) =>
        (File.GetAttributes(handle) & (FileAttributes.Directory | FileAttributes.Device | Placeholder)) == 0;
}
