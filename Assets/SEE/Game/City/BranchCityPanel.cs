using Cysharp.Threading.Tasks;
using SEE.Extensions;
using SEE.Game.Operator;
using SEE.Utils;
using SEE.VCS;
using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace SEE.Game.City
{
    /// <summary>
    /// The part of <see cref="BranchCity"/> that serves the window in which a player
    /// chooses a branch in Play mode, <see cref="SEE.UI.Window.BranchWindow.BranchWindow"/>.
    /// </summary>
    /// <remarks>
    /// The window reads and sets the same properties as the inspector does, so that
    /// both always agree. Whatever changes what it shows raises
    /// <see cref="BranchPanelChanged"/>.
    ///
    /// The authors of the branches are counted by <see cref="BranchSummaryAnalysis"/>
    /// with the cache of the summaries, so that the number is the one the summary of a
    /// branch states. They are counted in the background and only while a window is
    /// open, and no longer once it is closed, the data are reloaded or reset, trial
    /// merges are turned off, the city is destroyed or Play mode ends.
    ///
    /// Everything here is local to the player.
    /// </remarks>
    public partial class BranchCity
    {
        /// <summary>
        /// Raised on the main thread whenever something the window shows has changed.
        /// </summary>
        internal event Action BranchPanelChanged;

        /// <summary>
        /// The number of authors by active branch; null for a branch whose authors
        /// could not be found out. Empty until all have been counted.
        /// </summary>
        [NonSerialized]
        private Dictionary<string, int?> branchAuthorCounts = new();

        /// <summary>
        /// The report whose branches <see cref="branchAuthorCounts"/> is about; null if none.
        /// </summary>
        [NonSerialized]
        private BranchConflictReport authorCountsReport;

        /// <summary>
        /// Cancels the counting of authors under way; null if there is none.
        /// </summary>
        [NonSerialized]
        private CancellationTokenSource authorCountsCancellation;

        /// <summary>
        /// The share of the trial merges under way that is done, from 0 to 1. Set on
        /// the thread pool.
        /// </summary>
        [NonSerialized]
        private volatile float trialMergeProgress;

        /// <summary>
        /// How long a file is highlighted, in seconds; as long as by the context menu.
        /// </summary>
        private const float highlightDuration = 10;

        /// <summary>
        /// The game node highlighted last by <see cref="HighlightFile"/>; may be null.
        /// </summary>
        [NonSerialized]
        private GameObject highlightedNode;

        /// <summary>
        /// The marker above <see cref="highlightedNode"/>; null once the highlighting
        /// has ended.
        /// </summary>
        [NonSerialized]
        private GameObject highlightMarker;

        /// <summary>
        /// The number of authors by active branch, null for a branch whose authors could
        /// not be found out; a branch missing there is still being worked out.
        /// </summary>
        internal IReadOnlyDictionary<string, int?> BranchAuthorCounts => branchAuthorCounts;

        /// <summary>
        /// The summary of the <see cref="SelectedBranch"/>; null if there is none yet.
        /// </summary>
        internal BranchSummary SelectedBranchSummary
            => branchSummaryCancellation == null && branchSummary?.Branch == selectedBranch ? branchSummary : null;

        /// <summary>
        /// What keeps the player from choosing a branch or from seeing its effect; null
        /// if nothing does.
        /// </summary>
        internal string BranchPanelStatus
            => BranchPanelTexts.Status(LoadedGraph != null, gameObject.IsCodeCityDrawn(), EnableTrialMerge,
                                       trialMergeCancellation != null, trialMergeProgress, TrialMergeReport);

        /// <summary>
        /// Tells the window, if one is open, that something it shows has changed, and
        /// counts the authors for it if they have not been counted yet.
        /// </summary>
        private void RefreshBranchPanel()
        {
            if (BranchPanelChanged != null)
            {
                StartAuthorCounts();
                BranchPanelChanged();
            }
        }

        /// <summary>
        /// Counts the authors of every active branch in the background, unless this has
        /// been done for the current report or is under way.
        /// </summary>
        internal void StartAuthorCounts()
        {
            BranchConflictReport report = TrialMergeReport;
            if (!Application.isPlaying || !EnableTrialMerge || trialMergeCancellation != null
                || report == null || report == authorCountsReport)
            {
                return;
            }
            CancelAuthorCounts();
            branchAuthorCounts = new Dictionary<string, int?>();
            authorCountsReport = report;
            if (report.DefaultBranch == null)
            {
                // Without a branch to compare with, no branch has commits of its own.
                foreach (string branch in report.ActiveBranches)
                {
                    branchAuthorCounts[branch] = null;
                }
                return;
            }
            GitRepository configuration;
            try
            {
                configuration = CopyOf(GetGitBranchesGraphProvider(DataProvider).GitRepository);
            }
            catch (ArgumentException)
            {
                // The trial merges have already told about it.
                return;
            }
            authorCountsCancellation = CancellationTokenSource.CreateLinkedTokenSource
                (destroyCancellationToken, Application.exitCancellationToken);
            CountAuthorsAsync(configuration, report, authorCountsCancellation.Token).Forget();
        }

        /// <summary>
        /// Cancels the counting of authors under way, if any.
        /// </summary>
        internal void CancelAuthorCounts()
        {
            if (authorCountsCancellation != null)
            {
                authorCountsCancellation.Cancel();
                authorCountsCancellation.Dispose();
                authorCountsCancellation = null;
                // They have not been counted and are to be when asked for again.
                authorCountsReport = null;
            }
        }

        /// <summary>
        /// Counts the authors on the thread pool and, back on the main thread, publishes
        /// the numbers, unless cancelled meanwhile.
        /// </summary>
        /// <param name="configuration">A copy of the configuration of the repository.</param>
        /// <param name="report">The report naming the branches and their tips.</param>
        /// <param name="token">Cancels the counting.</param>
        /// <returns>Nothing to wait for.</returns>
        private async UniTaskVoid CountAuthorsAsync(GitRepository configuration, BranchConflictReport report,
                                                    CancellationToken token)
        {
            Dictionary<string, int?> counts;
            try
            {
                counts = await UniTask.RunOnThreadPool(() => AuthorCounts(configuration, report, branchSummaryCache, token),
                                                       cancellationToken: token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            // Whoever cancelled it has cleaned up already.
            if (token.IsCancellationRequested)
            {
                return;
            }
            authorCountsCancellation.Dispose();
            authorCountsCancellation = null;
            branchAuthorCounts = counts;
            RefreshBranchPanel();
        }

        /// <summary>
        /// The number of authors of every active branch of <paramref name="report"/>
        /// save the default branch; null for a branch whose summary fails.
        /// </summary>
        /// <param name="configuration">The configuration of the repository.</param>
        /// <param name="report">The report.</param>
        /// <param name="cache">The cache of the summaries.</param>
        /// <param name="token">Cancels the counting.</param>
        /// <returns>The numbers by branch.</returns>
        private static Dictionary<string, int?> AuthorCounts(GitRepository configuration, BranchConflictReport report,
                                                             BranchSummaryCache cache, CancellationToken token)
        {
            Dictionary<string, int?> result = new();
            string defaultSha = report.Tips[report.DefaultBranch];
            foreach (string branch in report.ActiveBranches)
            {
                if (branch == report.DefaultBranch)
                {
                    continue;
                }
                try
                {
                    result[branch] = BranchSummaryAnalysis.Run(configuration, branch, report.Tips[branch],
                                                               report.DefaultBranch, defaultSha, cache, token)
                                                          .Authors.Count;
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // One branch, for instance without a common history, must not keep
                    // the authors of the others from being shown.
                    Debug.LogWarning($"The authors of {branch} could not be counted: {e.Message}\n");
                    result[branch] = null;
                }
            }
            return result;
        }

        /// <summary>
        /// The IDs of the game nodes of the city; for a file, its path.
        /// </summary>
        /// <returns>The IDs.</returns>
        internal ICollection<string> GameNodeIDs()
        {
            return BranchView.GameNodes(gameObject, out _).Keys;
        }

        /// <summary>
        /// Highlights the building of the file at <paramref name="path"/> for a while, as
        /// the context menu does, for the local player only. Ends the highlighting of
        /// another one started here. Does nothing if the file has no visible building.
        /// </summary>
        /// <param name="path">The path of the file.</param>
        internal void HighlightFile(string path)
        {
            StopHighlight();
            if (!BranchView.GameNodes(gameObject, out _).TryGetValue(path, out GameObject gameNode)
                || !gameNode.activeInHierarchy)
            {
                return;
            }
            Transform parent = gameNode.transform;
            int children = parent.childCount;
            gameNode.NodeOperator().Highlight(highlightDuration);
            highlightedNode = gameNode;
            // The operator does not hand the marker out; it is the child added last.
            if (parent.childCount > children)
            {
                highlightMarker = parent.GetChild(parent.childCount - 1).gameObject;
            }
        }

        /// <summary>
        /// Ends the highlighting started by <see cref="HighlightFile"/>, if it is still
        /// going on, and removes its marker.
        /// </summary>
        /// <remarks>
        /// To be called before a game node is hidden: the operator of a deactivated game
        /// node loses its animations and might never remove the marker, which would be
        /// there again as soon as the game node is shown again.
        /// </remarks>
        private void StopHighlight()
        {
            // The marker is gone if the highlighting ended by itself.
            if (highlightMarker != null)
            {
                highlightMarker.transform.SetParent(null);
                Destroyer.Destroy(highlightMarker);
                if (highlightedNode != null && highlightedNode.activeInHierarchy)
                {
                    NodeOperator nodeOperator = highlightedNode.NodeOperator();
                    nodeOperator.Blink(blinkCount: 0, factor: 0);
                    nodeOperator.GlowOut(factor: 0);
                }
            }
            highlightMarker = null;
            highlightedNode = null;
        }
    }
}
