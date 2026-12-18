using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using NUnit.Framework;

namespace SEE.UI.DebugAdapterProtocol
{
    /// <summary>
    /// Unit tests for <see cref="DebugAdapterPackage"/>: choosing the package, checking the hash and
    /// extracting archives safely. They build small archives in memory; only
    /// <see cref="DownloadOfThePinnedReleaseHasTheExpectedHash"/> uses the network and is explicit.
    /// </summary>
    internal class TestDebugAdapterPackage
    {
        /// <summary>A temporary folder that is deleted after each test.</summary>
        private string folder;

        /// <summary>The installation folder inside <see cref="folder"/>.</summary>
        private string target;

        /// <summary>A package for the platform the tests run on, whose archive is a zip.</summary>
        private static readonly DebugAdapterPackage zipPackage =
            new(OSPlatform.Windows, Architecture.X64, "test.zip", "unused", "tool.exe");

        /// <summary>Like <see cref="zipPackage"/>, with a tar.gz archive.</summary>
        private static readonly DebugAdapterPackage tarPackage =
            new(OSPlatform.Windows, Architecture.X64, "test.tar.gz", "unused", "tool.exe");

        /// <summary>
        /// Creates the temporary folder. Its name is short, so that the paths of
        /// <see cref="TarLongNamesAreSupported"/> stay below Windows' limit of 260 characters.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(Path.GetTempPath(), "SEE-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(folder);
            target = Path.Combine(folder, "Adapters", "netcoredbg");
        }

        /// <summary>Deletes the temporary folder.</summary>
        [TearDown]
        public void TearDown()
        {
            Directory.Delete(folder, recursive: true);
        }

        /// <summary>Every supported platform has a pinned asset of the pinned version with a SHA256 hash.</summary>
        [Test]
        public void PackagesArePinned()
        {
            Assert.IsTrue(DebugAdapterPackage.TryFor(OSPlatform.Windows, Architecture.X64, out DebugAdapterPackage windows, out _));
            Assert.AreEqual("https://github.com/Samsung/netcoredbg/releases/download/3.2.0-1092/netcoredbg-win64.zip", windows.Url);
            Assert.AreEqual("netcoredbg.exe", windows.ExecutableName);
            foreach (DebugAdapterPackage package in DebugAdapterPackage.Packages)
            {
                StringAssert.IsMatch("^[0-9a-f]{64}$", package.Sha256);
                StringAssert.Contains(DebugAdapterPackage.Version, package.Url);
            }
            Assert.IsFalse(DebugAdapterPackage.TryFor(OSPlatform.OSX, Architecture.X64, out _, out string problem));
            StringAssert.Contains("no package", problem);
        }

        /// <summary>A download whose hash differs is rejected.</summary>
        [Test]
        public void WrongHashIsRejected()
        {
            byte[] data = Encoding.UTF8.GetBytes("not netcoredbg");
            DebugAdapterPackage package = new(OSPlatform.Windows, Architecture.X64, "x.zip",
                                              DebugAdapterPackage.HashOf(Encoding.UTF8.GetBytes("netcoredbg")), "x.exe");
            Assert.Throws<InvalidDataException>(() => package.Verify(data));
            DebugAdapterPackage matching = new(OSPlatform.Windows, Architecture.X64, "x.zip",
                                               DebugAdapterPackage.HashOf(data).ToUpperInvariant(), "x.exe");
            Assert.DoesNotThrow(() => matching.Verify(data));
        }

        /// <summary>The single top folder of the zip becomes the adapter folder.</summary>
        [Test]
        public void ZipWithTopFolderIsInstalled()
        {
            zipPackage.Extract(Zip(("netcoredbg/tool.exe", "exe"), ("netcoredbg/lib/a.dll", "dll")), target);
            Assert.AreEqual("exe", File.ReadAllText(Path.Combine(target, "tool.exe")));
            Assert.IsTrue(File.Exists(Path.Combine(target, "lib", "a.dll")));
            Assert.AreEqual(1, Directory.GetFileSystemEntries(Path.GetDirectoryName(target)).Length,
                            "the staging folder is removed");
        }

        /// <summary>The single top folder of the tar.gz becomes the adapter folder.</summary>
        [Test]
        public void TarGzWithTopFolderIsInstalled()
        {
            tarPackage.Extract(TarGz(("netcoredbg/", '5', ""), ("netcoredbg/tool.exe", '0', "exe"),
                                     ("netcoredbg/lib/a.dll", '0', "dll")), target);
            Assert.AreEqual("exe", File.ReadAllText(Path.Combine(target, "tool.exe")));
            Assert.AreEqual("dll", File.ReadAllText(Path.Combine(target, "lib", "a.dll")));
        }

