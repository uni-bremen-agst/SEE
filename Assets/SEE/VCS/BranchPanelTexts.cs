using System;
using System.Collections.Generic;

namespace SEE.VCS
{
    /// <summary>
    /// The texts of the window in which a player chooses a branch of a BranchCity.
    /// </summary>
    public static class BranchPanelTexts
    {
        /// <summary>
        /// Shown if there is no BranchCity to open a window for.
        /// </summary>
        public const string NoCity = "No BranchCity in this scene.";

        /// <summary>
        /// Shown if the data of the city have not been loaded.
        /// </summary>
        public const string NotLoaded = "Load and draw the city first.";

        /// <summary>
        /// Shown if the data of the city have been loaded, but no trial merges were made.
        /// </summary>
        public const string NoReport = "No trial merges yet. Load the data of the city again.";

        /// <summary>
        /// Shown if the branches are known, but the city is not drawn.
        /// </summary>
        public const string NotDrawn = "Draw the city to see what a branch changes.";

        /// <summary>
        /// Shown if trial merges are disabled.
        /// </summary>
        public const string TurnedOff = "Trial merge is turned off for this city.";

        /// <summary>
        /// Shown if the chosen branch conflicts with no other.
        /// </summary>
        public const string NoConflicts = "No conflicts with other active branches.";

        /// <summary>
        /// Shown if no branch is found by the search.
        /// </summary>
        public const string NothingFound = "No branch matches the search.";

        /// <summary>
        /// The entry that shows the whole city again.
        /// </summary>
        public const string WholeCity = SelectedBranchConflicts.NoBranch + " - show the whole city";

        /// <summary>
        /// The label of the button that opens the focus view.
        /// </summary>
        public const string FocusView = "Focus view";

        /// <summary>
        /// The label of the button that closes the focus view.
        /// </summary>
        public const string BackToTheRoom = "Back to the room";

        /// <summary>
        /// Shown all the time in the focus view.
        /// </summary>
        public const string FocusReminder = "Esc: back to the room";

        /// <summary>
        /// Shown if the focus view cannot be opened because there is no mouse and keyboard.
        /// </summary>
        public const string FocusNeedsDesktop = "only with mouse and keyboard";

        /// <summary>
        /// Shown if the focus view cannot be opened because one is open already.
        /// </summary>
        public const string FocusShown = "a city is shown in it already";

        /// <summary>
        /// Shown if the focus view cannot be opened because the city is not drawn.
        /// </summary>
        public const string FocusNeedsCity = "draw the city first";

        /// <summary>
        /// Shown if the focus view cannot be opened because no branch is chosen.
        /// </summary>
        public const string FocusNeedsBranch = "choose a branch first";

        /// <summary>
        /// Shown if the focus view cannot be opened during a transition of the city.
        /// </summary>
        public const string FocusInTransition = "the city is changing";

        /// <summary>
        /// Shown if the focus view cannot be opened because of what the player is doing.
        /// </summary>
        public const string FocusDuringAction = "finish the current action and choose Move in the menu first";

        /// <summary>
        /// The label of the button for the focus view.
        /// </summary>
        /// <param name="isShown">Whether the focus view is open.</param>
        /// <param name="obstacle">Why it cannot be opened; null if it can.</param>
        /// <returns>The label.</returns>
        public static string FocusButton(bool isShown, string obstacle)
        {
            if (isShown)
            {
                return BackToTheRoom;
            }
            return obstacle == null ? FocusView : $"{FocusView} - {obstacle}";
        }

        /// <summary>
        /// What keeps the player from choosing a branch or from seeing its effect.
        /// </summary>
        /// <param name="isLoaded">Whether the data of the city have been loaded.</param>
        /// <param name="isDrawn">Whether the city is drawn.</param>
        /// <param name="isEnabled">Whether trial merges are enabled.</param>
        /// <param name="isRunning">Whether trial merges are under way.</param>
        /// <param name="progress">The share of them done, from 0 to 1.</param>
        /// <param name="report">The latest report; null if there is none.</param>
        /// <returns>The text; null if there is nothing to tell.</returns>
        public static string Status(bool isLoaded, bool isDrawn, bool isEnabled, bool isRunning, float progress,
                                    BranchConflictReport report)
        {
            if (!isEnabled)
            {
                return TurnedOff;
            }
            if (isRunning)
            {
                int percentage = (int)(Math.Min(Math.Max(progress, 0), 1) * 100);
                return $"Trial merges running... {percentage} %";
            }
            if (report == null)
            {
                return isLoaded ? NoReport : NotLoaded;
            }
            if (BranchList.Rows(report).Count == 0)
            {
                return $"No active branch in the last {report.ActiveDays} days.";
            }
            return isDrawn ? null : NotDrawn;
        }

        /// <summary>
        /// The label of the option to show merged branches.
        /// </summary>
        /// <param name="report">The latest report; null if there is none.</param>
        /// <returns>The label, naming how many are left out, if any.</returns>
        public static string ShowMerged(BranchConflictReport report)
        {
            int leftOut = report?.MergedLeftOut.Count ?? 0;
            return "Show merged branches" + (leftOut == 0 ? "" : $" ({leftOut} merged hidden)");
        }

        /// <summary>
        /// The text of a branch of the list. The numbers come first, so that a long
        /// name cut off at the end does not hide them.
        /// </summary>
        /// <param name="row">The branch.</param>
        /// <param name="authorCounts">The number of authors by branch; a branch missing
        /// there is still being worked out, null means that it could not be.</param>
        /// <returns>The text.</returns>
        public static string Row(BranchList.Row row, IReadOnlyDictionary<string, int?> authorCounts)
        {
            return $"{Numbers(row, authorCounts)} - {row.Branch}";
        }

