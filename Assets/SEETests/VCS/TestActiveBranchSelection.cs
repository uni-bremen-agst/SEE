using NUnit.Framework;
using System;
using System.Linq;

namespace SEE.VCS
{
    /// <summary>
    /// Tests for <see cref="ActiveBranchSelection"/>.
    /// </summary>
    internal class TestActiveBranchSelection
    {
        /// <summary>
        /// The earliest date the last commit of an active branch may have.
        /// </summary>
        private static readonly DateTimeOffset oldest = new(2025, 6, 1, 0, 0, 0, TimeSpan.Zero);

        /// <summary>
        /// A branch with the given number of days between <see cref="oldest"/> and its
        /// last commit; its SHA is its name.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="days">The number of days; negative if the commit is older.</param>
        /// <param name="isDefault">Whether it is the default branch.</param>
        /// <returns>The branch.</returns>
        private static ActiveBranchSelection.Branch Branch(string name, int days, bool isDefault = false)
        {
            return new ActiveBranchSelection.Branch(name, name, isDefault, oldest.AddDays(days));
        }

        /// <summary>
        /// Merged branches are left out and named; old ones are left out unnamed, merged
        /// or not; the default branch stays, however old, and does not count as merged.
        /// </summary>
        [Test]
        public void MergedAndOldBranchesAreLeftOut()
        {
            ActiveBranchSelection selection = ActiveBranchSelection.Compute
                (new[] { Branch("master", -5, isDefault: true), Branch("open", 1), Branch("merged", 1),
                         Branch("old", -1), Branch("old-merged", -1), Branch("just", 0) },
                 oldest, includeMerged: false,
                 (sha, other) => other == "master" && (sha.Contains("merged") || sha == "master"));

            Assert.That(selection.Active.Select(branch => branch.Name), Is.EqualTo(new[] { "master", "open", "just" }));
            Assert.That(selection.MergedLeftOut, Is.EqualTo(new[] { "merged" }));
        }

        /// <summary>
        /// If merged branches are to take part, none is asked for its ancestry.
        /// </summary>
        [Test]
        public void MergedBranchesTakePartIfAskedFor()
        {
            ActiveBranchSelection selection = ActiveBranchSelection.Compute
                (new[] { Branch("master", 1, isDefault: true), Branch("merged", 1) }, oldest, includeMerged: true,
                 (_, _) => throw new InvalidOperationException("Must not be asked."));

            Assert.That(selection.Active.Count, Is.EqualTo(2));
            Assert.That(selection.MergedLeftOut, Is.Empty);
        }

        /// <summary>
        /// Without a default branch, no branch counts as merged.
        /// </summary>
        [Test]
        public void WithoutDefaultBranchNothingIsMerged()
        {
            ActiveBranchSelection selection = ActiveBranchSelection.Compute
                (new[] { Branch("a", 1), Branch("b", 1) }, oldest, includeMerged: false, (_, _) => true);

            Assert.That(selection.Active.Count, Is.EqualTo(2));
            Assert.That(selection.MergedLeftOut, Is.Empty);
        }

        /// <summary>
        /// Null arguments are refused.
        /// </summary>
        [Test]
        public void NullArgumentsAreRefused()
        {
            Assert.Throws<ArgumentNullException>
                (() => ActiveBranchSelection.Compute(null, oldest, false, (_, _) => true));
            Assert.Throws<ArgumentNullException>
                (() => ActiveBranchSelection.Compute(Array.Empty<ActiveBranchSelection.Branch>(), oldest, false, null));
        }
    }
}
