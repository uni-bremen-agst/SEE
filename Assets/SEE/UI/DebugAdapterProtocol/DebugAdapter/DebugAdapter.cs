using Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages;
using SEE.UI.PropertyDialog;
using System.IO;
using UnityEngine;

namespace SEE.UI.DebugAdapterProtocol.DebugAdapter
{
    /// <summary>
    /// Represents an abstract debug adapter.
    /// <para>
    /// To start the debug adapter <see cref="AdapterDirectory"/>, <see cref="AdapterWorkingDirectory"/> and <see cref="AdapterFileName"/> must be defined.
    /// </para>
    /// <para>
    /// Properties used for the launch configuration should be created in the <see cref="SetupLaunchConfig"/> method.<br/>
    /// These properties are not predefined, as these are heavily dependent on the specific debug adapter.<br/>
    /// </para>
    /// </summary>
    public abstract class DebugAdapter
    {
        #region Adapter Configuration
        /// <summary>
        /// The name of the debug adapter.
        /// </summary>
        public abstract string Name { get; }

        /// <summary>
        /// The directory that contains debug adapters.
        /// </summary>
        protected static readonly string AdapterDirectory = Path.Combine(Directory.GetParent(Application.dataPath).Parent.FullName, "Adapters");

        /// <summary>
        /// The working directory of the adapter executable.
        /// </summary>
        public abstract string AdapterWorkingDirectory { get; set; }

        /// <summary>
        /// The file name of the adapter executable.
        /// </summary>
        public abstract string AdapterFileName { get; set; }

        /// <summary>
        /// The arguments passed to the adapter executable.
        /// </summary>
        public abstract string AdapterArguments { get; set; }

        /// <summary>
        /// The full path of the adapter executable: <see cref="AdapterFileName"/> itself if it is
        /// absolute, otherwise the file of that name in <see cref="AdapterWorkingDirectory"/>, or
        /// else the first match on PATH (e.g. a netcoredbg the user installed elsewhere).
        /// </summary>
        /// <remarks>
        /// A process is started with this full path: with a bare file name, Unity's Mono does not
        /// look into the working directory and reports that the file was not found.
        /// </remarks>
        /// <returns>The full path, or null if the executable was not found.</returns>
        public string AdapterExecutablePath()
        {
            string name = AdapterFileName?.Trim().Trim('"');
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }
            if (Path.IsPathRooted(name))
            {
                return File.Exists(name) ? name : null;
            }
            try
            {
                if (!string.IsNullOrWhiteSpace(AdapterWorkingDirectory))
                {
                    string local = Path.GetFullPath(Path.Combine(AdapterWorkingDirectory, name));
                    if (File.Exists(local))
                    {
                        return local;
                    }
                }
            }
            catch (System.Exception e) when (e is System.ArgumentException or System.NotSupportedException
                                                 or PathTooLongException)
            {
                // An invalid working directory; PATH may still have the program.
            }
            string path = System.Environment.GetEnvironmentVariable("PATH") ?? "";
            return SEE.Tools.AI.ExecutableLocator.Find(
                name, path.Split(new[] { Path.PathSeparator }, System.StringSplitOptions.RemoveEmptyEntries));
        }

        /// <summary>
        /// The working directory for the adapter process: <see cref="AdapterWorkingDirectory"/> if it
        /// exists, otherwise the folder of <paramref name="executable"/> (an adapter found on PATH).
        /// </summary>
        /// <param name="executable">The result of <see cref="AdapterExecutablePath"/>.</param>
        /// <returns>An existing directory.</returns>
        public string AdapterProcessDirectory(string executable) =>
            !string.IsNullOrWhiteSpace(AdapterWorkingDirectory) && Directory.Exists(AdapterWorkingDirectory)
                ? AdapterWorkingDirectory
                : Path.GetDirectoryName(executable);
        #endregion

        #region Adapter Methods
        /// <summary>
        /// Creates input fields for the launch properties.
        /// </summary>
        /// <param name="go">Game object for components which create the input fields.</param>
        /// <param name="group">The property group.</param>
        public abstract void SetupLaunchConfig(GameObject go, PropertyGroup group);

        /// <summary>
        /// Saves properties of the launch request configuration.
        /// </summary>
        public abstract void SaveLaunchConfig();

        /// <summary>
        /// Returns the launch request.
        /// </summary>
        /// <returns>The launch request.</returns>
        public abstract LaunchRequest GetLaunchRequest();
        #endregion
    }
}