        /// <summary>
        /// The text of a branch of the list in the focus view, in which the window is narrow: the
        /// name comes first, on lines of its own.
        /// </summary>
        /// <param name="row">The branch.</param>
        /// <param name="authorCounts">See <see cref="Row"/>.</param>
        /// <returns>The text.</returns>
        public static string FocusRow(BranchList.Row row, IReadOnlyDictionary<string, int?> authorCounts)
        {
            return $"{ShortBranch(row.Branch)}\n{Numbers(row, authorCounts)}";
        }

        /// <summary>
        /// The name of a branch without the remote repository all branches are from.
        /// </summary>
        /// <param name="branch">The branch.</param>
        /// <returns>The name.</returns>
        public static string ShortBranch(string branch)
        {
            const string remote = "origin/";
            return branch.StartsWith(remote, StringComparison.Ordinal) ? branch.Substring(remote.Length) : branch;
        }

        /// <summary>
        /// The text of an author of the chosen branch in the focus view.
        /// </summary>
        /// <param name="author">The author with their email address, which is left out.</param>
        /// <param name="files">How many files in the city they have changed.</param>
        /// <returns>The text.</returns>
        public static string Author(string author, int files)
        {
            return $"{NameOf(author)}: {Counted(files, "file")}";
        }

        /// <summary>
        /// The numbers of conflicts and authors of a branch.
        /// </summary>
        /// <param name="row">The branch.</param>
        /// <param name="authorCounts">See <see cref="Row"/>.</param>
        /// <returns>The text.</returns>
        private static string Numbers(BranchList.Row row, IReadOnlyDictionary<string, int?> authorCounts)
        {
            string authors;
            if (!authorCounts.TryGetValue(row.Branch, out int? count))
            {
                authors = "... authors";
            }
            else if (count == null)
            {
                authors = "? authors";
            }
            else
            {
                authors = Counted(count.Value, "author");
            }
            return $"{Counted(row.ConflictCount, "conflict")}, {authors}";
        }

        /// <summary>
        /// The summary of the chosen branch, line by line.
        /// </summary>
        /// <param name="summary">The summary.</param>
        /// <param name="withAuthors">Whether the authors are among them.</param>
        /// <returns>The lines.</returns>
        public static IEnumerable<string> SummaryLines(BranchSummary summary, bool withAuthors = true)
        {
            if (summary.IsDefault)
            {
                yield return $"{summary.Branch} is the default branch: the city is shown as usual.";
                yield break;
            }
            if (summary.IsMerged)
            {
                yield return $"Already merged into {summary.DefaultBranch}: brings no changes.";
            }
            else
            {
                yield return $"{Counted(summary.FileCount, "file")} in the city, "
                    + $"+{summary.LinesAdded} -{summary.LinesDeleted} lines";
            }
            yield return $"{Counted(summary.AheadBy, "commit")} ahead, {summary.BehindBy} behind {summary.DefaultBranch}";
            if (withAuthors && summary.Authors.Count > 0)
            {
                List<string> names = new();
                foreach (string author in summary.Authors)
                {
                    names.Add(NameOf(author));
                }
                yield return $"{Counted(summary.Authors.Count, "author")}: {string.Join(", ", names)}";
            }
        }

        /// <summary>
        /// The heading of the conflicting files of the chosen branch.
        /// </summary>
        /// <param name="count">How many there are.</param>
        /// <returns>The heading.</returns>
        public static string ConflictHeading(int count)
        {
            return count == 0 ? NoConflicts : $"Conflicting files ({count})";
        }

        /// <summary>
        /// The text of a conflicting file: with the branch on the other side, or with the
        /// number of branches if there are several, which are then to be listed below.
        /// </summary>
        /// <param name="path">The path of the file.</param>
        /// <param name="branches">The branches on the other side.</param>
        /// <param name="hasBuilding">Whether the city has a building for the file.</param>
        /// <returns>The text.</returns>
        public static string ConflictingFile(string path, IReadOnlyList<string> branches, bool hasBuilding)
        {
            string name = path.Substring(path.LastIndexOf('/') + 1);
            string others = branches.Count == 1 ? branches[0] : $"{branches.Count} branches";
            return name + (hasBuilding ? "" : " (no building)") + " with " + others;
        }

        /// <summary>
        /// Tells why the chosen branch is chosen no longer.
        /// </summary>
        /// <param name="branch">The branch.</param>
        /// <param name="report">The report that does not list it as active.</param>
        /// <returns>The text.</returns>
        public static string Deselected(string branch, BranchConflictReport report)
        {
            string reason = $"has no commit in the last {report.ActiveDays} days or is gone";
            foreach (string merged in report.MergedLeftOut)
            {
                if (merged == branch)
                {
                    reason = $"is merged into {report.DefaultBranch}";
                }
            }
            return $"{branch} {reason}. The whole city is shown again.";
        }

        /// <summary>
        /// The name in <paramref name="author"/>, which is given as name and email
        /// address, the latter in angle brackets; players need not see addresses.
        /// </summary>
        /// <param name="author">The author.</param>
        /// <returns>The name; <paramref name="author"/> itself if it has no such form.</returns>
        private static string NameOf(string author)
        {
            int bracket = author.IndexOf('<');
            return bracket > 0 ? author.Substring(0, bracket).Trim() : author;
        }

        /// <summary>
        /// <paramref name="count"/> with <paramref name="noun"/> in the singular or plural.
        /// </summary>
        /// <param name="count">The number.</param>
        /// <param name="noun">The noun in the singular.</param>
        /// <returns>The text.</returns>
        private static string Counted(int count, string noun)
        {
            return $"{count} {noun}" + (count == 1 ? "" : "s");
        }
    }
}
