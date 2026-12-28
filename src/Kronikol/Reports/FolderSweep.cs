using System.IO.Enumeration;

namespace Kronikol.Reports;

/// <summary>
/// The files below a folder, for a command given a folder to look in.
///
/// <para><see cref="Directory.EnumerateFiles(string, string, SearchOption)"/> throws at the first folder it may not list and
/// follows links between folders round and round until a path is too long, and the root of a repository, where the block
/// <c>kronikol init-agents</c> writes sends an agent to look, holds both: a container's data folder that belongs to another
/// user, and workspace packages linked into each other's <c>node_modules</c>. Here every folder of the tree is read by its
/// own path, and then the links in it are followed, each to a folder that has not been read: a report that a linked folder
/// leads to as well is one report, and shards gathered by linking their folders together are all found.</para>
/// </summary>
internal static class FolderSweep
{
    /// <summary>Whether two names that differ only by case are one here, as <see cref="Directory"/> takes them to be.</summary>
    private static readonly bool IgnoreCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    /// <summary>How two paths are compared here: two folders whose names differ in case alone are two folders on Linux.</summary>
    internal static readonly StringComparison PathComparison = IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static readonly EnumerationOptions Everything = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

    /// <param name="Shown">The folder as the caller sees it: from the folder given, as that was spelled.</param>
    /// <param name="Real">Where it is, with every link on the way followed.</param>
    /// <param name="Linked">Whether a link leads to it, or to a folder above it.</param>
    private readonly record struct Folder(string Shown, string Real, bool Linked);

    private readonly record struct Entry(string Name, bool IsFolder, bool IsLink);

    /// <param name="root">The folder given. The paths returned begin with it as it is spelled here.</param>
    /// <param name="pattern">A file name pattern of <c>*</c> and <c>?</c>.</param>
    /// <param name="leftOut">Whether the caller leaves out what is in a folder, by the folder's path: <c>runs/</c>, say. Its
    /// files are returned all the same, for the caller to count; but a link into it from elsewhere is still followed, as what
    /// it leads to has not been taken, and a folder in it that cannot be listed is nobody's loss.</param>
    /// <param name="unlisted">Told of each folder that could not be listed and why, and the walk goes on without it. Left
    /// out, an <see cref="IOException"/> is thrown: for a command that gathers every piece, a folder it cannot see may hold one.</param>
    public static IEnumerable<string> Files(string root, string pattern = "*", Func<string, bool>? leftOut = null, Action<string, Exception>? unlisted = null)
    {
        var paths = new RealPaths();
        var top = paths.Of(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)));
        var folders = new Queue<Folder>([new Folder(root, top, Linked: false)]);
        // Links wait until the folders are done, so one in the tree is met by its own path and not through a link to it.
        var links = new Queue<Folder>();
        var read = new HashSet<string>(StringComparer.FromComparison(PathComparison));
        var readAndLeftOut = new HashSet<string>(StringComparer.FromComparison(PathComparison));

        while (folders.TryDequeue(out var folder) || links.TryDequeue(out folder))
        {
            // Every folder of the tree is read. Only one a link leads to can have been already, and what was left out where
            // it was read has not been taken.
            var isLeftOut = leftOut?.Invoke(folder.Shown) is true;
            var before = read.Contains(folder.Real) || isLeftOut && readAndLeftOut.Contains(folder.Real);
            (isLeftOut ? readAndLeftOut : read).Add(folder.Real);
            if (folder.Linked && before)
                continue;

            List<Entry> entries;
            try
            {
                entries = List(folder.Real, pattern);
            }
            catch (DirectoryNotFoundException)
            {
                continue; // A link to nothing, or a folder gone since its parent was listed: a build can be running.
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (isLeftOut)
                    continue;
                // The folder by the path the caller knows it by: the one it was listed with begins with \\?\ on Windows.
                var said = new IOException(exception.Message.Replace(Exact(folder.Real), folder.Shown, StringComparison.Ordinal), exception);
                if (unlisted is null)
                    throw said;
                unlisted(folder.Shown, said);
                continue;
            }

            foreach (var (name, isFolder, isLink) in entries)
            {
                var shown = Path.Combine(folder.Shown, name);
                var real = Path.Combine(folder.Real, name);
                if (!isFolder)
                    yield return shown;
                else if (!isLink || RealPaths.LinkTarget(real) is not { } target)
                    folders.Enqueue(new Folder(shown, real, folder.Linked));
                else if (paths.Of(target) is var end && !Holds(end, top))
                    links.Enqueue(new Folder(shown, end, Linked: true));
            }
        }
    }

    /// <summary>What is directly in a folder: its folders, and the files the pattern names. In one listing, as a large
    /// repository has tens of thousands of folders to ask.</summary>
    private static List<Entry> List(string folder, string pattern) =>
    [
        .. new FileSystemEnumerable<Entry>(Exact(folder),
            (ref FileSystemEntry entry) => new Entry(entry.FileName.ToString(), entry.IsDirectory, entry.IsDirectory && entry.Attributes.HasFlag(FileAttributes.ReparsePoint)),
            Everything)
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) => entry.IsDirectory || FileSystemName.MatchesSimpleExpression(pattern, entry.FileName, IgnoreCase)
        }
    ];

    /// <summary>
    /// A path Windows takes as it is. It drops a space or a full stop at the end of a name otherwise, so a folder called
    /// <c>shard-2.</c>, as Node, git and WSL can make one, was not there by the path it had just been listed with.
    /// </summary>
    private static string Exact(string path) =>
        !OperatingSystem.IsWindows() || path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal) ? path
        : path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..]
        : @"\\?\" + path;

    /// <summary>Whether <paramref name="folder"/> holds the folder given: a link back up to it leads out of what was asked about.</summary>
    private static bool Holds(string folder, string top) =>
        top.StartsWith(Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar, PathComparison);

    /// <summary>
    /// Where folders are, with every link on the way followed, as <c>realpath</c> gives it, which .NET has no call for. Two
    /// paths to one folder are only told to be one by this, the folder a command is given and those its links lead to alike.
    /// </summary>
    internal sealed class RealPaths
    {
        private readonly Dictionary<string, string> _known = new(StringComparer.Ordinal);

        /// <param name="path">A full path, with no separator at its end.</param>
        public string Of(string path)
        {
            if (_known.TryGetValue(path, out var known))
                return known;

            var real = Path.GetDirectoryName(path) is { } above ? Path.Combine(Of(above), Path.GetFileName(path)) : path;
            return _known[path] = LinkTarget(real) is { } target ? Of(target) : real;
        }

        /// <summary>Where a file is, by the folder it is in: two paths that a link makes of one file are one.</summary>
        /// <param name="path">A full path.</param>
        public string OfFile(string path) => Path.Combine(Of(Path.GetDirectoryName(path)!), Path.GetFileName(path));

        /// <summary>
        /// The folder a link leads to, one step on, as a full path; null for what is no link (a folder kept in the cloud
        /// carries the same attribute) and for a link that leads to no folder, one of a ring of them among those.
        /// </summary>
        public static string? LinkTarget(string path)
        {
            try
            {
                var folder = new DirectoryInfo(Exact(path));
                if (!folder.Attributes.HasFlag(FileAttributes.ReparsePoint) || folder.LinkTarget is not { } leads || Path.GetDirectoryName(path) is not { } above)
                    return null;
                var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(leads, above));
                return Directory.Exists(target) ? target : null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return null;
            }
        }
    }
}
