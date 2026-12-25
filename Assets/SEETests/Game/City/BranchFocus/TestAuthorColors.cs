using NUnit.Framework;
using SEE.VCS;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SEE.Game.City.BranchFocus
{
    /// <summary>
    /// Tests <see cref="AuthorColors"/>.
    /// </summary>
    internal class TestAuthorColors
    {
        /// <summary>
        /// How people with normal vision and with a missing type of cones see linear colors:
        /// red-blind, green-blind and blue-blind, after Machado et al. (2009).
        /// </summary>
        private static readonly float[][] visions =
        {
            new[] { 1f, 0, 0, 0, 1, 0, 0, 0, 1 },
            new[] { 0.152286f, 1.052583f, -0.204868f, 0.114503f, 0.786281f, 0.099216f, -0.003882f, -0.048116f, 1.051998f },
            new[] { 0.367322f, 0.860646f, -0.227968f, 0.280085f, 0.672501f, 0.047413f, -0.011820f, 0.042940f, 0.968881f },
            new[] { 1.255528f, -0.076749f, -0.178779f, -0.078411f, 0.930809f, 0.147602f, 0.004733f, 0.691367f, 0.303900f }
        };

        /// <summary>
        /// All colors of the palette can be told apart, with any type of color vision.
        /// </summary>
        [Test]
        public void ColorsDifferForEveryone()
        {
            for (int i = 0; i < AuthorColors.Palette.Count; i++)
            {
                for (int j = 0; j < i; j++)
                {
                    foreach (float[] vision in visions)
                    {
                        Assert.That(Difference(AuthorColors.Palette[i], AuthorColors.Palette[j], vision), Is.GreaterThan(18));
                    }
                }
            }
        }

        /// <summary>
        /// No color can be taken for one the city uses for something else.
        /// </summary>
        [Test]
        public void ColorsDifferFromThoseOfTheCity()
        {
            Color[] used = { Color.green, Color.red, Color.blue, Color.white, Color.magenta,
                             new(0.91f, 0.6f, 0.65f), new(0.91f, 0.31f, 0.31f), new(0.06f, 0.1f, 0.2f) };
            foreach (Color color in AuthorColors.Palette)
            {
                foreach (Color other in used)
                {
                    Assert.That(Difference(color, other, visions[0]), Is.GreaterThan(35), $"{color} and {other}");
                }
            }
        }

        /// <summary>
        /// The authors with the most files come first. Those who are the most active in the city
        /// have colors of their own, all others share one.
        /// </summary>
        /// <param name="count">The number of authors.</param>
        [Test]
        public void MostActiveAuthorsComeFirst([Values(0, 1, 6, 30)] int count)
        {
            // Author i has changed i files.
            List<string> authors = new();
            Dictionary<string, IReadOnlyList<string>> authorsByFile = new();
            for (int i = 1; i <= count; i++)
            {
                authors.Add($"Author {i} <{i}@example.org>");
            }
            for (int file = 1; file <= count; file++)
            {
                authorsByFile[$"{file}.cs"] = authors.Skip(file - 1).ToList();
            }

            IReadOnlyList<AuthorColors.Entry> entries
                = AuthorColors.Of(Summary(authors, authorsByFile),
                                  AuthorColors.Ranks(authorsByFile.Values.Select(names => string.Join(',', names))));

            Assert.That(entries.Count, Is.EqualTo(count));
            for (int i = 0; i < count; i++)
            {
                Assert.That(entries[i].Author, Does.StartWith($"Author {count - i}<"));
                Assert.That(entries[i].Files, Is.EqualTo(count - i));
                Assert.That(entries[i].Color, Is.EqualTo(i < AuthorColors.Palette.Count ? AuthorColors.Palette[i] : AuthorColors.Others));
            }
        }

        /// <summary>
        /// Without a summary, there are no authors.
        /// </summary>
        [Test]
        public void NoSummaryHasNoAuthors()
        {
            Assert.That(AuthorColors.Of(null, new Dictionary<string, int>()), Is.Empty);
        }

        /// <summary>
        /// Authors are ranked by the number of their files in the whole city, then by name,
        /// whatever the order of the files.
        /// </summary>
        [Test]
        public void RankFollowsFilesThenName()
        {
            string[] files = { Person("Zoe"), $"{Person("Zoe")},{Person("Ben")}", $"{Person("Anna")},{Person("Cem")}", Person("Cem") };
            foreach (IEnumerable<string> order in new[] { files, files.Reverse() })
            {
                IReadOnlyDictionary<string, int> ranks = AuthorColors.Ranks(order);
                Assert.That(ranks.OrderBy(rank => rank.Value).Select(rank => rank.Key[..3]),
                            Is.EqualTo(new[] { "Cem", "Zoe", "Ann", "Ben" }));
                Assert.That(ranks.Values, Is.EquivalentTo(Enumerable.Range(0, 4)));
            }
        }

        /// <summary>
        /// An author has the same color for every branch, no matter how many files they have changed
        /// there and who else has.
        /// </summary>
        [Test]
        public void ColorIsTheSameForEveryBranch()
        {
            IReadOnlyDictionary<string, int> ranks = City(20);
            Dictionary<string, Color> first = ColorsOf(ranks, 0, 1, 4);
            Dictionary<string, Color> second = ColorsOf(ranks, 4, 3, 1);

            Assert.That(first[Name(0)], Is.EqualTo(AuthorColors.Palette[0]));
            Assert.That(first[Name(1)], Is.EqualTo(AuthorColors.Palette[1]));
            Assert.That(first[Name(4)], Is.EqualTo(AuthorColors.Palette[4]));
            Assert.That(second[Name(1)], Is.EqualTo(first[Name(1)]));
            Assert.That(second[Name(4)], Is.EqualTo(first[Name(4)]));
            // The rank exceeds the palette.
            Assert.That(ColorsOf(ranks, 13)[Name(13)], Is.EqualTo(AuthorColors.Palette[13 % 6]));
        }

        /// <summary>
        /// If two authors of a branch prefer the same color, the one with the better rank keeps it, and the
        /// other one gets the first color nobody there prefers.
        /// </summary>
        [Test]
        public void BetterRankKeepsTheColor()
        {
            // 1, 7 and 13 prefer the same color; 0 and 2 theirs.
            Dictionary<string, Color> colors = ColorsOf(City(20), 13, 7, 1, 0, 2);

            Assert.That(colors[Name(0)], Is.EqualTo(AuthorColors.Palette[0]));
            Assert.That(colors[Name(1)], Is.EqualTo(AuthorColors.Palette[1]));
            Assert.That(colors[Name(2)], Is.EqualTo(AuthorColors.Palette[2]));
            Assert.That(colors[Name(7)], Is.EqualTo(AuthorColors.Palette[3]));
            Assert.That(colors[Name(13)], Is.EqualTo(AuthorColors.Palette[4]));
        }

        /// <summary>
        /// No two authors of a branch have the same color as long as the palette suffices, also if
        /// some of them are missing in the city; from then on, the others are gray.
        /// </summary>
        [Test]
        public void ColorsOfABranchDiffer()
        {
            UnityEngine.Random.InitState(1);
            for (int round = 0; round < 200; round++)
            {
                int[] numbers = Enumerable.Range(0, 30).OrderBy(_ => UnityEngine.Random.value).Take(1 + round % 9).ToArray();
                Dictionary<string, Color> colors = ColorsOf(City(20), numbers);
                List<Color> own = colors.Values.Where(color => color != AuthorColors.Others).ToList();
                Assert.That(own.Distinct().Count(), Is.EqualTo(own.Count));
                Assert.That(own.Count, Is.EqualTo(Mathf.Min(numbers.Length, AuthorColors.Palette.Count)));
                Assert.That(ColorsOf(City(20), numbers.Reverse().ToArray()), Is.EquivalentTo(colors));
            }
        }

        /// <summary>
        /// An author as the city names them.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>The author.</returns>
        private static string Person(string name) => $"{name}<{name}@example.org>";

        /// <summary>
        /// The author with the given number.
        /// </summary>
        /// <param name="number">The number.</param>
        /// <returns>The author.</returns>
        private static string Name(int number) => Person($"Author {number:D2}");

        /// <summary>
        /// The ranks in a city where every author has the rank of their number.
        /// </summary>
        /// <param name="count">The number of authors.</param>
        /// <returns>The ranks.</returns>
        private static IReadOnlyDictionary<string, int> City(int count)
        {
            return Enumerable.Range(0, count).ToDictionary(Name, number => number);
        }

        /// <summary>
        /// The colors for a branch, whose first author has changed the most files there.
        /// </summary>
        /// <param name="ranks">The ranks in the city.</param>
        /// <param name="numbers">The numbers of the authors.</param>
        /// <returns>The colors by author.</returns>
        private static Dictionary<string, Color> ColorsOf(IReadOnlyDictionary<string, int> ranks, params int[] numbers)
        {
            List<string> authors = numbers.Select(Name).ToList();
            Dictionary<string, IReadOnlyList<string>> authorsByFile = new();
            for (int file = 1; file <= authors.Count; file++)
            {
                authorsByFile[$"{file}.cs"] = authors.Take(file).ToList();
            }
            return AuthorColors.Of(Summary(authors, authorsByFile), ranks).ToDictionary(entry => entry.Author, entry => entry.Color);
        }

        /// <summary>
        /// The summary of a branch.
        /// </summary>
        /// <param name="authors">Its authors.</param>
        /// <param name="authorsByFile">The authors of its files.</param>
        /// <returns>The summary.</returns>
        private static BranchSummary Summary(IReadOnlyList<string> authors, Dictionary<string, IReadOnlyList<string>> authorsByFile)
        {
            return new BranchSummary("origin/x", "1", "origin/master", "2", isDefault: false, aheadBy: 1, behindBy: 0,
                                     authorsByFile.Keys.ToList(), authorsByFile.Count, linesAdded: 1, linesDeleted: 0, authors,
                                     authorsByFile, fromCache: false, TimeSpan.Zero);
        }

        /// <summary>
        /// How different two colors look: their distance in the color space CIELAB.
        /// </summary>
        /// <param name="left">The one color.</param>
        /// <param name="right">The other color.</param>
        /// <param name="vision">One of <see cref="visions"/>.</param>
        /// <returns>The difference; from about 10 on, two colors are clearly different.</returns>
        private static float Difference(Color left, Color right, float[] vision)
        {
            return Vector3.Distance(Lab(left.linear, vision), Lab(right.linear, vision));
        }

        /// <summary>
        /// A color in CIELAB.
        /// </summary>
        /// <param name="linear">The linear color.</param>
        /// <param name="vision">One of <see cref="visions"/>.</param>
        /// <returns>The lightness and the two components of the color.</returns>
        private static Vector3 Lab(Color linear, float[] vision)
        {
            float r = Mathf.Clamp01(vision[0] * linear.r + vision[1] * linear.g + vision[2] * linear.b);
            float g = Mathf.Clamp01(vision[3] * linear.r + vision[4] * linear.g + vision[5] * linear.b);
            float b = Mathf.Clamp01(vision[6] * linear.r + vision[7] * linear.g + vision[8] * linear.b);
            float x = Root((0.4124f * r + 0.3576f * g + 0.1805f * b) / 0.95047f);
            float y = Root(0.2126f * r + 0.7152f * g + 0.0722f * b);
            float z = Root((0.0193f * r + 0.1192f * g + 0.9505f * b) / 1.08883f);
            return new Vector3(116 * y - 16, 500 * (x - y), 200 * (y - z));

            static float Root(float value) => value > 0.008856f ? Mathf.Pow(value, 1f / 3) : 7.787f * value + 16f / 116;
        }
    }
}