        /// <summary>
        /// A long name (GNU 'L' entry) is used for the next entry. The name has more than the 100
        /// characters a plain tar header holds, but keeps the extracted path (temporary folder,
        /// staging folder, name) below 260 characters, which Windows does not exceed by default.
        /// </summary>
        [Test]
        public void TarLongNamesAreSupported()
        {
            string longName = "netcoredbg/" + new string('d', 90) + "/b.dll";
            tarPackage.Extract(TarGz(("././@LongLink", 'L', longName + "\0"), ("ignored", '0', "content"),
                                     ("netcoredbg/tool.exe", '0', "exe")), target);
            Assert.IsTrue(longName.Length > 100, "the name must need a long-name entry");
            Assert.AreEqual("content", File.ReadAllText(Path.Combine(target, new string('d', 90), "b.dll")));
        }

        /// <summary>Entries outside the folder, absolute entries and links are rejected; nothing is installed.</summary>
        [Test]
        public void UnsafeArchivesAreRejected()
        {
            Assert.Throws<InvalidDataException>(() => zipPackage.Extract(Zip(("../evil.txt", "x"), ("tool.exe", "exe")), target));
            Assert.IsFalse(File.Exists(Path.Combine(folder, "Adapters", "evil.txt")));
            Assert.Throws<InvalidDataException>(() => tarPackage.Extract(TarGz(("/etc/evil", '0', "x")), target));
            Assert.Throws<InvalidDataException>(() => tarPackage.Extract(TarGz(("tool.exe", '2', "")), target));
            Assert.IsFalse(Directory.Exists(target));
            Assert.AreEqual(0, Directory.GetFileSystemEntries(Path.Combine(folder, "Adapters")).Length,
                            "no staging folder is left behind");
        }

        /// <summary>An archive without the executable is rejected.</summary>
        [Test]
        public void ArchiveWithoutExecutableIsRejected()
        {
            Assert.Throws<InvalidDataException>(() => zipPackage.Extract(Zip(("netcoredbg/other.exe", "x")), target));
            Assert.IsFalse(Directory.Exists(target));
        }

        /// <summary>An existing, non-empty adapter folder is never overwritten.</summary>
        [Test]
        public void ExistingFolderIsKept()
        {
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "mine.txt"), "keep");
            Assert.Throws<IOException>(() => zipPackage.Extract(Zip(("netcoredbg/tool.exe", "exe")), target));
            Assert.AreEqual("keep", File.ReadAllText(Path.Combine(target, "mine.txt")));
        }

        /// <summary>Downloads the pinned package of this platform and checks its hash (needs the network).</summary>
        [Test, Explicit("Downloads netcoredbg from GitHub.")]
        public void DownloadOfThePinnedReleaseHasTheExpectedHash()
        {
            Assert.IsTrue(DebugAdapterPackage.TryForCurrentPlatform(out DebugAdapterPackage package, out string problem), problem);
            package.Verify(package.Download());
        }

        /// <summary>A zip archive with the given text files.</summary>
        private static byte[] Zip(params (string name, string content)[] files)
        {
            using MemoryStream stream = new();
            using (ZipArchive zip = new(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach ((string name, string content) in files)
                {
                    using StreamWriter writer = new(zip.CreateEntry(name).Open());
                    writer.Write(content);
                }
            }
            return stream.ToArray();
        }

        /// <summary>A gzip-compressed tar archive (ustar) with the given entries.</summary>
        private static byte[] TarGz(params (string name, char type, string content)[] entries)
        {
            using MemoryStream stream = new();
            using (GZipStream gzip = new(stream, CompressionMode.Compress, leaveOpen: true))
            {
                foreach ((string name, char type, string content) in entries)
                {
                    byte[] data = Encoding.UTF8.GetBytes(content);
                    byte[] header = new byte[512];
                    byte[] nameBytes = Encoding.UTF8.GetBytes(name);
                    Array.Copy(nameBytes, header, Math.Min(100, nameBytes.Length));
                    Octal(header, 100, 8, 420);
                    Octal(header, 124, 12, data.Length);
                    header[156] = (byte)type;
                    Encoding.ASCII.GetBytes("ustar\0").CopyTo(header, 257);
                    for (int i = 148; i < 156; i++)
                    {
                        header[i] = (byte)' ';
                    }
                    int sum = 0;
                    foreach (byte b in header)
                    {
                        sum += b;
                    }
                    Octal(header, 148, 7, sum);
                    gzip.Write(header, 0, header.Length);
                    gzip.Write(data, 0, data.Length);
                    gzip.Write(new byte[(512 - data.Length % 512) % 512], 0, (512 - data.Length % 512) % 512);
                }
                gzip.Write(new byte[1024], 0, 1024);
            }
            return stream.ToArray();
        }

        /// <summary>Writes <paramref name="value"/> as a NUL-terminated octal number.</summary>
        private static void Octal(byte[] header, int offset, int length, long value)
        {
            byte[] text = Encoding.ASCII.GetBytes(Convert.ToString(value, 8).PadLeft(length - 1, '0') + "\0");
            Array.Copy(text, 0, header, offset, length);
        }
    }
}
