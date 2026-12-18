namespace Converge.Sessions
{
    // One entry of a file list on the clipboard: a file or a folder, with the folder
    // it sits in within the copied collection ("Photos\2026", `\` separated; null at
    // the top level), as RDP's file lists describe them.
    public sealed record ClipboardFile(
        string FullPath,
        string Name,
        string? RelativePath,
        bool IsFolder,
        long Size,
        long LastWriteFileTime)
    {
        // Windows' FILE_ATTRIBUTE_DIRECTORY and FILE_ATTRIBUTE_NORMAL
        public uint Attributes => IsFolder ? 0x10u : 0x80u;
    }

    public static class ClipboardFiles
    {
        // The copied files and folders as a flat list, each folder before what is in
        // it, as Explorer lists them. Anything that cannot be read is left out.
        public static IReadOnlyList<ClipboardFile> Collect(IEnumerable<string> paths)
        {
            var list = new List<ClipboardFile>();
            foreach (var path in paths)
            {
                var full = Path.TrimEndingDirectorySeparator(path);
                if (Directory.Exists(full))
                    AddFolder(list, full, null);
                else if (File.Exists(full))
                    AddFile(list, full, null);
            }
            return list;
        }

        private static void AddFolder(List<ClipboardFile> list, string folder, string? relativePath)
        {
            var name = Path.GetFileName(folder);
            DateTime written;
            try
            {
                written = Directory.GetLastWriteTimeUtc(folder);
            }
            catch (Exception)
            {
                return;
            }
            list.Add(new ClipboardFile(folder, name, relativePath, true, 0, written.ToFileTimeUtc()));

            var inside = relativePath is null ? name : relativePath + "\\" + name;
            IEnumerable<string> folders, files;
            try
            {
                folders = Directory.GetDirectories(folder).Order(StringComparer.OrdinalIgnoreCase).ToList();
                files = Directory.GetFiles(folder).Order(StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch (Exception)
            {
                return;
            }
            foreach (var child in folders)
                AddFolder(list, child, inside);
            foreach (var child in files)
                AddFile(list, child, inside);
        }

        private static void AddFile(List<ClipboardFile> list, string file, string? relativePath)
        {
            try
            {
                var info = new FileInfo(file);
                list.Add(new ClipboardFile(file, info.Name, relativePath, false, info.Length, info.LastWriteTimeUtc.ToFileTimeUtc()));
            }
            catch (Exception)
            {
                // Gone or unreadable since it was copied
            }
        }
    }
}
