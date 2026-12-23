using Cysharp.Threading.Tasks;
using SEE.Extensions;
using SEE.GraphProviders;
using SEE.Graphs.Config;
using SEE.UI;
using SEE.UI.Notification;
using SEE.UI.RuntimeConfigMenu;
using SEE.Utils;
using SEE.Utils.Paths;
using SEE.VCS;
using Sirenix.OdinInspector;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;

namespace SEE.Game.City
{
    /// <summary>
    /// The part of <see cref="BranchCity"/> that works out, in the background,
    /// which pairs of active branches would conflict if merged, within the files
    /// the city shows; see <see cref="BranchConflictAnalysis"/>.
    /// </summary>
    /// <remarks>
    /// The analysis starts whenever the data of the city have been loaded, which
    /// includes the reloads after the <see cref="GitPoller"/> has noticed a change,
    /// and only in Play mode: a reload of the assemblies while it runs in the
    /// background could bring the editor down. It is cancelled when the data are
    /// reloaded or reset, when <see cref="EnableTrialMerge"/> is turned off, when
    /// the city is destroyed and when Play mode ends.
    ///
    /// Outcomes are kept in memory across analyses, so that only the pairs one of
    /// whose tips has moved are merged anew.
    ///
    /// The files the <see cref="SelectedBranch"/> would conflict in are marked in
    /// the city by <see cref="MergeConflictMarkers"/>, anew whenever the selection
    /// or <see cref="TrialMergeReport"/> changes and whenever the city has been
    /// drawn, by a redraw or a transition. The markers are local to the player.
    /// The city as seen by that branch is the business of another part of this
    /// class, in BranchCityBranchView.cs, and what the window for choosing a branch
    /// in Play mode needs that of BranchCityPanel.cs.
    /// </remarks>
    public partial class BranchCity
    {
        /// <summary>
        /// Backing field for <see cref="EnableTrialMerge"/>.
        /// </summary>
        [SerializeField]
        private bool enableTrialMerge = true;

        /// <summary>
        /// Whether the trial merges of the active branches are to be worked out
        /// whenever the data have been loaded. Turning it off cancels an analysis
        /// under way; turning it on takes effect at the next load.
        /// </summary>
        [ShowInInspector,
         Tooltip("Whether to find out, in the background, which pairs of active branches would conflict "
                 + "if merged. Takes effect when the data are next loaded."),
         TabGroup(VCSFoldoutGroup),
         RuntimeTab(VCSFoldoutGroup)]
        public bool EnableTrialMerge
        {
            get => enableTrialMerge;
            set
            {
                enableTrialMerge = value;
                if (!value)
                {
                    CancelTrialMerge(clearReport: false);
                }
                // The markers and the branch view go when it is turned off and
                // come back when it is turned on again.
                RefreshMergeConflictMarkers();
                ApplyBranchView();
                RefreshBranchPanel();
            }
        }

        /// <summary>
        /// Backing field for <see cref="ShowMergedBranches"/>.
        /// </summary>
        [SerializeField]
        private bool showMergedBranches = false;

        /// <summary>
        /// Whether active branches merged into the default branch already take part in
        /// the trial merges and can be selected. If there are trial merges, changing
        /// it works them out anew in the background, without loading the data again.
        /// </summary>
        /// <remarks>
        /// See <see cref="ActiveBranchSelection"/> for what counts as merged: a branch
        /// merged by a squash or a rebase is not detected, and a new branch without a
        /// commit of its own counts as merged.
        ///
        /// Internal rather than public, so that the menu of the settings in Play mode,
        /// which lists every public member of a city and sends every change to the
        /// other players, leaves it out.
        /// </remarks>
        [ShowInInspector,
         Tooltip("Whether branches merged into the default branch already are listed and take part in the "
                 + "trial merges, too. A squash or a rebase is not detected."),
         EnableIf(nameof(EnableTrialMerge)),
         TabGroup(VCSFoldoutGroup)]
        internal bool ShowMergedBranches
        {
            get => showMergedBranches;
            set
            {
                if (value != showMergedBranches)
                {
                    showMergedBranches = value;
                    if (trialMergeReport != null || trialMergeCancellation != null)
                    {
                        StartTrialMerge();
                    }
                    RefreshBranchPanel();
                }
            }
        }

