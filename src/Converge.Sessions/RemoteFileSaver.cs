namespace Converge.Sessions
{
    // Saves files copied on the remote desktop into a local folder: Save Copied Files
    // on the session menu (Decisions.md: Remote clipboard, files from the remote).
    // Folders are made as they come; a name already taken gets " (2)" and so on, as
    // Explorer names copies; nothing outside the chosen folder is ever written.
    public static class RemoteFileSaver
    {
        // Returns the number of files saved. progress gets the bytes saved so far.
        public static async Task<int> SaveAsync(RemoteFileList list, string folder, IProgress<long>? progress, CancellationToken cancellationToken)
        {
            var root = Path.GetFullPath(folder);
            // Top-level names as they ended up locally, so what sits inside a renamed
            // folder follows it
            var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            long saved = 0;
            var files = 0;
            var buffer = new byte[1 << 20];

            for (var index = 0; index < list.Files.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entry = list.Files[index];
                var target = Target(root, entry, renamed);
                if (target is null)
                    continue;

                if (entry.IsFolder)
                {
                    Directory.CreateDirectory(target);
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
                {
                    long position = 0;
                    while (entry.Size < 0 || position < entry.Size)
                    {
                        var wanted = entry.Size < 0 ? buffer.Length : (int)Math.Min(buffer.Length, entry.Size - position);
                        var read = await list.Source.ReadAsync(list, index, position, buffer.AsMemory(0, wanted), cancellationToken).ConfigureAwait(false);
                        if (read == 0)
                            break;
                        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        position += read;
                        saved += read;
                        progress?.Report(saved);
                    }
                }
                if (entry.LastWriteFileTime > 0)
                    File.SetLastWriteTimeUtc(target, DateTime.FromFileTimeUtc(entry.LastWriteFileTime));
                files++;
            }
            return files;
        }

        // Where an entry goes under root, or null when its path would leave root
        private static string? Target(string root, RemoteFile entry, Dictionary<string, string> renamed)
        {
            var parts = entry.PathInCollection.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || parts.Any(p => p is "." or ".."))
                return null;

            if (parts.Length == 1)
            {
                // A top-level entry: a free name for it
                var free = FreeName(root, parts[0], entry.IsFolder);
                renamed[parts[0]] = free;
                parts[0] = free;
            }
            else if (renamed.TryGetValue(parts[0], out var top))
            {
                parts[0] = top;
            }

            var target = Path.GetFullPath(Path.Combine([root, .. parts]));
            var inside = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            return target.StartsWith(inside, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                ? target
                : null;
        }

        private static string FreeName(string root, string name, bool folder)
        {
            bool Taken(string candidate) => File.Exists(Path.Combine(root, candidate)) || Directory.Exists(Path.Combine(root, candidate));
            if (!Taken(name))
                return name;
            var stem = folder ? name : Path.GetFileNameWithoutExtension(name);
            var extension = folder ? "" : Path.GetExtension(name);
            for (var n = 2; ; n++)
            {
                var candidate = $"{stem} ({n}){extension}";
                if (!Taken(candidate))
                    return candidate;
            }
        }
    }
}
