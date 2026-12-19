using Cysharp.Threading.Tasks;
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
        /// The outcome of the latest analysis that ran to its end; null if there is
        /// none yet, or since the data were reset.
        /// </summary>
        public BranchConflictReport TrialMergeReport { get; private set; }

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
            RunTrialMergeAsync(configuration, ActiveBranchDays, cityName, ++trialMergeRun,
                               reportProgress, trialMergeCancellation.Token).Forget();
        }

        /// <summary>
        /// Runs the analysis on the thread pool and, back on the main thread,
        /// publishes its outcome if it is still the current one.
        /// </summary>
        /// <param name="configuration">A copy of the configuration of the repository.</param>
        /// <param name="activeDays">The value of <see cref="ActiveBranchDays"/>.</param>
        /// <param name="cityName">The name of the city, for the console.</param>
        /// <param name="run">The number of this analysis; see <see cref="trialMergeRun"/>.</param>
        /// <param name="reportProgress">Reports the progress to the loading spinner.</param>
        /// <param name="token">Cancels the analysis.</param>
        /// <returns>Nothing to wait for.</returns>
        private async UniTaskVoid RunTrialMergeAsync(GitRepository configuration, int activeDays, string cityName,
                                                     int run, Action<float> reportProgress,
                                                     CancellationToken token)
        {
            BranchConflictReport report = null;
            try
            {
                report = await UniTask.RunOnThreadPool
                    (() => BranchConflictAnalysis.Run(configuration, activeDays, DateTimeOffset.Now,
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
                TrialMergeReport = report;
                Debug.Log(report.Summary(cityName) + "\n");
                TrialMergeUpdated?.Invoke(report);
            }

            // Called on the thread pool; a cancelled analysis may still finish
            // its current pair, which must not move the progress shown.
            void ReportProgress(float progress)
            {
                if (!token.IsCancellationRequested)
                {
                    ProgressBar = progress;
                    reportProgress?.Invoke(progress);
                }
            }
        }

        /// <summary>
        /// Cancels the analysis under way, if any, and hides its spinner.
        /// </summary>
        /// <param name="clearReport">Whether <see cref="TrialMergeReport"/> is to be
        /// discarded, too, as when the data are reset.</param>
        private void CancelTrialMerge(bool clearReport)
        {
            // The analysis under way, if any, is thereby superseded.
            trialMergeRun++;
            trialMergeCancellation?.Cancel();
            trialMergeCancellation?.Dispose();
            trialMergeCancellation = null;
            trialMergeSpinner?.Dispose();
            trialMergeSpinner = null;
            if (clearReport && TrialMergeReport != null)
            {
                TrialMergeReport = null;
                TrialMergeUpdated?.Invoke(null);
            }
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
        /// Saves the settings of the trial merges using <paramref name="writer"/>.
        /// Called by <see cref="Save"/>.
        /// </summary>
        /// <param name="writer">The writer of the configuration.</param>
        private void SaveTrialMergeSettings(ConfigWriter writer)
        {
            writer.Save(enableTrialMerge, enableTrialMergeLabel);
            writer.Save(activeBranchDays, activeBranchDaysLabel);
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
        }

        #endregion
    }
}
