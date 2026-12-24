using Cysharp.Threading.Tasks;
using SEE.Components.GameNodes.BranchCity;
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
    /// <see cref="SelectedBranch"/>: only the files the branch would bring if merged
    /// into the default branch, those it would conflict in and the nodes containing
    /// them stay; all other nodes are hidden, or grayed if
    /// <see cref="GrayOtherFiles"/> says so, and only the spheres of the authors of
    /// the branch stay, linked to the files they changed there; see
    /// <see cref="BranchView"/>. A summary of the branch is shown in the inspector
    /// and on the console; see <see cref="BranchSummaryAnalysis"/>.
    /// </summary>
    /// <remarks>
    /// The summary is worked out in the background whenever the selection or
    /// <see cref="TrialMergeReport"/> changes, from the tips that report holds; the
    /// view is shown anew whenever the city has been drawn, by a redraw or a
    /// transition. A summary under way is cancelled when the selection changes,
    /// when the data are reloaded or reset, when trial merges are turned off, when
    /// the city is destroyed and when Play mode ends. Only in Play mode, as the
    /// trial merges; the view is local to the player.
    ///
    /// While the view is shown, the queries by tag, such as
    /// <see cref="GameObject.FindGameObjectsWithTag(string)"/>, do not see the hidden
    /// game nodes, author spheres and edges, which are inactive.
    ///
    /// A known flaw of <see cref="BranchCity"/> itself, left as it is:
    /// <c>UpdateAuthorEdges</c>, called when <see cref="BranchCity.ShowAuthorEdges"/>
    /// or <see cref="BranchCity.AuthorThreshold"/> changes, looks for the edges of
    /// authors beneath the root game node, whereas <c>GraphRenderer</c> places them
    /// beneath the city itself; it finds none, and the edges keep their visibility
    /// until they are hovered. The view does not depend on it.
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
        /// The width of a line of the view for which the city has no edge of its
        /// own, relative to the width of edges; the least width of an edge of the
        /// city, as <c>GraphRenderer</c> draws them.
        /// </summary>
        private const float minimalLineWidthFactor = 0.439f;

        /// <summary>
        /// Whether a transition is under way, during which the view is held back.
        /// </summary>
        [NonSerialized]
        private bool transitionRunning;

        /// <summary>
        /// Whether a transition is under way.
        /// </summary>
        internal bool IsTransitionRunning => transitionRunning;

        /// <summary>
        /// The game nodes of the files of the <see cref="SelectedBranch"/> and of those it
        /// would conflict in, as shown currently; empty if the city is shown as usual.
        /// Some may have been destroyed meanwhile.
        /// </summary>
        internal IReadOnlyList<GameObject> BranchFileNodes { get; private set; } = Array.Empty<GameObject>();

        /// <summary>
        /// Whether <see cref="BranchView.Dispose"/> is to be called when the city is
        /// destroyed.
        /// </summary>
        [NonSerialized]
        private bool branchViewDisposalRegistered;

        /// <summary>
        /// Backing field for <see cref="GrayOtherFiles"/>.
        /// </summary>
        [NonSerialized]
        private bool grayOtherFiles;

        /// <summary>
        /// Whether, in the view of the <see cref="SelectedBranch"/>, the nodes that
        /// are not kept are grayed and made semi-transparent, their decorations
        /// hidden, rather than hidden. Holds for the session only.
        /// </summary>
        /// <remarks>
        /// Internal, so that it shows in the inspector only: the menu of the
        /// settings in Play mode lists every public member of a city.
        /// </remarks>
        [ShowInInspector,
         Tooltip("In the view of the selected branch, gray the other buildings instead of hiding them. Not saved."),
         EnableIf(nameof(EnableTrialMerge)),
         TabGroup(VCSFoldoutGroup)]
        internal bool GrayOtherFiles
        {
            get => grayOtherFiles;
            set
            {
                if (value != grayOtherFiles)
                {
                    grayOtherFiles = value;
                    ApplyBranchView();
                    RefreshBranchPanel();
                }
            }
        }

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

            // The view shown stays until the summary of the new branch is there, so
            // that only what differs between the two has to be changed then.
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
            RefreshBranchPanel();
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
            RefreshBranchPanel();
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
        /// Shows the city as seen by the branch of the latest summary, after
        /// restoring it; see <see cref="BranchView"/>. Only restores it if trial
        /// merges are disabled, the summary is not about the
        /// <see cref="SelectedBranch"/> or is about the default branch, or the city
        /// is not drawn. Does nothing while a transition is under way: the city was
        /// restored when it started, and the view is shown again when it has ended.
        /// Logs what was kept, hidden or grayed.
        /// </summary>
        /// <remarks>
        /// The files kept are those of the branch and those the branch would
        /// conflict in, as <see cref="TrialMergeReport"/> states, with the nodes that
        /// contain them; for a branch merged already, only the latter.
        ///
        /// In Play mode only and on the main thread.
        /// </remarks>
        private void ApplyBranchView()
        {
            if (!Application.isPlaying || transitionRunning)
            {
                return;
            }
            BranchSummary summary = branchSummary;
            if (summary != null && summary.Branch != selectedBranch && selectedBranch != null
                && branchSummaryCancellation != null && EnableTrialMerge)
            {
                // The summary of the newly selected branch is under way; the view
                // shown stays until it is there.
                return;
            }
            // A highlighted game node may be about to be hidden, which would leave the
            // marker above it behind.
            StopHighlight();
            System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();
            if (!EnableTrialMerge || summary == null || summary.Branch != selectedBranch || summary.IsDefault
                || !gameObject.IsCodeCityDrawn())
            {
                int activated = branchView.Restore();
                BranchFileNodes = Array.Empty<GameObject>();
                if (activated > 0)
                {
                    Debug.Log($"Branch view of city \"{gameObject.name}\" restored: {activated} game objects "
                              + $"shown again in {stopwatch.ElapsedMilliseconds} ms.\n");
                }
                return;
            }
            if (!branchViewDisposalRegistered)
            {
                destroyCancellationToken.Register(branchView.Dispose);
                branchViewDisposalRegistered = true;
            }

            Dictionary<string, GameObject> gameNodes = BranchView.GameNodes(gameObject,
                                                                            out Dictionary<string, string> parentOf);
            IEnumerable<string> conflictFiles = SelectedBranchConflicts.ByFile(TrialMergeReport, summary.Branch).Keys;
            BranchViewSelection nodes = BranchViewSelection.Compute(parentOf, summary.Paths, conflictFiles);
            HashSet<string> sphereAuthors = new(StringComparer.Ordinal);
            foreach (AuthorSphere sphere in GetComponentsInChildren<AuthorSphere>(includeInactive: true))
            {
                if (sphere.Author != null)
                {
                    sphereAuthors.Add(sphere.Author.ToString());
                }
            }
            BranchAuthorSelection authors = BranchAuthorSelection.Compute(sphereAuthors, summary.Authors,
                                                                          summary.AuthorsByFile, nodes.KeptFiles);
            float minimalLineWidth = EdgeLayoutSettings.EdgeWidth * minimalLineWidthFactor;
            BranchView.Outcome outcome = branchView.Show(gameObject, gameNodes, nodes, authors, GrayOtherFiles,
                                                         minimalLineWidth);
            List<GameObject> fileNodes = new();
            foreach (string file in nodes.KeptFiles)
            {
                if (gameNodes.TryGetValue(file, out GameObject fileNode))
                {
                    fileNodes.Add(fileNode);
                }
            }
            BranchFileNodes = fileNodes;

            string others = GrayOtherFiles
                ? $"{outcome.Grayed} other nodes " + (branchView.IsTransparent ? "gray and semi-transparent"
                                                                                : "gray and opaque")
                : $"{nodes.Others.Count} other nodes hidden ({outcome.Hidden} at the top of a hidden subtree)";
            string merged = summary.IsMerged
                ? $"; {summary.Branch} is already merged into {summary.DefaultBranch}: brings no changes"
                : "";
            string withoutSphere = authors.AuthorsWithoutSphere.Count == 0
                ? ""
                : $"; {authors.AuthorsWithoutSphere.Count} authors of the branch without a sphere, "
                  + "none of their commits within the period of the city touching a file within its scope: "
                  + string.Join(", ", authors.AuthorsWithoutSphere);
            Debug.Log($"Branch view of {summary.Branch} in city \"{gameObject.name}\": "
                      + $"{nodes.KeptFiles.Count} files kept (of the branch or conflicting), "
                      + $"{nodes.KeptNodes.Count - nodes.KeptFiles.Count} nodes containing them, {others}; "
                      + $"{outcome.VisibleSpheres} of {outcome.Spheres} author spheres kept, "
                      + $"{outcome.Lines} lines to the files they changed in the branch; "
                      + $"{nodes.BranchFilesWithoutNode} files of the branch and "
                      + $"{nodes.ConflictFilesWithoutNode} conflicting files without a building"
                      + withoutSphere + merged
                      + $"; {outcome.Deactivated} game objects hidden and {outcome.Activated} shown again "
                      + $"in {stopwatch.ElapsedMilliseconds} ms.\n");
        }

        /// <summary>
        /// Called by <see cref="RenderTransitionAsync"/> before a transition starts:
        /// restores the city, whose game nodes the transition animates and which
        /// must therefore all be active, and holds the view back until
        /// <see cref="OnTransitionFinished"/>.
        /// </summary>
        partial void OnTransitionStarted();

        /// <summary>
        /// Called by <see cref="RenderTransitionAsync"/> once a transition has ended,
        /// whether it succeeded or not: shows the view again on the game objects as
        /// they are now.
        /// </summary>
        partial void OnTransitionFinished();

        /// <summary>
        /// See the declaration above.
        /// </summary>
        partial void OnTransitionStarted()
        {
            transitionRunning = true;
            StopHighlight();
            branchView.Restore();
            BranchFileNodes = Array.Empty<GameObject>();
        }

        /// <summary>
        /// See the declaration above.
        /// </summary>
        partial void OnTransitionFinished()
        {
            transitionRunning = false;
            // The city may have been destroyed while the transition was under way.
            if (this == null)
            {
                return;
            }
            ApplyBranchView();
        }
    }
}
