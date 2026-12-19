using LibGit2Sharp;
using SEE.Graphs.Utils;
using System;
using System.IO;
using System.Text;

namespace SEE.VCS
{
    /// <summary>
    /// A git repository in the temporary directory, with a working tree and an
    /// index, built for a test and deleted afterwards.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="ThrowawayRepository"/>, the commits are made the way
    /// git makes them, from files written to the working tree and staged, so
    /// that a test can check whether the working tree and the index are left
    /// alone.
    /// </remarks>
    internal sealed class WorkingTreeRepository : IDisposable
    {
        /// <summary>
        /// The author and committer of every commit.
        /// </summary>
        private static readonly Signature developer =
            new("Jan Muller", "muller@example.com",
                new DateTimeOffset(2024, 4, 1, 12, 0, 0, TimeSpan.Zero));

        /// <summary>
        /// The repository.
        /// </summary>
        internal Repository Repo { get; }

        /// <summary>
        /// The directory the repository lives in, that is, the root of its working tree.
        /// </summary>
        internal string Location { get; }

        /// <summary>
        /// Creates an empty repository in a fresh directory of the temporary
        /// directory, whose name starts with <paramref name="name"/>.
        /// </summary>
        /// <param name="name">The start of the name of the directory.</param>
        internal WorkingTreeRepository(string name)
        {
            Location = Path.Combine(Path.GetTempPath(), name + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Location);
            try
            {
                Repo = new Repository(Repository.Init(Location));
            }
            catch
            {
                // The caller gets no object to dispose of.
                Dispose();
                throw;
            }
        }

        /// <summary>
        /// Builds this history:
        ///
        /// <code>
        ///        O     branch ourBranch
        ///       /
        ///   B --       the branch HEAD refers to
        ///       \
        ///        T     branch theirBranch
        /// </code>
        ///
        /// It commits what <paramref name="makeBase"/> stages as B, then O and T
        /// on the new branches, and checks out the branch of B again.
        /// </summary>
        /// <param name="makeBase">Stages the content of B.</param>
        /// <param name="ourBranch">The name of the branch of O.</param>
        /// <param name="changeOurs">Stages the changes O makes to B.</param>
        /// <param name="theirBranch">The name of the branch of T.</param>
        /// <param name="changeTheirs">Stages the changes T makes to B.</param>
        internal void BuildHistory(Action makeBase, string ourBranch, Action changeOurs,
                                   string theirBranch, Action changeTheirs)
        {
            makeBase();
            Commit baseCommit = CommitStaged("Base");
            // The name of the first branch depends on the configuration of git.
            string mainBranch = Repo.Head.FriendlyName;

            CommitOnNewBranch(ourBranch, baseCommit, changeOurs);
            CommitOnNewBranch(theirBranch, baseCommit, changeTheirs);
            Commands.Checkout(Repo, mainBranch);
        }

        /// <summary>
        /// Commits what has been staged on the branch checked out.
        /// </summary>
        /// <param name="message">The message of the commit.</param>
        /// <param name="when">When the commit is authored and committed; null for
        /// the fixed instant of every other commit.</param>
        /// <param name="author">Who authors and commits it, whose date is ignored;
        /// null for the developer of every other commit.</param>
        /// <returns>The commit.</returns>
        internal Commit CommitStaged(string message, DateTimeOffset? when = null, Signature author = null)
        {
            Signature who = author ?? developer;
            Signature signature = new(who.Name, who.Email, when ?? developer.When);
            return Repo.Commit(message, signature, signature);
        }

        /// <summary>
        /// Creates the branch <paramref name="name"/> at <paramref name="start"/>,
        /// checks it out and commits what <paramref name="change"/> stages. The
        /// branch stays checked out.
        /// </summary>
        /// <param name="name">The name of the branch.</param>
        /// <param name="start">The commit the branch starts from.</param>
        /// <param name="change">Stages the changes to be committed.</param>
        /// <param name="when">When the commit is authored and committed; null for
        /// the fixed instant of every other commit.</param>
        /// <param name="author">Who authors and commits it; null for the developer
        /// of every other commit.</param>
        /// <returns>The commit made.</returns>
        internal Commit CommitOnNewBranch(string name, Commit start, Action change, DateTimeOffset? when = null,
                                          Signature author = null)
        {
            Commands.Checkout(Repo, Repo.CreateBranch(name, start));
            change();
            return CommitStaged("Change on " + name, when, author);
        }

        /// <summary>
        /// Writes <paramref name="content"/> to the file <paramref name="path"/>
        /// of the working tree and stages it.
        /// </summary>
        /// <param name="path">The path of the file, relative to the root of the
        /// repository and separated by <c>/</c>.</param>
        /// <param name="content">The content of the file.</param>
        internal void Write(string path, string content)
        {
            WriteFile(path, content);
            Commands.Stage(Repo, path);
        }

        /// <summary>
        /// Writes <paramref name="content"/> to the file <paramref name="path"/>
        /// of the working tree without staging it.
        /// </summary>
        /// <param name="path">The path of the file, relative to the root of the
        /// repository and separated by <c>/</c>.</param>
        /// <param name="content">The content of the file.</param>
        internal void WriteFile(string path, string content)
        {
            string fullPath = Path.Combine(Location, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            File.WriteAllText(fullPath, content);
        }

        /// <summary>
        /// A text of <paramref name="count"/> numbered lines.
        /// </summary>
        /// <param name="count">The number of lines.</param>
        /// <returns>The text.</returns>
        internal static string Lines(int count)
        {
            StringBuilder text = new();
            for (int i = 1; i <= count; i++)
            {
                text.Append("line ").Append(i).Append('\n');
            }
            return text.ToString();
        }

        /// <summary>
        /// <paramref name="text"/> with its line <paramref name="lineNumber"/>
        /// replaced by <paramref name="replacement"/>.
        /// </summary>
        /// <param name="text">The text, each line ended by <c>\n</c>.</param>
        /// <param name="lineNumber">The number of the line to replace, counted from 1.</param>
        /// <param name="replacement">The new line, without its end.</param>
        /// <returns>The changed text.</returns>
        internal static string WithLine(string text, int lineNumber, string replacement)
        {
            string[] lines = text.Split('\n');
            lines[lineNumber - 1] = replacement;
            return string.Join("\n", lines);
        }

        /// <summary>
        /// Deletes the repository.
        /// </summary>
        public void Dispose()
        {
            Repo?.Dispose();
            if (Directory.Exists(Location))
            {
                Filenames.DeleteReadOnlyDirectory(Location);
            }
        }
    }
}
