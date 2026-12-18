using Cysharp.Threading.Tasks;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using SEE.Tools.AI;
#endif
using SEE.UI.DebugAdapterProtocol.DebugAdapter;
using SEE.UI.Menu;
using SEE.UI.Notification;
using System;
using System.IO;
using System.Threading;
using UnityEngine;

namespace SEE.UI.DebugAdapterProtocol
{
    /// <summary>
    /// Installs the .NET debug adapter netcoredbg (<see cref="DebugAdapterPackage"/>) into the
    /// folder of <see cref="NetCoreDebugAdapter"/>, but only after the user has agreed in SEE's
    /// confirmation dialog. Used by the Run button and by the AI agent's debug_install_adapter.
    /// All members must be used on the main thread.
    /// </summary>
    internal static class DebugAdapterInstaller
    {
        /// <summary>Where an installation stands.</summary>
        internal enum InstallState
        {
            /// <summary>Nothing was asked yet.</summary>
            Idle,
            /// <summary>The dialog asks the user.</summary>
            AwaitingConsent,
            /// <summary>Downloading, checking and extracting.</summary>
            Installing,
            /// <summary>The adapter was installed.</summary>
            Installed,
            /// <summary>The user said no.</summary>
            Declined,
            /// <summary>The installation failed; see <see cref="Message"/>.</summary>
            Failed
        }

        /// <summary>The state of the last installation.</summary>
        internal static InstallState State { get; private set; } = InstallState.Idle;

        /// <summary>What happened last, for the agent and the user.</summary>
        internal static string Message { get; private set; }

        /// <summary>
        /// How long the dialog waits for the user's answer, in seconds; without one, nothing is
        /// installed. Until then, the dialog holds the turn of the consent dialogs, so run dialogs of
        /// the agent wait behind it (see <c>RunConfirmation.TakeTurnAsync</c>).
        /// </summary>
        internal const int ConsentTimeoutSeconds = 120;

        /// <summary>Whether the dialog is open or an installation runs.</summary>
        internal static bool IsBusy => State is InstallState.AwaitingConsent or InstallState.Installing;

        /// <summary>
        /// Whether the executable of <paramref name="adapter"/> exists: in its folder or on PATH
        /// (see <see cref="DebugAdapter.DebugAdapter.AdapterExecutablePath"/>).
        /// </summary>
        /// <param name="adapter">The adapter.</param>
        /// <returns>Whether it is installed.</returns>
        internal static bool IsInstalled(DebugAdapter.DebugAdapter adapter) => adapter.AdapterExecutablePath() != null;

        /// <summary>
        /// Asks the user whether to install netcoredbg and installs it if they agree. Does nothing
        /// if it is installed already or another installation is in progress.
        /// </summary>
        /// <param name="adapter">The adapter whose folder receives the installation.</param>
        /// <param name="requestedBy">Who asks, shown in the dialog (e.g. "The AI agent").</param>
        /// <param name="byAgent">Whether the AI agent asks: then stopping the agent in Ask SEE closes the
        /// dialog without installing (see <c>RunConfirmation.StopAll</c>); a dialog the user opened
        /// (with the Run button) stays.</param>
        /// <returns>Whether the adapter is installed afterwards.</returns>
        internal static async UniTask<bool> AskAndInstallAsync(NetCoreDebugAdapter adapter, string requestedBy,
                                                               bool byAgent = false)
        {
            if (IsInstalled(adapter))
            {
                Finish(InstallState.Installed, $"netcoredbg is installed: {adapter.AdapterExecutablePath()}.");
                return true;
            }
            if (IsBusy)
            {
                return false;
            }
            if (!DebugAdapterPackage.TryForCurrentPlatform(out DebugAdapterPackage package, out string problem))
            {
                Finish(InstallState.Failed, problem);
                ShowNotification.Warn("Debug adapter", problem);
                return false;
            }

            string target = adapter.AdapterWorkingDirectory;
            State = InstallState.AwaitingConsent;
            Message = "Waiting for the user to agree to the installation in SEE.";
            using CancellationTokenSource stop = new();
            using CancellationTokenSource timeout = new();
            using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, timeout.Token);
            // Counts on the main thread, where the dialog is closed; disposed before timeout.
            using IDisposable timer = timeout.CancelAfterSlim(TimeSpan.FromSeconds(ConsentTimeoutSeconds), DelayType.Realtime);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            using IDisposable stoppable = byAgent ? RunConfirmation.StopWith(stop) : null;
#endif
            bool agreed = false;
            try
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                // One consent dialog at a time: it waits for a run dialog, and a run dialog for it
                // (the agent's run dialogs exist only where RunConfirmation does). The time limit
                // runs meanwhile.
                await RunConfirmation.TakeTurnAsync(either.Token);
#endif
                try
                {
                    agreed = await ConfirmDialog.ConfirmWithResultAsync(new ConfirmConfiguration(
                        $"{requestedBy} needs the .NET debug adapter netcoredbg {DebugAdapterPackage.Version} "
                        + $"(Samsung, MIT license). Download {package.AssetName} from GitHub, check its SHA256 "
                        + $"hash and install it into\n{target}?\n"
                        + $"Without an answer within {ConsentTimeoutSeconds} s, nothing is installed.",
                        Title: "Install debug adapter?", YesText: "Install", NoText: "Cancel"), either.Token)
                        == ConfirmResult.Confirmed;
                }
                finally
                {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    RunConfirmation.ReleaseTurn();
#endif
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped or timed out while waiting for another dialog: this one was never shown.
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Finish(InstallState.Failed, $"The dialog could not be shown: {e.Message}");
                return false;
            }
            if (!agreed)
            {
                Finish(InstallState.Declined,
                       NotInstalledMessage(stop.IsCancellationRequested, timeout.IsCancellationRequested));
                return false;
            }

            State = InstallState.Installing;
            Message = $"Installing netcoredbg {DebugAdapterPackage.Version} into {target}.";
            ShowNotification.Info("Debug adapter", Message, log: false);
            try
            {
                await UniTask.RunOnThreadPool(() => package.Install(target));
            }
            catch (Exception e)
            {
                // Network, hash, archive and file system errors alike: nothing was installed.
                Finish(InstallState.Failed, $"Installing netcoredbg failed: {e.Message}");
                ShowNotification.Error("Debug adapter", Message);
                return false;
            }
            adapter.AdapterFileName = package.ExecutableName;
            Finish(InstallState.Installed, $"netcoredbg {DebugAdapterPackage.Version} was installed in {target}.");
            ShowNotification.Success("Debug adapter", Message);
            return true;
        }

        /// <summary>Why netcoredbg was not installed although the dialog was asked for.</summary>
        /// <param name="stopped">Whether Ask SEE stopped the agent that asked.</param>
        /// <param name="timedOut">Whether the user did not answer within <see cref="ConsentTimeoutSeconds"/>.</param>
        /// <returns>The message for the agent and the user.</returns>
        internal static string NotInstalledMessage(bool stopped, bool timedOut) =>
            stopped ? "Ask SEE was stopped while the dialog asked the user, so netcoredbg was not installed."
            : timedOut ? $"The user did not answer within {ConsentTimeoutSeconds} s, so netcoredbg was not installed."
            : "The user declined the installation of netcoredbg.";

        /// <summary>Sets the final state and message.</summary>
        private static void Finish(InstallState state, string message)
        {
            State = state;
            Message = message;
        }
    }
}
