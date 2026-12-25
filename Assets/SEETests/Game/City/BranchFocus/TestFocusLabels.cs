using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SEE.Game.City.BranchFocus
{
    /// <summary>
    /// Tests which names are shown in the focus view and where: <see cref="LabelChoice"/>
    /// and <see cref="LabelPlacement"/>.
    /// </summary>
    internal class TestFocusLabels
    {
        /// <summary>
        /// The screen in pixels.
        /// </summary>
        private static readonly Rect screen = new(0, 0, 1920, 1080);

        /// <summary>
        /// The duration of a frame in seconds.
        /// </summary>
        private const float frame = 0.02f;

        /// <summary>
        /// Conflicting files come first, then all others, each with the most changed ones first.
        /// </summary>
        [Test]
        public void ConflictsAreNamedFirst()
        {
            Dictionary<string, int> lines = new();
            for (int i = 0; i < 30; i++)
            {
                lines[$"src/{i}.cs"] = i;
            }
            HashSet<string> conflicts = Enumerable.Range(0, 12).Select(i => $"src/{i}.cs").ToHashSet();

            IReadOnlyList<LabelChoice.Choice> choices = LabelChoice.Choose(lines.Keys, conflicts.Contains, file => lines[file]);

            Assert.That(choices.Count, Is.EqualTo(30));
            Assert.That(choices.Take(12).All(choice => choice.IsConflicting && conflicts.Contains(choice.Path)), Is.True);
            Assert.That(choices[0].Text, Is.EqualTo("11.cs"));
            Assert.That(choices.Skip(12).Select(choice => choice.Text),
                        Is.EqualTo(Enumerable.Range(0, 18).Select(i => $"{29 - i}.cs")));
        }

        /// <summary>
        /// Files of the same name are told apart by as many directories as needed.
        /// </summary>
        [Test]
        public void SameNamesAreToldApart()
        {
            string[] files = { "a/x/Node.cs", "b/x/Node.cs", "b/y/Node.cs", "c/Graph.cs", "Node.cs" };

            Assert.That(files.Select(file => LabelChoice.ShortName(file, files)),
                        Is.EqualTo(new[] { "a/x/Node.cs", "b/x/Node.cs", "y/Node.cs", "Graph.cs", "Node.cs" }));
        }

        /// <summary>
        /// While the camera circles around many buildings, no name overlaps another one or
        /// the window, and none flickers or jumps to another side.
        /// </summary>
        [Test]
        public void NamesNeitherOverlapNorFlicker()
        {
            Rect window = new(0, 100, 500, 900);
            Random.InitState(1);
            List<Vector2> places = new();
            List<LabelPlacement.Label> labels = new();
            for (int i = 0; i < 40; i++)
            {
                places.Add(350 * Random.insideUnitCircle);
                labels.Add(new LabelPlacement.Label { Size = new Vector2(Random.Range(60, 220), 24), IsVisible = true,
                                                       Kind = LabelPlacement.Kind.Conflict });
            }
            LabelPlacement placement = new();
            float[] hiddenSince = Enumerable.Repeat(-10f, labels.Count).ToArray();
            int changes = 0;
            int shown = 0;
            const int frames = 1000;
            for (int step = 0; step < frames; step++)
            {
                float angle = 2 * Mathf.PI * step / frames;
                List<(bool IsShown, Vector2 Shift)> before = labels.Select(label => (label.IsShown, label.Center - label.Anchor)).ToList();
                for (int i = 0; i < labels.Count; i++)
                {
                    Vector2 place = places[i];
                    labels[i].Anchor = new Vector2(1200 + place.x * Mathf.Cos(angle) - place.y * Mathf.Sin(angle),
                                                   500 + 0.6f * (place.x * Mathf.Sin(angle) + place.y * Mathf.Cos(angle)));
                }
                placement.Update(labels, new[] { window }, screen, frame);

                List<LabelPlacement.Label> visible = labels.Where(label => label.IsShown).ToList();
                shown += visible.Count;
                for (int i = 0; i < visible.Count; i++)
                {
                    Assert.That(visible[i].Place(0).Overlaps(window), Is.False);
                    for (int j = 0; j < i; j++)
                    {
                        Assert.That(visible[i].Place(0).Overlaps(visible[j].Place(0)), Is.False);
                    }
                }
                for (int i = 0; i < labels.Count; i++)
                {
                    if (before[i].IsShown && labels[i].IsShown)
                    {
                        Assert.That(Vector2.Distance(before[i].Shift, labels[i].Center - labels[i].Anchor), Is.LessThan(0.01f));
                    }
                    if (before[i].IsShown && !labels[i].IsShown)
                    {
                        hiddenSince[i] = step * frame;
                        changes++;
                    }
                    if (!before[i].IsShown && labels[i].IsShown)
                    {
                        Assert.That(step * frame - hiddenSince[i], Is.GreaterThan(LabelPlacement.Delay - 2 * frame));
                    }
                }
            }
            Assert.That(shown / frames, Is.GreaterThan(10));
            Assert.That(changes, Is.GreaterThan(0));
        }

        /// <summary>
        /// Of names at the same place, the most important ones are shown: one above, one below. The name of what the mouse points
        /// at is shown at once.
        /// </summary>
        [Test]
        public void ImportantNamesWin()
        {
            LabelPlacement.Label[] labels = new LabelPlacement.Label[10];
            for (int i = 0; i < labels.Length; i++)
            {
                labels[i] = new LabelPlacement.Label { Size = new Vector2(200, 24), IsVisible = i > 0, Anchor = new Vector2(900, 500),
                                                       Kind = i == 0 ? LabelPlacement.Kind.Hovered : LabelPlacement.Kind.Conflict };
            }
            LabelPlacement placement = new();
            for (int i = 0; i < 50; i++)
            {
                placement.Update(labels, new Rect[0], screen, frame);
            }
            Assert.That(labels.Select(label => label.IsShown), Is.EqualTo(Enumerable.Range(0, 10).Select(i => i is 1 or 2)));

            labels[0].IsVisible = true;
            placement.Update(labels, new Rect[0], screen, frame);
            Assert.That(labels[0].IsShown, Is.True);
        }

        /// <summary>
        /// The names of three authors whose spheres are close together, one of them with a long name, are
        /// always shown and cover neither one another nor a sphere nor the window, wherever the
        /// spheres are on the screen. The names of files do not cover a sphere, either.
        /// </summary>
        /// <param name="spacing">The distance between the spheres in pixels.</param>
        [Test]
        public void EveryAuthorIsNamed([Values(50, 90, 200)] float spacing)
        {
            const float radius = 20;
            Rect window = new(0, 30, 576, 1020);
            float[] widths = { 120, 260, 150 };
            List<LabelPlacement.Label> labels = new();
            foreach (float width in widths)
            {
                labels.Add(new LabelPlacement.Label { Kind = LabelPlacement.Kind.Author, Size = new Vector2(width, 28), Radius = radius });
            }
            for (int i = 0; i < 40; i++)
            {
                labels.Add(new LabelPlacement.Label { Kind = i < 20 ? LabelPlacement.Kind.Conflict : LabelPlacement.Kind.Other,
                                                       Size = new Vector2(140, 28) });
            }
            LabelPlacement placement = new();
            for (float y = -10; y <= 1090; y += 25)
            {
                for (float x = 560; x <= 1930; x += 5)
                {
                    for (int i = 0; i < labels.Count; i++)
                    {
                        labels[i].IsVisible = true;
                        labels[i].Anchor = i < 3 ? new Vector2(x + i * spacing, y) : new Vector2(x + i % 8 * 40, y - i / 8 * 30);
                    }
                    placement.Update(labels, new[] { window }, screen, frame);

                    List<LabelPlacement.Label> authors = labels.Take(3).Where(label => label.Sphere.Overlaps(screen) && !IsWithin(label.Sphere, window)).ToList();
                    List<LabelPlacement.Label> named = labels.Where(label => label.IsShown).ToList();
                    Assert.That(named.Take(authors.Count), Is.EqualTo(authors), $"Spheres at {x}, {y}");
                    foreach (LabelPlacement.Label author in authors)
                    {
                        Vector2 shift = author.Center - author.Anchor;
                        Assert.That(Mathf.Abs(shift.x), Is.LessThanOrEqualTo(author.Size.x + radius), $"Spheres at {x}, {y}");
                        // At most two rows further up or one below.
                        Assert.That(Mathf.Abs(shift.y), Is.LessThan(radius + 4 * author.Size.y), $"Spheres at {x}, {y}");
                    }
                    foreach (LabelPlacement.Label label in named)
                    {
                        Assert.That(authors.Any(author => author.Sphere.Overlaps(label.Place(0))), Is.False, $"Spheres at {x}, {y}");
                        Assert.That(label.Place(0).Overlaps(window), Is.False, $"Spheres at {x}, {y}");
                        Assert.That(IsWithin(label.Place(0), screen), Is.True, $"Spheres at {x}, {y}");
                        Assert.That(named.Any(other => other != label && other.Place(0).Overlaps(label.Place(0))), Is.False, $"Spheres at {x}, {y}");
                    }
                }
            }

            static bool IsWithin(Rect inner, Rect outer)
            {
                return inner.xMin >= outer.xMin && inner.xMax <= outer.xMax && inner.yMin >= outer.yMin && inner.yMax <= outer.yMax;
            }
        }

        /// <summary>
        /// The name of an author is right above the sphere if there is space.
        /// </summary>
        [Test]
        public void NameIsRightAboveTheSphere()
        {
            LabelPlacement.Label[] labels = Enumerable.Range(0, 3).Select(i => new LabelPlacement.Label
            {
                Kind = LabelPlacement.Kind.Author, Size = new Vector2(200, 28), Radius = 20, IsVisible = true,
                Anchor = new Vector2(900 + 300 * i, 800)
            }).ToArray();
            new LabelPlacement().Update(labels, new[] { new Rect(0, 30, 576, 1020) }, screen, frame);
            foreach (LabelPlacement.Label label in labels)
            {
                Assert.That(label.Center.x, Is.EqualTo(label.Anchor.x));
                Assert.That(label.Place(0).yMin - label.Sphere.yMax, Is.InRange(0, 10));
            }
        }

        /// <summary>
        /// The names of files without a conflict are not chosen on the way to the city, but those shown
        /// may stay when the view is left.
        /// </summary>
        [Test]
        public void NamesAreChosenOnArrival()
        {
            List<LabelPlacement.Label> labels = ManyFiles(0, out _);
            LabelPlacement placement = new() { IsSettled = false };
            Update();
            Assert.That(labels.Count(label => label.IsShown), Is.EqualTo(0));
            placement.IsSettled = true;
            Update();
            int shown = labels.Count(label => label.IsShown);
            Assert.That(shown, Is.EqualTo(LabelPlacement.MaximalCount));
            placement.IsSettled = false;
            Update();
            Assert.That(labels.Count(label => label.IsShown), Is.EqualTo(shown));

            void Update()
            {
                for (int i = 0; i < 50; i++)
                {
                    placement.Update(labels, new Rect[0], screen, frame);
                }
            }
        }

        /// <summary>
        /// The name of an author stays where it is while the spheres move slightly.
        /// </summary>
        [Test]
        public void NamesOfAuthorsDoNotJump()
        {
            LabelPlacement.Label[] labels = Enumerable.Range(0, 3).Select(_ => new LabelPlacement.Label
                { Kind = LabelPlacement.Kind.Author, Size = new Vector2(200, 28), Radius = 20 }).ToArray();
            LabelPlacement placement = new();
            Vector2[] before = new Vector2[3];
            for (int step = 0; step < 200; step++)
            {
                for (int i = 0; i < 3; i++)
                {
                    labels[i].IsVisible = true;
                    // Now with, now without space beside one another.
                    labels[i].Anchor = new Vector2(900 + i * (200 + (step % 4 - 2)), 800);
                }
                placement.Update(labels, new Rect[0], screen, frame);
                for (int i = 0; i < 3; i++)
                {
                    if (step > 4)
                    {
                        Assert.That(labels[i].Center.y, Is.EqualTo(before[i].y), $"Name {i} in step {step}");
                    }
                    before[i] = labels[i].Center;
                }
            }
        }

        /// <summary>
        /// Files without space make way for the next ones: even if the most important of 145 files are all
        /// at the same place, as many files are named as may be.
        /// </summary>
        /// <param name="conflicts">How many of the files are conflicting.</param>
        [Test]
        public void NextFilesFillTheSpace([Values(0, 5, 60)] int conflicts)
        {
            List<LabelPlacement.Label> labels = ManyFiles(conflicts, out _);
            LabelPlacement placement = new();
            for (int i = 0; i < 100; i++)
            {
                placement.Update(labels, new Rect[0], screen, frame);
            }
            int shown = labels.Count(label => label.IsShown);
            int shownConflicts = labels.Take(conflicts).Count(label => label.IsShown);
            Assert.That(shownConflicts, Is.GreaterThan(conflicts == 0 ? -1 : 0));
            // A conflicting file that finds space only later on comes on top.
            int maximum = Mathf.Max(LabelPlacement.MaximalCount, shownConflicts + LabelPlacement.MinimalOthers);
            Assert.That(shown, Is.InRange(maximum, maximum + shownConflicts));
            // The first one has won the place where the others are, too.
            Assert.That(labels[0].IsShown, Is.True);
        }

        /// <summary>
        /// While the camera circles slowly around 145 files, the number of names stays the same as far as possible, and
        /// names change rarely.
        /// </summary>
        [Test]
        public void ManyNamesAreStable()
        {
            List<LabelPlacement.Label> labels = ManyFiles(5, out List<Vector2> places);
            LabelPlacement placement = new();
            int hidden = 0;
            // 10 degrees per second for 18 seconds.
            for (int step = 0; step < 1000; step++)
            {
                float angle = Mathf.Max(step - 100, 0) * 0.2f * Mathf.Deg2Rad;
                for (int i = 0; i < labels.Count; i++)
                {
                    Vector2 place = places[i];
                    labels[i].Anchor = new Vector2(960 + place.x * Mathf.Cos(angle) - place.y * Mathf.Sin(angle),
                                                   540 + 0.6f * (place.x * Mathf.Sin(angle) + place.y * Mathf.Cos(angle)));
                }
                List<LabelPlacement.Label> before = labels.Where(label => label.IsShown).ToList();
                placement.Update(labels, new Rect[0], screen, frame);
                hidden += before.Count(label => !label.IsShown);
                if (step > 50)
                {
                    Assert.That(labels.Count(label => label.IsShown), Is.GreaterThan(LabelPlacement.MaximalCount - 7));
                }
            }
            // Of 20 names, on average one disappears per second at most.
            Assert.That(hidden, Is.InRange(1, 20));
        }

        /// <summary>
        /// The name of a building the mouse points at comes back at once, and no other takes
        /// its turn meanwhile.
        /// </summary>
        [Test]
        public void HoveringDoesNotChangeOtherNames()
        {
            List<LabelPlacement.Label> labels = ManyFiles(0, out _);
            labels.Insert(0, new LabelPlacement.Label { Kind = LabelPlacement.Kind.Hovered, Size = new Vector2(120, 28) });
            LabelPlacement placement = new();
            Update();
            List<LabelPlacement.Label> before = labels.Where(label => label.IsShown).ToList();

            labels[0].IsVisible = true;
            labels[0].Anchor = before[5].Anchor;
            before[5].IsReplaced = true;
            Update();
            Assert.That(labels.Where(label => label.IsShown), Is.EquivalentTo(before.Append(labels[0])));

            labels[0].IsVisible = false;
            before[5].IsReplaced = false;
            Update();
            Assert.That(labels.Where(label => label.IsShown), Is.EquivalentTo(before));

            void Update()
            {
                for (int i = 0; i < 50; i++)
                {
                    placement.Update(labels, new Rect[0], screen, frame);
                }
            }
        }

        /// <summary>
        /// The names of 145 files, the first 15 of which are at the same place.
        /// </summary>
        /// <param name="conflicts">How many of them, starting with the first, are conflicting.</param>
        /// <param name="places">The places relative to the center of the city.</param>
        /// <returns>The names.</returns>
        private static List<LabelPlacement.Label> ManyFiles(int conflicts, out List<Vector2> places)
        {
            Random.InitState(3);
            places = new List<Vector2>();
            List<LabelPlacement.Label> labels = new();
            for (int i = 0; i < 145; i++)
            {
                Vector2 place = i < 15 ? new Vector2(100 + i % 5, 50 + i / 5) : 700 * Random.insideUnitCircle;
                places.Add(place);
                labels.Add(new LabelPlacement.Label
                {
                    Kind = i < conflicts ? LabelPlacement.Kind.Conflict : LabelPlacement.Kind.Other,
                    Size = new Vector2(Random.Range(80, 220), 28),
                    IsVisible = true,
                    Anchor = new Vector2(960 + place.x, 540 + 0.6f * place.y)
                });
            }
            return labels;
        }
    }
}
