using Cysharp.Threading.Tasks;
using SEE.Extensions;
using SEE.UI.Notification;
using SEE.VCS;
using Sirenix.OdinInspector;
using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace SEE.Game.City
{
    /// <summary>
    /// The part of <see cref="BranchCity"/> that shows the city as seen by the
    /// <see cref="SelectedBranch"/>: the files the branch would bring if merged into
    /// the default branch keep their look, all other buildings are grayed by
    /// <see cref="BranchView"/>, and a summary of the branch is shown in the
    /// inspector and on the console; see <see cref="BranchSummaryAnalysis"/>.
    /// </summary>
    /// <remarks>
    /// The summary is worked out in the background whenever the selection or
    /// <see cref="TrialMergeReport"/> changes, from the tips that report holds; the
    /// view is shown anew whenever the city has been drawn, by a redraw or a
    /// transition. A summary under way is cancelled when the selection changes,
    /// when the data are reloaded or reset, when trial merges are turned off, when
    /// the city is destroyed and when Play mode ends. Only in Play mode, as the
    /// trial merges; the view is local to the player.
    /// </remarks>
    public partial class BranchCity
    {
        /// <summary>
        /// The changes of branches kept across summaries.
        /// </summary>
        [NonSerialized]
        private readonly BranchSummaryCache branchSummaryCache = new();

        /// <summary>
        /// Grays and restores the buildings.
        /// </summary>
        [NonSerialized]
        private readonly BranchView branchView = new();

        /// <summary>
        /// Cancels the summary under way; null if there is none.
        /// </summary>
        [NonSerialized]
        private CancellationTokenSource branchSummaryCancellation;

        /// <summary>
        /// Numbers the summaries, so that one that has been superseded can tell it
        /// is no longer the current one.
        /// </summary>
        [NonSerialized]
        private int branchSummaryRun;

        /// <summary>
        /// The latest summary worked out; null if there is none.
        /// </summary>
        [NonSerialized]
        private BranchSummary branchSummary;

        /// <summary>
        /// Backing field for <see cref="BranchSummaryText"/>; null if no branch is
        /// selected.
        /// </summary>
        [NonSerialized]
        private string branchSummaryText;

        /// <summary>
        /// The summary of the <see cref="SelectedBranch"/>, read-only.
        /// </summary>
        /// <remarks>
        /// Internal, so that it shows in the inspector only: the menu of the
        /// settings in Play mode lists every public member of a city.
        /// </remarks>
        [ShowInInspector,
         DisplayAsString(false),
         LabelText("Branch Summary"),
         Tooltip("What the selected branch would bring if merged into the default branch."),
         TabGroup(VCSFoldoutGroup)]
        internal string BranchSummaryText => branchSummaryText ?? "No branch selected.";

        /// <summary>
        /// Starts working out the summary of the <see cref="SelectedBranch"/> in the
        /// background, after cancelling the one under way; shows the city as usual
        /// instead if there is nothing to summarize.
        /// </summary>
        private void StartBranchSummary()
        {
            CancelBranchSummary(clearSummary: false);
            if (!Application.isPlaying)
            {
                return;
            }
            string cityName = gameObject.name;
            BranchConflictReport report = TrialMergeReport;
            if (!EnableTrialMerge || selectedBranch == null || report == null
                || !report.Tips.TryGetValue(selectedBranch, out string tipSha))
            {
                ShowNoBranchSummary(null);
                return;
            }
            string defaultBranch = report.DefaultBranch;
            if (defaultBranch == null || !report.Tips.TryGetValue(defaultBranch, out string defaultSha))
            {
                ShowNoBranchSummary("There is no default branch to compare with: origin/HEAD does not refer "
                                    + "to a branch the city selects. The city is shown as usual.");
                Debug.LogWarning($"Branch view of city \"{cityName}\": {branchSummaryText}\n");
                return;
            }
            GitRepository configuration;
            try
            {
                configuration = CopyOf(GetGitBranchesGraphProvider(DataProvider).GitRepository);
            }
            catch (ArgumentException e)
            {
                ShowNoBranchSummary($"No summary: {e.Message}");
                Debug.LogWarning($"Branch view of city \"{cityName}\" skipped: {e.Message}\n");
                return;
            }

            // The view of another branch must not stay while this one is worked out;
            // that of the same branch may, its tip having merely moved.
            if (branchSummary != null && branchSummary.Branch != selectedBranch)
            {
                branchSummary = null;
                ApplyBranchView();
            }
            branchSummaryText = $"Working out what {selectedBranch} would bring...";
            branchSummaryCancellation = CancellationTokenSource.CreateLinkedTokenSource
                (destroyCancellationToken, Application.exitCancellationToken);
            RunBranchSummaryAsync(configuration, selectedBranch, tipSha, defaultBranch, defaultSha, cityName,
                                  ++branchSummaryRun, branchSummaryCancellation.Token).Forget();
        }

        /// <summary>
        /// Forgets the summary, shows <paramref name="text"/> in its place and the
        /// city as usual.
        /// </summary>
        /// <param name="text">What to show instead of a summary; null if no branch
        /// is selected.</param>
        private void ShowNoBranchSummary(string text)
        {
            branchSummary = null;
            branchSummaryText = text;
            ApplyBranchView();
        }

        /// <summary>
        /// Works out the summary on the thread pool and, back on the main thread,
        /// shows it if it is still the current one.
        /// </summary>
        /// <param name="configuration">A copy of the configuration of the repository.</param>
        /// <param name="branch">The selected branch.</param>
        /// <param name="tipSha">The SHA of its tip.</param>
        /// <param name="defaultBranch">The default branch.</param>
        /// <param name="defaultSha">The SHA of its tip.</param>
        /// <param name="cityName">The name of the city, for the console.</param>
        /// <param name="run">The number of this summary; see <see cref="branchSummaryRun"/>.</param>
        /// <param name="token">Cancels the summary.</param>
        /// <returns>Nothing to wait for.</returns>
        private async UniTaskVoid RunBranchSummaryAsync(GitRepository configuration, string branch, string tipSha,
                                                        string defaultBranch, string defaultSha, string cityName,
                                                        int run, CancellationToken token)
        {
            BranchSummary summary = null;
            try
            {
                summary = await UniTask.RunOnThreadPool
                    (() => BranchSummaryAnalysis.Run(configuration, branch, tipSha, defaultBranch, defaultSha,
                                                     branchSummaryCache, token),
                     cancellationToken: token);
            }
            catch (OperationCanceledException)
            {
                // Superseded or stopped; whoever cancelled it takes care of the rest.
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                ShowNotification.Error("Branch view", $"The summary of {branch} failed: {e.Message}", log: false);
            }

            if (run != branchSummaryRun)
            {
                return;
            }
            branchSummaryCancellation?.Dispose();
            branchSummaryCancellation = null;
            if (token.IsCancellationRequested)
            {
                return;
            }
            if (summary == null)
            {
                ShowNoBranchSummary($"The summary of {branch} failed; see the console. The city is shown as usual.");
                return;
            }
            branchSummary = summary;
            branchSummaryText = summary.Details();
            Debug.Log(summary.Summary(cityName) + "\n");
            ApplyBranchView();
        }

        /// <summary>
        /// Cancels the summary under way, if any.
        /// </summary>
        /// <param name="clearSummary">Whether the summary is to be forgotten, too,
        /// and the city shown as usual, as when the data are reset.</param>
        private void CancelBranchSummary(bool clearSummary)
        {
            // The summary under way, if any, is thereby superseded.
            branchSummaryRun++;
            if (branchSummaryCancellation != null)
            {
                branchSummaryCancellation.Cancel();
                branchSummaryCancellation.Dispose();
                branchSummaryCancellation = null;
                // It will not tell what it would have worked out.
                branchSummaryText = branchSummary?.Details();
            }
            if (clearSummary)
            {
                ShowNoBranchSummary(null);
            }
        }

        /// <summary>
        /// Grays the buildings that are not files of the branch of the latest
        /// summary, after restoring all; only restores them if trial merges are
        /// disabled, the summary is not about the <see cref="SelectedBranch"/> or
        /// about the default branch, or the city is not drawn. Logs how many
        /// buildings were kept and grayed.
        /// </summary>
        /// <remarks>
        /// In Play mode only and on the main thread.
        /// </remarks>
        private void ApplyBranchView()
        {
            if (!Application.isPlaying)
            {
                return;
            }
            BranchSummary summary = branchSummary;
            if (!EnableTrialMerge || summary == null || summary.Branch != selectedBranch || summary.IsDefault
                || !gameObject.IsCodeCityDrawn())
            {
                branchView.Restore();
                return;
            }
            HashSet<string> paths = new(summary.Paths, StringComparer.Ordinal);
            int grayed = branchView.Show(gameObject, paths, out int kept);
            string look = branchView.IsTransparent ? "gray and semi-transparent" : "gray and opaque";
            string merged = summary.IsMerged
                ? $"; {summary.Branch} is already merged into {summary.DefaultBranch}: brings no changes"
                : "";
            Debug.Log($"Branch view of {summary.Branch} in city \"{gameObject.name}\": {kept} buildings of the "
                      + $"branch as they are, {grayed} others {look}{merged}.\n");
        }
    }
}
