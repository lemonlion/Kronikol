namespace Kronikol.Tests.Templates;

/// <summary>
/// Windows deletes no folder another process still holds something in: a git that is on its way out, a virus scanner reading what
/// git wrote. On a busy machine 36 of these facts failed in one run on the clean-up of a work folder (2026-12-28).
/// </summary>
public class BareOriginDeleteTests : IDisposable
{
    private readonly string _tree = Directory.CreateTempSubdirectory("kronikol-delete-tree-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_tree, true); } catch (DirectoryNotFoundException) { }
    }

    private FileStream Hold()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_tree, "objects")).FullName;
        return new FileStream(Path.Combine(folder, "pack"), FileMode.Create, FileAccess.Write, FileShare.None);
    }

    [Fact]
    public async Task A_tree_something_holds_for_a_moment_is_deleted_once_it_lets_go()
    {
        var held = Hold();
        var release = Task.Run(async () =>
        {
            await Task.Delay(600);
            await held.DisposeAsync();
        });

        BareOrigin.DeleteTree(_tree);

        await release;
        Assert.False(Directory.Exists(_tree));
    }

    [Fact]
    public void A_tree_something_never_lets_go_of_fails_no_fact()
    {
        using var held = Hold();

        BareOrigin.DeleteTree(_tree, patience: TimeSpan.FromMilliseconds(300));

        // Linux and macOS delete a file that is open.
        Assert.Equal(OperatingSystem.IsWindows(), Directory.Exists(_tree));
    }

    [Fact]
    public void Read_only_files_are_deleted_as_git_writes_them()
    {
        var file = Path.Combine(_tree, "object");
        File.WriteAllText(file, "x");
        File.SetAttributes(file, FileAttributes.ReadOnly);

        BareOrigin.DeleteTree(_tree);

        Assert.False(Directory.Exists(_tree));
    }
}
