using System.Text;
using Converge.Sessions;

namespace Converge.Tests;

// Save Copied Files: files copied on the remote, saved into a local folder.
public sealed class RemoteFileSaverTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("converge-save-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // A remote that serves each file's contents from memory, a few bytes per read
    private sealed class FakeRemote : IRemoteFiles
    {
        public Dictionary<int, byte[]> Contents { get; } = [];
        public RemoteFileList? CopiedFiles { get; set; }

        public Task<int> ReadAsync(RemoteFileList list, int index, long position, Memory<byte> buffer, CancellationToken cancellationToken)
        {
            var data = Contents[index];
            var count = (int)Math.Min(Math.Min(buffer.Length, 3), Math.Max(0, data.Length - position));
            data.AsSpan((int)position, count).CopyTo(buffer.Span);
            return Task.FromResult(count);
        }
    }

    private static (FakeRemote, RemoteFileList) Remote(params (RemoteFile File, string? Text)[] entries)
    {
        var remote = new FakeRemote();
        for (var i = 0; i < entries.Length; i++)
        {
            if (entries[i].Text is { } text)
                remote.Contents[i] = Encoding.UTF8.GetBytes(text);
        }
        var list = new RemoteFileList(remote, entries.Select(e => e.File).ToList(), -1, 1);
        remote.CopiedFiles = list;
        return (remote, list);
    }

    private static RemoteFile Folder(string name, string? inside = null) => new(name, inside, true, 0, 0);
    private static RemoteFile File(string name, string? inside, long size) => new(name, inside, false, size, 0);

    [Fact]
    public async Task Folders_and_files_are_recreated_with_their_contents()
    {
        var (_, list) = Remote(
            (Folder("Docs"), null),
            (Folder("2026", "Docs"), null),
            (File("plan.txt", @"Docs\2026", 11), "hello world"),
            (File("notes.txt", null, 5), "notes"));

        var count = await RemoteFileSaver.SaveAsync(list, _root, null, TestContext.Current.CancellationToken);

        Assert.Equal(2, count);
        Assert.Equal("hello world", System.IO.File.ReadAllText(Path.Combine(_root, "Docs", "2026", "plan.txt")));
        Assert.Equal("notes", System.IO.File.ReadAllText(Path.Combine(_root, "notes.txt")));
    }

    [Fact]
    public async Task A_name_already_taken_gets_a_number_and_its_contents_follow()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Docs"));
        System.IO.File.WriteAllText(Path.Combine(_root, "a.txt"), "old");
        var (_, list) = Remote(
            (Folder("Docs"), null),
            (File("in.txt", "Docs", 2), "in"),
            (File("a.txt", null, 3), "new"));

        await RemoteFileSaver.SaveAsync(list, _root, null, TestContext.Current.CancellationToken);

        Assert.Equal("in", System.IO.File.ReadAllText(Path.Combine(_root, "Docs (2)", "in.txt")));
        Assert.Equal("old", System.IO.File.ReadAllText(Path.Combine(_root, "a.txt")));
        Assert.Equal("new", System.IO.File.ReadAllText(Path.Combine(_root, "a (2).txt")));
    }

    [Fact]
    public async Task A_file_of_unknown_size_is_read_to_its_end()
    {
        var (_, list) = Remote((File("x.bin", null, -1), "0123456789"));

        await RemoteFileSaver.SaveAsync(list, _root, null, TestContext.Current.CancellationToken);

        Assert.Equal("0123456789", System.IO.File.ReadAllText(Path.Combine(_root, "x.bin")));
    }

    [Fact]
    public async Task Nothing_is_written_outside_the_chosen_folder()
    {
        var (_, list) = Remote((File("evil.txt", @"..\..", 1), "x"));

        var count = await RemoteFileSaver.SaveAsync(list, _root, null, TestContext.Current.CancellationToken);

        Assert.Equal(0, count);
        Assert.False(System.IO.File.Exists(Path.Combine(_root, "..", "..", "evil.txt")));
    }

    [Fact]
    public async Task Progress_reports_the_bytes_saved()
    {
        var (_, list) = Remote((File("a.txt", null, 5), "abcde"));
        var reports = new List<long>();

        await RemoteFileSaver.SaveAsync(list, _root, new SyncProgress(reports), TestContext.Current.CancellationToken);

        Assert.Equal([3, 5], reports);
    }

    private sealed class SyncProgress(List<long> reports) : IProgress<long>
    {
        public void Report(long value) => reports.Add(value);
    }
}
