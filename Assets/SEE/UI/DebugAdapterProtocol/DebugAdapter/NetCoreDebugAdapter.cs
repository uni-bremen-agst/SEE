using Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages;
using Newtonsoft.Json.Linq;
using SEE.UI.PropertyDialog;
using SimpleFileBrowser;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace SEE.UI.DebugAdapterProtocol.DebugAdapter
{
    /// <summary>
    /// Represents the NetCore debug adapter.
    /// <para>
    /// Repository: <seealso href="https://github.com/Samsung/netcoredbg"/><br/>
    /// Properties: https://github.com/Samsung/netcoredbg/blob/master/test-suite/NetcoreDbgTest/VSCode/VSCodeProtocolRequest.cs#L44
    /// </para>
    /// </summary>
    public class NetCoreDebugAdapter : DebugAdapter
    {
        #region Adapter Configuration
        public override string Name => "Netcore";

        public override string AdapterWorkingDirectory { get; set; } = Path.Combine(AdapterDirectory, "netcoredbg");

        public override string AdapterFileName { get; set; } =
            Application.platform is RuntimePlatform.WindowsEditor or RuntimePlatform.WindowsPlayer
                ? "netcoredbg.exe" : "netcoredbg";

        public override string AdapterArguments { get; set; } = "--interpreter=vscode";

        #endregion

        #region Launch Configuration
        /// <summary>
        /// The noDebug property.
        /// </summary>
        private bool launchNoDebug = false;


        /// <summary>
        /// The name property.
        /// </summary>
        private string launchName = ".NET Core Launch";


        /// <summary>
        /// The type property.
        /// </summary>
        private string launchType = "coreclr";


        /// <summary>
        /// The preLaunchTask property.
        /// </summary>
        private string launchPreLaunchTask = "build";


        /// <summary>
        /// The program property.
        /// </summary>
        private string launchProgram = "program.dll";

        /// <summary>
        /// The args property.
        /// </summary>
        private List<string> launchArgs = new();

        /// <summary>
        /// The cwd property.
        /// </summary>
        private string launchCwd = Path.Combine("C:\\", "path", "containing", "dll");

        /// <summary>
        /// The env property.
        /// </summary>
        private Dictionary<string, string> launchEnv = new();

        /// <summary>
        /// The console property.
        /// </summary>
        private string launchConsole = null;

        /// <summary>
        /// The stopAtEntry property.
        /// </summary>
        private bool launchStopAtEntry = true;

        /// <summary>
        /// The justMyCode property.
        /// </summary>
        private bool launchJustMyCode = false;

        /// <summary>
        /// The enableStepFiltering property.
        /// </summary>
        private bool launchEnableStepFiltering = true;

        /// <summary>
        /// The internalConsoleOptions property.
        /// </summary>
        private string launchInternalConsoleOptions = null;

        /// <summary>
        /// The __sessionId property.
        /// </summary>
        private string launchSessionId = Guid.NewGuid().ToString();

        /// <summary>
        /// The input field for the cwd property.
        /// </summary>
        private FilePathProperty launchCwdProperty;

        /// <summary>
        /// The input field for the program property.
        /// </summary>
        private FilePathProperty launchProgramProperty;

        /// <summary>
        /// The input field for the args property.
        /// </summary>
        private StringProperty launchArgsProperty;

        /// <summary>
        /// The input field for the stopAtEntry property.
        /// </summary>
        private BooleanProperty launchStopAtEntryProperty;

        #endregion

        #region Adapter Methods

        public override void SetupLaunchConfig(GameObject go, PropertyGroup group)
        {
            launchCwdProperty = go.AddComponent<FilePathProperty>();
            launchCwdProperty.Name = "Cwd";
            launchCwdProperty.Description = "The working directory.";
            launchCwdProperty.PickMode = FileBrowser.PickMode.Folders;
            launchCwdProperty.Value = launchCwd;
            group.AddProperty(launchCwdProperty);

            launchProgramProperty = go.AddComponent<FilePathProperty>();
            launchProgramProperty.Name = "Program";
            launchProgramProperty.Description = "The absolute path of a dll file.";
            launchProgramProperty.FallbackDirectory = launchCwd;
            launchProgramProperty.Filters = new[] { new FileBrowser.Filter("Dll", ".dll")};
            launchProgramProperty.Value = launchProgram;
            group.AddProperty(launchProgramProperty);

            launchArgsProperty = go.AddComponent<StringProperty>();
            launchArgsProperty.Name = "Args";
            launchArgsProperty.Description = "The program arguments.";
            launchArgsProperty.Value = escapeList(launchArgs);
            group.AddProperty(launchArgsProperty);

            launchStopAtEntryProperty = go.AddComponent<BooleanProperty>();
            launchStopAtEntryProperty.Name = "Stop at Entry";
            launchStopAtEntryProperty.Description = "Automatically stops after launch.";
            launchStopAtEntryProperty.Value = launchStopAtEntry;
            group.AddProperty(launchStopAtEntryProperty);
        }


        /// <summary>
        /// The settings of the launch configuration that <see cref="ConfigureLaunch"/> keeps and
        /// that are sent with the launch request besides program, arguments and working directory:
        /// the preLaunchTask (if any) and the environment variables, as name and value. The user
        /// must see them before allowing debug_start (see <see cref="SEE.Tools.AI.RunConfirmation"/>).
        /// </summary>
        /// <returns>The settings, environment variables ordered by name.</returns>
        internal IReadOnlyList<(string name, string value)> KeptLaunchSettings()
        {
            List<(string name, string value)> settings = new();
            if (!string.IsNullOrWhiteSpace(launchPreLaunchTask))
            {
                settings.Add(("preLaunchTask", launchPreLaunchTask));
            }
            foreach (KeyValuePair<string, string> variable in launchEnv.OrderBy(v => v.Key, StringComparer.Ordinal))
            {
                settings.Add(($"environment variable {variable.Key}", variable.Value));
            }
            return settings;
        }

        /// <summary>
        /// Sets the launch configuration without the dialog (used by the AI agent's debug_start).
        /// </summary>
        /// <param name="program">Absolute path of the program's dll.</param>
        /// <param name="cwd">Absolute path of the working directory of the program.</param>
        /// <param name="args">The program arguments.</param>
        /// <param name="stopAtEntry">Whether to stop at the first line of the program.</param>
        internal void ConfigureLaunch(string program, string cwd, IEnumerable<string> args, bool stopAtEntry)
        {
            launchProgram = program;
            launchCwd = cwd;
            launchArgs = args?.ToList() ?? new();
            launchStopAtEntry = stopAtEntry;
            launchSessionId = Guid.NewGuid().ToString();
        }

        public override void SaveLaunchConfig()
        {
            launchProgram = launchProgramProperty.Value;
            launchArgs = parseList(launchArgsProperty.Value);
            launchCwd = launchCwdProperty.Value;
            launchStopAtEntry = launchStopAtEntryProperty.Value;
        }

        public override LaunchRequest GetLaunchRequest()
        {
            return new()
            {
                NoDebug = launchNoDebug,
                ConfigurationProperties = new Dictionary<string, JToken>
                {
                    { "name", launchName },
                    { "type", launchType },
                    { "preLaunchTask", launchPreLaunchTask },
                    { "program", launchProgram.Replace("${cwd}", launchCwd) },
                    { "args", JToken.FromObject(launchArgs) },
                    { "cwd", launchCwd },
                    { "env", JToken.FromObject(launchEnv) },
                    { "console", launchConsole },
                    { "stopAtEntry", launchStopAtEntry },
                    { "justMyCode", launchJustMyCode },
                    { "enableStepFiltering", launchEnableStepFiltering },
                    { "internalConsoleOptions", launchInternalConsoleOptions },
                    { "__sessionId", launchSessionId },
                }
            };
        }

        #endregion

        #region Utilities

        /// <summary>
        /// Escapes a list as a string.
        /// <seealso cref="parseList(string)"/>
        /// </summary>
        /// <param name="args">The list.</param>
        /// <returns>The escaped list.</returns>
        private static string escapeList(List<string> args)
        {
            if (args.Count == 0)
            {
                return "";
            }
            return "\"" + string.Join("\", \"",
                args.Select(arg => arg.Replace("\\", "\\\\").Replace("\"", "\\\""))) + "\"";
        }

        /// <summary>
        /// Parses a string to a list.
        /// <seealso cref="escapeList(List{string})"/>
        /// </summary>
        /// <param name="text">The string.</param>
        /// <returns>The parsed list.</returns>
        private static List<string> parseList(string text)
        {
            if (text.Length == 0)
            {
                return new();
            }

            List<string> arguments = new();
            StringBuilder currentArgument = new();
            bool inString = false;
            for (int i=0; i < text.Length; i++)
            {
                char c = text[i];
                // quotations marks mark the start and end of each argument
                if (c == '"')
                {
                    if (!inString)
                    {
                        currentArgument = new();
                    }
                    else
                    {
                        arguments.Add(currentArgument.ToString());
                    }
                    inString = !inString;
                }
                else if (inString)
                {
                    // backslash escapes the next character (allows quotation marks)
                    if (c == '\\')
                    {
                        i += 1;
                        c = text[i];
                    }
                    currentArgument.Append(c);
                }
                else
                {
                    // characters outside of quotations marks are ignored
                }
            }
            return arguments;
        }
        #endregion
    }
}
