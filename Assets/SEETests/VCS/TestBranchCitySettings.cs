using NUnit.Framework;
using SEE.Game.City;
using SEE.Utils;
using System.IO;
using System.Linq;
using UnityEngine;

namespace SEE.VCS
{
    /// <summary>
    /// Tests that the settings of the trial merges of a <see cref="BranchCity"/> are
    /// saved and restored.
    /// </summary>
    internal class TestBranchCitySettings
    {
        /// <summary>
        /// The label of <see cref="BranchCity.ShowMergedBranches"/> in a configuration file.
        /// </summary>
        private const string label = "ShowMergedBranches";

        /// <summary>
        /// The configuration file of the current test.
        /// </summary>
        private string filename;

        /// <summary>
        /// The city whose configuration is saved.
        /// </summary>
        private BranchCity saved;

        /// <summary>
        /// The city whose configuration is loaded.
        /// </summary>
        private BranchCity loaded;

        /// <summary>
        /// Creates the two cities, with their default values.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            filename = Path.GetTempFileName();
            saved = new GameObject("saved").AddComponent<BranchCity>();
            loaded = new GameObject("loaded").AddComponent<BranchCity>();
        }

        /// <summary>
        /// Destroys the cities and deletes the file.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Destroyer.Destroy(saved.gameObject);
            Destroyer.Destroy(loaded.gameObject);
            FileIO.DeleteIfExists(filename);
        }

        /// <summary>
        /// Merged branches are left out by default; the setting is saved and restored.
        /// </summary>
        [Test]
        public void ShowMergedBranchesIsSavedAndRestored()
        {
            Assert.That(saved.ShowMergedBranches, Is.False);
            saved.ShowMergedBranches = true;
            saved.Save(filename);
            loaded.Load(filename);
            Assert.That(loaded.ShowMergedBranches, Is.True);

            saved.ShowMergedBranches = false;
            saved.Save(filename);
            loaded.Load(filename);
            Assert.That(loaded.ShowMergedBranches, Is.False);
        }

        /// <summary>
        /// A configuration file written before the setting existed is loaded without an
        /// error, merged branches being left out; the other settings are restored.
        /// </summary>
        [Test]
        public void ConfigurationWithoutTheKeyIsLoaded()
        {
            saved.ActiveBranchDays = 77;
            saved.EnableTrialMerge = false;
            saved.Save(filename);
            string[] lines = File.ReadAllLines(filename);
            string[] formerLines = lines.Where(line => !line.Contains(label)).ToArray();
            Assert.That(formerLines.Length, Is.EqualTo(lines.Length - 1), "The key must have been there.");
            File.WriteAllLines(filename, formerLines);

            loaded.Load(filename);

            Assert.That(loaded.ShowMergedBranches, Is.False);
            Assert.That(loaded.ActiveBranchDays, Is.EqualTo(77));
            Assert.That(loaded.EnableTrialMerge, Is.False);
        }
    }
}
