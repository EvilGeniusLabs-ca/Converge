namespace Converge.Sessions
{
    // One entry of a file list copied on the remote desktop: a file or a folder, with
    // the folder it sits in within the copied collection (`\` separated, null at the
    // top level). Size is -1 when the remote did not give one.
    public sealed record RemoteFile(string Name, string? RelativePath, bool IsFolder, long Size, long LastWriteFileTime)
    {
        // The path within the collection, for creating it locally
        public string PathInCollection => RelativePath is null ? Name : RelativePath + "\\" + Name;
    }

    // Files copied on the remote desktop (Decisions.md: Remote clipboard, files from
    // the remote). Nothing is transferred until the files are pasted or saved: the
    // local side reads them through the session, piece by piece, while this list is
    // still the remote's latest copy.
    public sealed class RemoteFileList(IRemoteFiles source, IReadOnlyList<RemoteFile> files, long lockId, int generation)
    {
        public IRemoteFiles Source { get; } = source;

        public IReadOnlyList<RemoteFile> Files { get; } = files;

        public long TotalSize => Files.Where(f => !f.IsFolder && f.Size > 0).Sum(f => f.Size);

        // The remote's lock on this copy (-1 when locking was not agreed) and which of
        // the session's copies this is
        internal long LockId { get; } = lockId;

        internal int Generation { get; } = generation;
    }

    // A session that can read files copied on its remote desktop: RDP
    public interface IRemoteFiles
    {
        // The latest file list copied on the remote, or null
        RemoteFileList? CopiedFiles { get; }

        // Reads up to buffer's length from the file at index, from position; 0 at the
        // end. Throws when the list is no longer the remote's latest copy or the
        // remote cannot give the file.
        Task<int> ReadAsync(RemoteFileList list, int index, long position, Memory<byte> buffer, CancellationToken cancellationToken);
    }
}
