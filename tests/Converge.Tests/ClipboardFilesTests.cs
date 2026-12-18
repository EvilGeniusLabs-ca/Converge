using Converge.Sessions;

namespace Converge.Tests;

// Local files and folders as the file list RDP is given.
public sealed class ClipboardFilesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("converge-clipboard-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string relative, string contents)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
        return path;
    }

    [Fact]
    public void A_folder_comes_before_what_is_in_it_with_paths_inside_the_collection()
    {
        Write(Path.Combine("Photos", "b.jpg"), "bb");
        Write(Path.Combine("Photos", "2026", "a.jpg"), "a");
        var single = Write("notes.txt", "hello");

        var list = ClipboardFiles.Collect([Path.Combine(_root, "Photos"), single]);

        Assert.Equal(
            [("Photos", null, true), ("2026", "Photos", true), ("a.jpg", @"Photos\2026", false), ("b.jpg", "Photos", false), ("notes.txt", null, false)],
            list.Select(f => (f.Name, f.RelativePath, f.IsFolder)));
        Assert.Equal(2, list.Single(f => f.Name == "b.jpg").Size);
        Assert.Equal(0x10u, list[0].Attributes);
        Assert.Equal(0x80u, list[^1].Attributes);
    }

    [Fact]
    public void Paths_that_are_gone_are_left_out()
    {
        var kept = Write("kept.txt", "x");

        var list = ClipboardFiles.Collect([Path.Combine(_root, "gone.txt"), kept]);

        Assert.Equal("kept.txt", Assert.Single(list).Name);
    }

    [Fact]
    public void Clipboard_content_with_files_is_not_empty_and_differs_by_path()
    {
        Assert.False(new ClipboardContent(null, null, ["a"]).IsEmpty);
        Assert.NotEqual(new ClipboardContent(null, null, ["a"]).Key, new ClipboardContent(null, null, ["b"]).Key);
        Assert.True(new ClipboardContent(null, null, []).IsEmpty);
    }
}
