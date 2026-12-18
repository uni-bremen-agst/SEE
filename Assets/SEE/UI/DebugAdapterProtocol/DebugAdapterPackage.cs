using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace SEE.UI.DebugAdapterProtocol
{
    /// <summary>
    /// A pinned release of the .NET debug adapter netcoredbg for one platform: where to download
    /// it, its SHA256 hash, and how to install it into a folder.
    ///
    /// <para>
    /// Only this exact version is installed. The hashes are those GitHub publishes for the release
    /// assets (https://github.com/Samsung/netcoredbg/releases/tag/3.2.0-1092); a download with
    /// another hash is rejected before anything is extracted.
    /// </para>
    /// <para>
    /// Uses no Unity API, so the steps can be tested without a scene. <see cref="Install"/> blocks;
    /// call it on a worker thread.
    /// </para>
    /// </summary>
    internal sealed class DebugAdapterPackage
    {
        /// <summary>The pinned netcoredbg release.</summary>
        internal const string Version = "3.2.0-1092";

        /// <summary>Downloads larger than this are rejected (the archives have about 3.5 MB).</summary>
        internal const long MaxDownloadBytes = 50L * 1024 * 1024;

        /// <summary>Extracted archives larger than this are rejected.</summary>
        internal const long MaxExtractedBytes = 200L * 1024 * 1024;

        /// <summary>How long the download may take.</summary>
        private static readonly TimeSpan downloadTimeout = TimeSpan.FromMinutes(5);

        /// <summary>The packages of <see cref="Version"/>, one per supported platform.</summary>
        internal static readonly DebugAdapterPackage[] Packages =
        {
            new(OSPlatform.Windows, Architecture.X64, "netcoredbg-win64.zip",
                "3c410a45fa502415203a94fcb88654af65bf8e3dac158a5527a722e7a6b9274a", "netcoredbg.exe"),
            new(OSPlatform.Linux, Architecture.X64, "netcoredbg-linux-amd64.tar.gz",
                "080eb3b2d2152465f599d3b33d1ee6e747794e11cc0a3773ec689f5e5f2c5afa", "netcoredbg"),
            new(OSPlatform.Linux, Architecture.Arm64, "netcoredbg-linux-arm64.tar.gz",
                "065ff49badec8a695dbea2de6ab6a330c774a191e426a217ab8cc05250627ccb", "netcoredbg"),
            new(OSPlatform.OSX, Architecture.Arm64, "netcoredbg-osx-arm64.zip",
                "f4fa33b3ff874910cc184b4bb3b9c56d0abdf5c6521cee0b144d7c6e4a6e59ea", "netcoredbg"),
        };

        /// <summary>The operating system of the package.</summary>
        internal readonly OSPlatform Platform;

        /// <summary>The processor architecture of the package.</summary>
        internal readonly Architecture Architecture;

        /// <summary>File name of the release asset.</summary>
        internal readonly string AssetName;

        /// <summary>Expected SHA256 hash of the asset, lower-case hex.</summary>
        internal readonly string Sha256;

        /// <summary>File name of the adapter executable inside the package.</summary>
        internal readonly string ExecutableName;

        /// <summary>Creates a package description.</summary>
        internal DebugAdapterPackage(OSPlatform platform, Architecture architecture, string assetName, string sha256,
                                     string executableName)
        {
            Platform = platform;
            Architecture = architecture;
            AssetName = assetName;
            Sha256 = sha256;
            ExecutableName = executableName;
        }

        /// <summary>The download address of the asset.</summary>
        internal string Url => $"https://github.com/Samsung/netcoredbg/releases/download/{Version}/{AssetName}";

        /// <summary>The package for the platform this runs on.</summary>
        /// <param name="package">The package, or null.</param>
        /// <param name="problem">Why there is none, or null.</param>
        /// <returns>Whether there is a package.</returns>
        internal static bool TryForCurrentPlatform(out DebugAdapterPackage package, out string problem)
        {
            OSPlatform platform = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? OSPlatform.Windows
                : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? OSPlatform.OSX
                : OSPlatform.Linux;
            return TryFor(platform, RuntimeInformation.OSArchitecture, out package, out problem);
        }

        /// <summary>The package for the given platform.</summary>
        /// <param name="platform">The operating system.</param>
        /// <param name="architecture">The processor architecture.</param>
        /// <param name="package">The package, or null.</param>
        /// <param name="problem">Why there is none, or null.</param>
        /// <returns>Whether there is a package.</returns>
        internal static bool TryFor(OSPlatform platform, Architecture architecture,
                                    out DebugAdapterPackage package, out string problem)
        {
            package = Packages.FirstOrDefault(p => p.Platform == platform && p.Architecture == architecture);
            problem = package == null
                ? $"netcoredbg {Version} has no package for {platform} {architecture}; install a debug adapter manually."
                : null;
            return package != null;
        }

        /// <summary>
        /// Downloads, checks and installs the package into <paramref name="target"/>, which must not
        /// exist or be empty. Nothing is left behind if a step fails.
        /// </summary>
        /// <param name="target">The adapter folder, e.g. Adapters/netcoredbg.</param>
        /// <exception cref="InvalidDataException">The download or the archive is not as expected.</exception>
        /// <exception cref="HttpRequestException">The download failed.</exception>
        /// <exception cref="IOException">The files could not be written.</exception>
        internal void Install(string target)
        {
            byte[] archive = Download();
            Verify(archive);
            Extract(archive, target);
        }

        /// <summary>Downloads the asset into memory.</summary>
        /// <returns>The bytes of the asset.</returns>
        internal byte[] Download()
        {
            using HttpClient client = new() { Timeout = downloadTimeout };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("SEE-debug-adapter-installer");
            using HttpResponseMessage response = client.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead)
                                                       .GetAwaiter().GetResult();
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaxDownloadBytes)
            {
                throw new InvalidDataException($"The download of {AssetName} is larger than expected.");
            }
            using Stream stream = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult();
            return ReadAtMost(stream, MaxDownloadBytes, $"The download of {AssetName} is larger than expected.");
        }

        /// <summary>Checks the SHA256 hash of <paramref name="archive"/>.</summary>
        /// <param name="archive">The downloaded bytes.</param>
        /// <exception cref="InvalidDataException">The hash differs from <see cref="Sha256"/>.</exception>
        internal void Verify(byte[] archive)
        {
            string actual = HashOf(archive);
            if (!string.Equals(actual, Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"The SHA256 hash of {AssetName} is {actual}, expected {Sha256}. "
                                               + "Nothing was installed.");
            }
        }

        /// <summary>The SHA256 hash of <paramref name="data"/> as lower-case hex.</summary>
        /// <param name="data">The bytes.</param>
        /// <returns>The hash.</returns>
        internal static string HashOf(byte[] data)
        {
            using SHA256 sha = SHA256.Create();
            return string.Concat(sha.ComputeHash(data).Select(b => b.ToString("x2")));
        }

        /// <summary>
        /// Extracts <paramref name="archive"/> into <paramref name="target"/>. The archive is first
        /// extracted into a staging folder next to the target; if it holds a single folder, that
        /// folder's content is installed. The executable must be at the top of the installed folder.
        /// </summary>
        /// <param name="archive">The checked archive.</param>
        /// <param name="target">The adapter folder; must not exist or be empty.</param>
        internal void Extract(byte[] archive, string target)
        {
            target = Path.GetFullPath(target);
            if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
            {
                throw new IOException($"{target} exists and is not empty; remove it to install netcoredbg {Version}.");
            }
            string parent = Path.GetDirectoryName(target) ?? throw new IOException($"Invalid folder {target}.");
            Directory.CreateDirectory(parent);
            string staging = Path.Combine(parent, $".{Path.GetFileName(target)}.installing-{Guid.NewGuid():N}");
            Directory.CreateDirectory(staging);
            try
            {
                if (AssetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    ExtractZip(archive, staging);
                }
                else
                {
                    ExtractTarGz(archive, staging);
                }
                string root = staging;
                string[] entries = Directory.GetFileSystemEntries(staging);
                if (entries.Length == 1 && Directory.Exists(entries[0]))
                {
                    root = entries[0];
                }
                string executable = Path.Combine(root, ExecutableName);
                if (!File.Exists(executable))
                {
                    throw new InvalidDataException($"{AssetName} does not contain {ExecutableName} at its top.");
                }
                MakeExecutable(executable);
                if (Directory.Exists(target))
                {
                    Directory.Delete(target); // empty, see above
                }
                Directory.Move(root, target);
            }
            finally
            {
                if (Directory.Exists(staging))
                {
                    Directory.Delete(staging, recursive: true);
                }
            }
        }

        /// <summary>Extracts a zip archive into <paramref name="folder"/>, rejecting paths outside it.</summary>
        /// <param name="archive">The archive.</param>
        /// <param name="folder">An empty folder.</param>
        internal static void ExtractZip(byte[] archive, string folder)
        {
            using ZipArchive zip = new(new MemoryStream(archive), ZipArchiveMode.Read);
            long total = 0;
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                string path = SafePath(folder, entry.FullName);
                if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\"))
                {
                    Directory.CreateDirectory(path);
                    continue;
                }
                total += entry.Length;
                if (total > MaxExtractedBytes)
                {
                    throw new InvalidDataException("The archive is larger than expected when extracted.");
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using Stream input = entry.Open();
                using FileStream output = File.Create(path);
                CopyAtMost(input, output, entry.Length);
            }
        }

        /// <summary>
        /// Extracts a gzip-compressed tar archive into <paramref name="folder"/>. Only files and
        /// folders are supported (links are rejected); paths outside the folder are rejected.
        /// </summary>
        /// <param name="archive">The archive.</param>
        /// <param name="folder">An empty folder.</param>
        internal static void ExtractTarGz(byte[] archive, string folder)
        {
            using GZipStream tar = new(new MemoryStream(archive), CompressionMode.Decompress);
            byte[] header = new byte[512];
            string longName = null;
            long total = 0;
            while (ReadBlock(tar, header))
            {
                if (header.All(b => b == 0))
                {
                    break; // end of archive
                }
                long size = ParseOctal(header, 124, 12);
                char type = (char)header[156];
                string name = longName ?? TarName(header);
                longName = null;
                total += size;
                if (size < 0 || total > MaxExtractedBytes)
                {
                    throw new InvalidDataException("The archive is larger than expected when extracted.");
                }
                switch (type)
                {
                    case 'L': // GNU long name of the next entry
                        longName = Encoding.UTF8.GetString(ReadAtMost(tar, size, "Invalid tar entry.", exact: true))
                                           .TrimEnd('\0');
                        SkipPadding(tar, size);
                        continue;
                    case 'x': // pax headers: no data needed here
                    case 'g':
                        ReadAtMost(tar, size, "Invalid tar entry.", exact: true);
                        SkipPadding(tar, size);
                        continue;
                    case '5':
                        Directory.CreateDirectory(SafePath(folder, name));
                        continue;
                    case '0':
                    case '\0':
                        string path = SafePath(folder, name);
                        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                        using (FileStream output = File.Create(path))
                        {
                            CopyAtMost(tar, output, size, exact: true);
                        }
                        SkipPadding(tar, size);
                        continue;
                    default:
                        throw new InvalidDataException($"The archive contains '{name}' of tar type '{type}' "
                                                       + "(e.g. a link), which is not supported.");
                }
            }
        }

        /// <summary>
        /// The absolute path of the archive entry <paramref name="name"/> inside <paramref name="folder"/>.
        /// </summary>
        /// <param name="folder">The extraction folder.</param>
        /// <param name="name">The entry name from the archive.</param>
        /// <returns>The path.</returns>
        /// <exception cref="InvalidDataException">The entry would lie outside the folder.</exception>
        internal static string SafePath(string folder, string name)
        {
            string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                          + Path.DirectorySeparatorChar;
            string relative = name.Replace('\\', '/').TrimStart('.', '/') == "" ? "" : name.Replace('\\', '/');
            if (relative.StartsWith("/") || Path.IsPathRooted(relative))
            {
                throw new InvalidDataException($"The archive entry '{name}' has an absolute path.");
            }
            string path = Path.GetFullPath(Path.Combine(root, relative));
            if (!(path + Path.DirectorySeparatorChar).StartsWith(root, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"The archive entry '{name}' lies outside the installation folder.");
            }
            return path;
        }

        /// <summary>Sets the executable permission on Linux and macOS; nothing to do on Windows.</summary>
        /// <param name="path">The file.</param>
        private void MakeExecutable(string path)
        {
            if (Platform == OSPlatform.Windows || RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                return;
            }
            using System.Diagnostics.Process chmod = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo("chmod", $"+x \"{path}\"") { UseShellExecute = false });
            chmod?.WaitForExit();
            if (chmod == null || chmod.ExitCode != 0)
            {
                throw new IOException($"Could not make {path} executable.");
            }
        }

        /// <summary>The name of a tar entry (ustar prefix and name).</summary>
        private static string TarName(byte[] header)
        {
            string name = CString(header, 0, 100);
            bool ustar = CString(header, 257, 6).StartsWith("ustar");
            string prefix = ustar ? CString(header, 345, 155) : "";
            return prefix.Length > 0 ? prefix + "/" + name : name;
        }

        /// <summary>A NUL-terminated ASCII/UTF-8 string of a tar header.</summary>
        private static string CString(byte[] buffer, int offset, int length)
        {
            int end = Array.IndexOf(buffer, (byte)0, offset, length);
            return Encoding.UTF8.GetString(buffer, offset, (end < 0 ? offset + length : end) - offset);
        }

        /// <summary>An octal number of a tar header; -1 if it is not one.</summary>
        private static long ParseOctal(byte[] buffer, int offset, int length)
        {
            string text = CString(buffer, offset, length).Trim(' ', '\0');
            if (text.Length == 0)
            {
                return 0;
            }
            long value = 0;
            foreach (char c in text)
            {
                if (c < '0' || c > '7')
                {
                    return -1;
                }
                value = value * 8 + (c - '0');
            }
            return value;
        }

        /// <summary>Reads one 512-byte block; false at the end of the stream.</summary>
        private static bool ReadBlock(Stream stream, byte[] block)
        {
            int read = 0;
            while (read < block.Length)
            {
                int n = stream.Read(block, read, block.Length - read);
                if (n == 0)
                {
                    if (read == 0)
                    {
                        return false;
                    }
                    throw new InvalidDataException("The tar archive ends within a header.");
                }
                read += n;
            }
            return true;
        }

        /// <summary>Skips the padding after <paramref name="size"/> bytes of tar data.</summary>
        private static void SkipPadding(Stream stream, long size)
        {
            long padding = (512 - size % 512) % 512;
            ReadAtMost(stream, padding, "Invalid tar padding.", exact: true);
        }

        /// <summary>
        /// Reads at most <paramref name="limit"/> bytes (exactly that many if <paramref name="exact"/>).
        /// </summary>
        private static byte[] ReadAtMost(Stream stream, long limit, string tooLarge, bool exact = false)
        {
            using MemoryStream buffer = new();
            CopyAtMost(stream, buffer, limit, exact);
            if (!exact && stream.ReadByte() >= 0)
            {
                throw new InvalidDataException(tooLarge);
            }
            return buffer.ToArray();
        }

        /// <summary>
        /// Copies at most <paramref name="limit"/> bytes; with <paramref name="exact"/>, fewer bytes
        /// are an error.
        /// </summary>
        private static void CopyAtMost(Stream input, Stream output, long limit, bool exact = false)
        {
            byte[] buffer = new byte[81920];
            long left = limit;
            while (left > 0)
            {
                int n = input.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                if (n == 0)
                {
                    if (exact)
                    {
                        throw new InvalidDataException("The archive ends too early.");
                    }
                    return;
                }
                output.Write(buffer, 0, n);
                left -= n;
            }
        }
    }
}