        /// <summary>
        /// Backing field for <see cref="ActiveBranchDays"/>.
        /// </summary>
        [SerializeField]
        private int activeBranchDays = 30;

        /// <summary>
        /// How many days old the last commit of a branch may at most be for the
        /// branch to take part in the trial merges. The branch origin/HEAD refers
        /// to always takes part. Takes effect at the next load.
        /// </summary>
        [ShowInInspector,
         Tooltip("Only branches whose last commit is at most this many days old take part in the trial merges; "
                 + "the default branch of origin always does. Takes effect when the data are next loaded."),
         EnableIf(nameof(EnableTrialMerge)), RuntimeEnableIf(nameof(EnableTrialMerge)),
         Range(1, 3650),
         TabGroup(VCSFoldoutGroup),
         RuntimeTab(VCSFoldoutGroup)]
        public int ActiveBranchDays
        {
            get => activeBranchDays;
            set
            {
                if (value < 1)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), "The number of days must be positive.");
                }
                activeBranchDays = value;
            }
        }

        /// <summary>
        /// Backing field for <see cref="SelectedBranch"/>; null if no branch is
        /// selected. Not serialized: the selection holds for the session only.
        /// </summary>
        [NonSerialized]
        private string selectedBranch;

        /// <summary>
        /// The branch whose merge conflicts with the other active branches are
        /// marked in the city; <see cref="SelectedBranchConflicts.NoBranch"/> if
        /// none is. Setting it to that value, to an empty string or to null
        /// selects none. It holds for the session only and is not saved with the
        /// configuration of the city.
        /// </summary>
        /// <remarks>
        /// Internal rather than public, so that it shows in the inspector only:
        /// the menu of the settings in Play mode lists every public member of a
        /// city, and would show it as a text field.
        ///
        /// No branch is told by a value of its own rather than null, which the
        /// drop-down list would show as "Null" and not let be selected again.
        /// </remarks>
        [ShowInInspector,
         ValueDropdown(nameof(SelectableBranches)),
         Tooltip("The branch whose merge conflicts with the other active branches are marked in the city, "
                 + "in magenta. Not saved."),
         EnableIf(nameof(EnableTrialMerge)),
         TabGroup(VCSFoldoutGroup)]
        internal string SelectedBranch
        {
            get => selectedBranch ?? SelectedBranchConflicts.NoBranch;
            set
            {
                string branch = SelectedBranchConflicts.IsNoBranch(value) ? null : value;
                if (branch != selectedBranch)
                {
                    StopHighlight();
                    selectedBranch = branch;
                    RefreshMergeConflictMarkers();
                    StartBranchSummary();
                    RefreshBranchPanel();
                }
            }
        }

        /// <summary>
        /// The entries of the drop-down list of <see cref="SelectedBranch"/>:
        /// <see cref="SelectedBranchConflicts.NoBranch"/>, then the active branches
        /// of <see cref="TrialMergeReport"/>.
        /// </summary>
        /// <returns>The entries.</returns>
        private IEnumerable<string> SelectableBranches()
        {
            List<string> result = new() { SelectedBranchConflicts.NoBranch };
            if (TrialMergeReport != null)
            {
                result.AddRange(TrialMergeReport.ActiveBranches);
            }
            return result;
        }

        /// <summary>
        /// Places and removes the markers of merge conflicts.
        /// </summary>
        [NonSerialized]
        private readonly MergeConflictMarkers mergeConflictMarkers = new();

        /// <summary>
        /// Backing field for <see cref="TrialMergeReport"/>.
        /// </summary>
        [NonSerialized]
        private BranchConflictReport trialMergeReport;

        /// <summary>
        /// The outcome of the latest analysis that ran to its end; null if there is
        /// none yet, or since the data were reset.
        /// </summary>
        /// <remarks>
        /// Without a setter, even a private one, so that the menu of the settings
        /// in Play mode leaves it out: it lists only the public properties that can
        /// be written. Its events are left out by that menu anyway.
        /// </remarks>
        public BranchConflictReport TrialMergeReport => trialMergeReport;

        /// <summary>
        /// Raised on the main thread whenever <see cref="TrialMergeReport"/> changes,
        /// with its new value, which is null when the data are reset.
        /// </summary>
        public event Action<BranchConflictReport> TrialMergeUpdated;

        /// <summary>
        /// The outcomes kept across analyses.
        /// </summary>
        [NonSerialized]
        private readonly TrialMergeCache trialMergeCache = new();

        /// <summary>
        /// Cancels the analysis under way; null if there is none.
        /// </summary>
        [NonSerialized]
        private CancellationTokenSource trialMergeCancellation;

        /// <summary>
        /// The loading spinner of the analysis under way; null if there is none.
        /// </summary>
        [NonSerialized]
        private IDisposable trialMergeSpinner;

        /// <summary>
        /// Numbers the analyses, so that one that has been superseded can tell it
        /// is no longer the current one.
        /// </summary>
        [NonSerialized]
        private int trialMergeRun;

        /// <summary>
        /// Loads the data as <see cref="SEECity.LoadDataAsync"/> does and then starts
        /// the trial merges, if they are enabled. An analysis under way is cancelled
        /// first.
        /// </summary>
        [Button(ButtonSizes.Small, Name = "Load Data")]
        [ButtonGroup(DataButtonsGroup), RuntimeButton(DataButtonsGroup, "Load Data")]
        [PropertyOrder(DataButtonsGroupOrderLoad), RuntimeGroupOrder(DataButtonsGroupOrderLoad)]
        [Tooltip("Loads the data (but does not draw them).")]
        public override async UniTask LoadDataAsync()
        {
            CancelTrialMerge(clearReport: false);
            await base.LoadDataAsync();
            StartTrialMerge();
        }

        /// <summary>
        /// Starts an analysis in the background, if trial merges are enabled and
        /// Play mode is on.
        /// </summary>
        private void StartTrialMerge()
        {
            if (!EnableTrialMerge)
            {
                return;
            }
            string cityName = gameObject.name;
            if (!Application.isPlaying)
            {
                Debug.Log($"Trial merge of city \"{cityName}\" skipped: it runs in Play mode only.\n");
                return;
            }
            GitRepository configuration;
            try
            {
                configuration = CopyOf(GetGitBranchesGraphProvider(DataProvider).GitRepository);
            }
            catch (ArgumentException e)
            {
                Debug.LogWarning($"Trial merge of city \"{cityName}\" skipped: {e.Message}\n");
                return;
            }

            CancelTrialMerge(clearReport: false);
            trialMergeCancellation = CancellationTokenSource.CreateLinkedTokenSource
                (destroyCancellationToken, Application.exitCancellationToken);
            trialMergeSpinner = LoadingSpinner.ShowDeterminate($"Trial merges of city \"{cityName}\"...",
                                                               out Action<float> reportProgress);
            trialMergeProgress = 0;
            RunTrialMergeAsync(configuration, ActiveBranchDays, ShowMergedBranches, cityName, ++trialMergeRun,
                               reportProgress, trialMergeCancellation.Token).Forget();
            RefreshBranchPanel();
        }

        /// <summary>
        /// Runs the analysis on the thread pool and, back on the main thread,
        /// publishes its outcome if it is still the current one.
        /// </summary>
        /// <param name="configuration">A copy of the configuration of the repository.</param>
        /// <param name="activeDays">The value of <see cref="ActiveBranchDays"/>.</param>
        /// <param name="includeMerged">The value of <see cref="ShowMergedBranches"/>.</param>
        /// <param name="cityName">The name of the city, for the console.</param>
        /// <param name="run">The number of this analysis; see <see cref="trialMergeRun"/>.</param>
        /// <param name="reportProgress">Reports the progress to the loading spinner.</param>
        /// <param name="token">Cancels the analysis.</param>
        /// <returns>Nothing to wait for.</returns>
        private async UniTaskVoid RunTrialMergeAsync(GitRepository configuration, int activeDays, bool includeMerged,
                                                     string cityName, int run, Action<float> reportProgress,
                                                     CancellationToken token)
        {
            BranchConflictReport report = null;
            try
            {
                report = await UniTask.RunOnThreadPool
                    (() => BranchConflictAnalysis.Run(configuration, activeDays, includeMerged, DateTimeOffset.Now,
                                                      trialMergeCache, token, ReportProgress),
                     cancellationToken: token);
            }
            catch (OperationCanceledException)
            {
                Debug.Log($"Trial merge of city \"{cityName}\" cancelled.\n");
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                ShowNotification.Error("Trial merge", $"Trial merge of city \"{cityName}\" failed: {e.Message}",
                                       log: false);
            }

            // A superseded analysis leaves the spinner and the report to the current one.
            if (run != trialMergeRun)
            {
                return;
            }
            trialMergeSpinner?.Dispose();
            trialMergeSpinner = null;
            trialMergeCancellation?.Dispose();
            trialMergeCancellation = null;
            if (report != null && !token.IsCancellationRequested)
            {
                trialMergeReport = report;
                Debug.Log(report.Summary(cityName) + "\n");
                if (selectedBranch != null && !report.ActiveBranches.Contains(selectedBranch))
                {
                    Debug.Log($"Merge-conflict markers of city \"{cityName}\": {selectedBranch} "
                              + "is no longer active and is deselected.\n");
                    ShowNotification.Info("Branches", BranchPanelTexts.Deselected(selectedBranch, report), log: false);
                    StopHighlight();
                    selectedBranch = null;
                }
                RefreshMergeConflictMarkers();
                // The tip of the selected branch may have moved.
                StartBranchSummary();
                TrialMergeUpdated?.Invoke(report);
            }
            RefreshBranchPanel();

            // Called on the thread pool; a cancelled analysis may still finish
            // its current pair, which must not move the progress shown.
            void ReportProgress(float progress)
            {
                if (!token.IsCancellationRequested)
                {
                    ProgressBar = progress;
                    trialMergeProgress = progress;
                    reportProgress?.Invoke(progress);
                }
            }
        }

        /// <summary>
        /// Cancels the analysis under way, if any, and hides its spinner, and the
        /// summary of the selected branch under way, if any.
        /// </summary>
        /// <param name="clearReport">Whether <see cref="TrialMergeReport"/> is to be
        /// discarded, too, as when the data are reset, and with it the
        /// <see cref="SelectedBranch"/>, the markers and the branch view.</param>
        private void CancelTrialMerge(bool clearReport)
        {
            // The analysis under way, if any, is thereby superseded.
            trialMergeRun++;
            trialMergeCancellation?.Cancel();
            trialMergeCancellation?.Dispose();
            trialMergeCancellation = null;
            trialMergeSpinner?.Dispose();
            trialMergeSpinner = null;
            CancelBranchSummary(clearSummary: clearReport);
            CancelAuthorCounts();
            if (clearReport)
            {
                bool hadReport = TrialMergeReport != null;
                trialMergeReport = null;
                selectedBranch = null;
                RefreshMergeConflictMarkers();
                if (hadReport)
                {
                    TrialMergeUpdated?.Invoke(null);
                }
            }
            // Not by RefreshBranchPanel, which might count the authors again.
            BranchPanelChanged?.Invoke();
        }

        /// <summary>
        /// Initializes the city as <see cref="SEECity.InitializeAfterDrawn"/> does and
        /// then marks the merge conflicts and shows the branch view anew, the game
        /// nodes having been drawn anew or moved: it is called at the end of every
        /// drawing, transitions included.
        /// </summary>
        /// <param name="updateGraphElementRefs">As for <see cref="SEECity.InitializeAfterDrawn"/>.</param>
        protected override void InitializeAfterDrawn(bool updateGraphElementRefs)
        {
            base.InitializeAfterDrawn(updateGraphElementRefs);
            RefreshMergeConflictMarkers();
            ApplyBranchView();
            RefreshBranchPanel();
        }

        /// <summary>
        /// Marks the files the <see cref="SelectedBranch"/> would conflict in, as
        /// <see cref="TrialMergeReport"/> states, after removing all markers there
        /// were; only removes them if trial merges are disabled, no branch is
        /// selected, there is no report or the city is not drawn. Logs how many
        /// files were marked and how many conflicting files have no game node.
        /// </summary>
        /// <remarks>
        /// In Play mode only, as the analysis itself, and on the main thread.
        /// </remarks>
        private void RefreshMergeConflictMarkers()
        {
            if (!Application.isPlaying)
            {
                return;
            }
            if (!EnableTrialMerge || selectedBranch == null || TrialMergeReport == null
                || !gameObject.IsCodeCityDrawn())
            {
                mergeConflictMarkers.Remove(gameObject);
                return;
            }
            IReadOnlyDictionary<string, IReadOnlyList<string>> conflicts
                = SelectedBranchConflicts.ByFile(TrialMergeReport, selectedBranch);
            int marked = mergeConflictMarkers.Show(gameObject, conflicts, MarkerAttributes, out int withoutGameNode);
            Debug.Log($"Merge-conflict markers for {selectedBranch} in city \"{gameObject.name}\": "
                      + $"{marked} files marked, {withoutGameNode} conflicting files without a building.\n");
        }

        /// <summary>
        /// A copy of <paramref name="original"/>, with a filter of its own, which the
        /// analysis can read on another thread while the original is being edited.
        /// </summary>
        /// <param name="original">The configuration of the repository of the city.</param>
        /// <returns>The copy.</returns>
        private static GitRepository CopyOf(GitRepository original)
        {
            Filter filter = original.VCSFilter;
            Filter filterCopy = null;
            if (filter != null)
            {
                Globbing globbing = null;
                if (filter.Globbing != null)
                {
                    globbing = new Globbing();
                    foreach (KeyValuePair<string, bool> pattern in filter.Globbing)
                    {
                        globbing.Add(pattern.Key, pattern.Value);
                    }
                }
                filterCopy = new Filter(globbing, filter.RepositoryPaths?.ToArray(), filter.Branches?.ToArray());
            }
            return new GitRepository(new DataPath(original.RepositoryPath.Path), filterCopy);
        }

        #region Config I/O

        /// <summary>
        /// Label for serializing the <see cref="enableTrialMerge"/> field.
        /// </summary>
        private const string enableTrialMergeLabel = "EnableTrialMerge";

        /// <summary>
        /// Label for serializing the <see cref="activeBranchDays"/> field.
        /// </summary>
        private const string activeBranchDaysLabel = "ActiveBranchDays";

        /// <summary>
        /// Label for serializing the <see cref="showMergedBranches"/> field.
        /// </summary>
        private const string showMergedBranchesLabel = "ShowMergedBranches";

        /// <summary>
        /// Saves the settings of the trial merges using <paramref name="writer"/>.
        /// Called by <see cref="Save"/>.
        /// </summary>
        /// <param name="writer">The writer of the configuration.</param>
        private void SaveTrialMergeSettings(ConfigWriter writer)
        {
            writer.Save(enableTrialMerge, enableTrialMergeLabel);
            writer.Save(activeBranchDays, activeBranchDaysLabel);
            writer.Save(showMergedBranches, showMergedBranchesLabel);
        }

        /// <summary>
        /// Restores the settings of the trial merges from <paramref name="attributes"/>,
        /// keeping the current value of any setting not found there. Called by
        /// <see cref="Restore"/>.
        /// </summary>
        /// <param name="attributes">The attributes of the configuration.</param>
        private void RestoreTrialMergeSettings(Dictionary<string, object> attributes)
        {
            {
                bool enable = enableTrialMerge;
                if (ConfigIO.Restore(attributes, enableTrialMergeLabel, ref enable))
                {
                    EnableTrialMerge = enable;
                }
            }
            {
                int days = activeBranchDays;
                if (ConfigIO.Restore(attributes, activeBranchDaysLabel, ref days))
                {
                    ActiveBranchDays = days;
                }
            }
            // The field and not the property: restoring the settings is no reason to
            // work out the trial merges, which loading the data will do.
            ConfigIO.Restore(attributes, showMergedBranchesLabel, ref showMergedBranches);
        }

        #endregion
    }
}
