using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using SEE.Graphs;
using UnityEngine;
using UnityEngine.TestTools;
using LspRange = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;
using Range = SEE.Graphs.Range;

namespace SEE.Tools.LSP
{
    // See the comment in LSPImporter.cs: SEE.Tools.LSP hides the class of the LSP edge types.
    using LSP = SEE.Graphs.LSP;
    using Request = FakeLSPHandler.LocationRequest;

    /// <summary>
    /// Tests for <see cref="LSPImporter"/>, run against <see cref="FakeLSPHandler"/> instead of a language server.
    ///
    /// The fixture is a small Python project in a temporary directory:
    /// <code>
    /// src/a.py      class A (lines 0-10)      with methods foo (1-4) and bar (5-10),
    ///               def main (lines 12-18)
    /// src/sub/b.py  class B (lines 0-8)       with method baz (1-8)
    /// src/notes.txt not a Python file, hence ignored
    /// </code>
    /// All line and character numbers in this class are zero-based, as in LSP.
    /// The files only have to exist (the importer counts their lines); their content is irrelevant,
    /// since the symbols come from the fake.
    /// </summary>
    internal class TestLSPImporter
    {
        /// <summary>
        /// Name of the attribute in which the importer stores selection ranges.
        /// </summary>
        private const string SelectionRangeAttribute = "SelectionRange";

        private string projectPath;
        private string aPath;
        private string bPath;
        private FakeLSPHandler handler;

        // The symbols of the fixture.
        private DocumentSymbol foo;
        private DocumentSymbol bar;
        private DocumentSymbol classA;
        private DocumentSymbol main;
        private DocumentSymbol baz;
        private DocumentSymbol classB;

        [SetUp]
        public void SetUp()
        {
            projectPath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "SEE-TestLSPImporter-" + Guid.NewGuid().ToString("N")));
            string src = Path.Combine(projectPath, "src");
            Directory.CreateDirectory(Path.Combine(src, "sub"));
            aPath = Path.Combine(src, "a.py");
            bPath = Path.Combine(src, "sub", "b.py");
            WriteLines(aPath, 20);
            WriteLines(bPath, 10);
            WriteLines(Path.Combine(src, "notes.txt"), 3);

            handler = new FakeLSPHandler(projectPath, LSPServer.Pyright);

            foo = Symbol("foo", SymbolKind.Method, 1, 4, 1, 8);
            bar = Symbol("bar", SymbolKind.Method, 5, 10, 5, 8);
            classA = Symbol("A", SymbolKind.Class, 0, 10, 0, 6, foo, bar);
            main = Symbol("main", SymbolKind.Function, 12, 18, 12, 4);
            handler.AddSymbols(aPath, classA, main);

            baz = Symbol("baz", SymbolKind.Method, 1, 8, 1, 8);
            classB = Symbol("B", SymbolKind.Class, 0, 8, 0, 6, baz);
            handler.AddSymbols(bPath, classB);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(projectPath))
            {
                Directory.Delete(projectPath, recursive: true);
            }
        }

        #region Helpers

        /// <summary>
        /// Creates a file at <paramref name="path"/> with the given number of <paramref name="lines"/>.
        /// </summary>
        private static void WriteLines(string path, int lines)
        {
            File.WriteAllLines(path, Enumerable.Range(1, lines).Select(i => $"# line {i}"));
        }

        /// <summary>
        /// Returns a document symbol spanning the full lines from <paramref name="startLine"/> up to,
        /// but excluding, <paramref name="endLine"/>, whose name starts at the given selection position.
        /// </summary>
        private static DocumentSymbol Symbol(string name, SymbolKind kind, int startLine, int endLine,
                                             int selectionLine, int selectionCharacter,
                                             params DocumentSymbol[] children)
        {
            return new DocumentSymbol
            {
                Name = name,
                Kind = kind,
                Range = new LspRange(startLine, 0, endLine, 0),
                SelectionRange = new LspRange(selectionLine, selectionCharacter, selectionLine, selectionCharacter + name.Length),
                Children = children.Length == 0 ? null : new Container<DocumentSymbol>(children)
            };
        }

        /// <summary>
        /// Returns a location in the document at <paramref name="path"/> on the given <paramref name="line"/>.
        /// </summary>
        private static LocationOrLocationLink At(string path, int line, int startCharacter, int endCharacter)
        {
            return new LocationOrLocationLink(new Location
            {
                Uri = DocumentUri.File(path),
                Range = new LspRange(line, startCharacter, line, endCharacter)
            });
        }

        /// <summary>
        /// Registers a <paramref name="request"/> at the selection start of <paramref name="symbol"/>,
        /// i.e., at the position where the importer asks for it.
        /// </summary>
        private void AddLocations(Request request, string path, DocumentSymbol symbol, params LocationOrLocationLink[] results)
        {
            handler.AddLocations(request, path, symbol.SelectionRange.Start.Line, symbol.SelectionRange.Start.Character, results);
        }

        private static CallHierarchyItem CallItem(string path, DocumentSymbol symbol)
        {
            return new CallHierarchyItem
            {
                Name = symbol.Name,
                Kind = symbol.Kind,
                Uri = DocumentUri.File(path),
                Range = symbol.Range,
                SelectionRange = symbol.SelectionRange
            };
        }

        private static TypeHierarchyItem TypeItem(string path, DocumentSymbol symbol)
        {
            return new TypeHierarchyItem
            {
                Name = symbol.Name,
                Kind = symbol.Kind,
                Uri = DocumentUri.File(path),
                Range = symbol.Range,
                SelectionRange = symbol.SelectionRange
            };
        }

        private static Diagnostic DiagnosticAt(DiagnosticSeverity severity, int line)
        {
            return new Diagnostic
            {
                Severity = severity,
                Range = new LspRange(line, 4, line, 8)
            };
        }

        /// <summary>
        /// Runs the importer on the whole project. Diagnostics are off by default, since otherwise
        /// every test would have to deal with the warning about missing pull diagnostics.
        /// </summary>
        private async UniTask<Graph> ImportAsync(NodeKind nodes = NodeKind.All,
                                                 DiagnosticKind diagnostics = DiagnosticKind.None,
                                                 EdgeKind edges = EdgeKind.All,
                                                 bool avoidSelfReferences = true,
                                                 bool avoidParentReferences = true,
                                                 IList<string> excludedPaths = null,
                                                 Action<float> changePercentage = null,
                                                 CancellationToken token = default)
        {
            Graph graph = new(projectPath, "test");
            LSPImporter importer = new(handler, new List<string> { projectPath }, excludedPaths ?? new List<string>(),
                                       nodes, diagnostics, edges, avoidSelfReferences, avoidParentReferences);
            await importer.LoadAsync(graph, changePercentage, token);
            return graph;
        }

        /// <summary>
        /// Returns the single node with the given <paramref name="sourceName"/> and <paramref name="type"/>.
        /// </summary>
        private static Node Find(Graph graph, string sourceName, NodeKind type)
        {
            return Find(graph, sourceName, type.ToString());
        }

        private static Node Find(Graph graph, string sourceName, string type)
        {
            List<Node> found = graph.Nodes().Where(x => x.SourceName == sourceName && x.Type == type).ToList();
            Assert.AreEqual(1, found.Count, $"Expected exactly one {type} node named {sourceName}.");
            return found[0];
        }

        private static bool Contains(Graph graph, string sourceName)
        {
            return graph.Nodes().Any(x => x.SourceName == sourceName);
        }

        /// <summary>
        /// Returns the edges of the given <paramref name="type"/> as (source, target) pairs of source names.
        /// </summary>
        private static List<(string, string)> EdgesOf(Graph graph, string type)
        {
            return graph.Edges().Where(x => x.Type == type)
                        .Select(x => (x.Source.SourceName, x.Target.SourceName))
                        .OrderBy(x => x).ToList();
        }

        private void AssertAllDocumentsClosed()
        {
            CollectionAssert.IsEmpty(handler.StillOpenDocuments, "Documents left open.");
            CollectionAssert.IsEmpty(handler.OverClosedDocuments, "Documents closed more often than opened.");
        }

        #endregion

        #region Nodes

        [UnityTest]
        public IEnumerator ImportsDirectoriesFilesAndSymbolsAsHierarchy() =>
            UniTask.ToCoroutine(async () =>
            {
                Graph graph = await ImportAsync();

                Node root = Find(graph, Path.GetFileName(projectPath), "Directory");
                Node src = Find(graph, "src", "Directory");
                Node sub = Find(graph, "sub", "Directory");
                Node a = Find(graph, "a.py", NodeKind.File);
                Node b = Find(graph, "b.py", NodeKind.File);
                Node nodeA = Find(graph, "A", NodeKind.Class);
                Node nodeFoo = Find(graph, "foo", NodeKind.Method);
                Node nodeBar = Find(graph, "bar", NodeKind.Method);
                Node nodeMain = Find(graph, "main", NodeKind.Function);
                Node nodeB = Find(graph, "B", NodeKind.Class);
                Node nodeBaz = Find(graph, "baz", NodeKind.Method);

                Assert.IsNull(root.Parent);
                Assert.AreSame(root, src.Parent);
                Assert.AreSame(src, sub.Parent);
                Assert.AreSame(src, a.Parent);
                Assert.AreSame(sub, b.Parent);
                Assert.AreSame(a, nodeA.Parent);
                Assert.AreSame(a, nodeMain.Parent);
                Assert.AreSame(nodeA, nodeFoo.Parent);
                Assert.AreSame(nodeA, nodeBar.Parent);
                Assert.AreSame(b, nodeB.Parent);
                Assert.AreSame(nodeB, nodeBaz.Parent);

                // Nothing else, in particular nothing for notes.txt.
                Assert.AreEqual(11, graph.NodeCount);
                Assert.IsFalse(Contains(graph, "notes.txt"));

                Assert.AreEqual(projectPath, graph.BasePath);
                AssertAllDocumentsClosed();
            });

        [UnityTest]
        public IEnumerator DirectoryNodesAreIdentifiedByRelativePath() =>
            UniTask.ToCoroutine(async () =>
            {
                Graph graph = await ImportAsync();

                // The project's root is named after its directory instead of ".".
                Assert.AreEqual(Path.GetFileName(projectPath), Find(graph, Path.GetFileName(projectPath), "Directory").ID);
                Assert.AreEqual("src/", Find(graph, "src", "Directory").ID);
                Assert.AreEqual(Path.Combine("src", "sub") + "/", Find(graph, "sub", "Directory").ID);
            });

        [UnityTest]
        public IEnumerator SymbolNodesCarrySourceLocation() =>
            UniTask.ToCoroutine(async () =>
            {
                Graph graph = await ImportAsync();

                Node nodeFoo = Find(graph, "foo", NodeKind.Method);
                Assert.AreEqual("A.foo", nodeFoo.ID);
                Assert.AreEqual("a.py", nodeFoo.Filename);
                Assert.AreEqual(Path.GetDirectoryName(aPath), nodeFoo.Directory);
                // SEE is one-based, LSP zero-based.
                Assert.AreEqual(2, nodeFoo.SourceLine);
                Assert.AreEqual(9, nodeFoo.SourceColumn);
                Assert.AreEqual(new Range(2, 5, 1, 1), nodeFoo.SourceRange);
                Assert.AreEqual(new Range(2, 2, 9, 12), nodeFoo.GetRange(SelectionRangeAttribute));
                Assert.AreEqual(3, nodeFoo.GetInt(NumericAttributeNames.LOC.Name()));

                Assert.AreEqual("a.py.A", Find(graph, "A", NodeKind.Class).ID);
            });

        [UnityTest]
        public IEnumerator ExcludedNodeKindsAreSkippedButTheirChildrenKept() =>
            UniTask.ToCoroutine(async () =>
            {
                Graph graph = await ImportAsync(nodes: NodeKind.All & ~NodeKind.Class);

                Assert.IsFalse(Contains(graph, "A"));
                Assert.IsFalse(Contains(graph, "B"));
                // The methods are attached to the files instead of their classes.
                Assert.AreSame(Find(graph, "a.py", NodeKind.File), Find(graph, "foo", NodeKind.Method).Parent);
                Assert.AreSame(Find(graph, "b.py", NodeKind.File), Find(graph, "baz", NodeKind.Method).Parent);
                AssertAllDocumentsClosed();
            });

        [UnityTest]
        public IEnumerator WithoutFileNodesSymbolsHangBelowDirectories() =>
            UniTask.ToCoroutine(async () =>
            {
                Graph graph = await ImportAsync(nodes: NodeKind.All & ~NodeKind.File);

                Assert.IsFalse(graph.Nodes().Any(x => x.Type == NodeKind.File.ToString()));
                Assert.AreSame(Find(graph, "src", "Directory"), Find(graph, "A", NodeKind.Class).Parent);
                Assert.AreSame(Find(graph, "sub", "Directory"), Find(graph, "B", NodeKind.Class).Parent);
            });

        [UnityTest]
        public IEnumerator ExcludedPathPrefixIsSkipped() =>
            UniTask.ToCoroutine(async () =>
            {
                Graph graph = await ImportAsync(excludedPaths: new List<string> { Path.Combine(projectPath, "src", "sub") });

                Assert.IsTrue(Contains(graph, "A"));
                Assert.IsFalse(Contains(graph, "b.py"));
                Assert.IsFalse(Contains(graph, "B"));
                CollectionAssert.DoesNotContain(handler.OpenedDocuments, FakeLSPHandler.Key(bPath));
            });

        [UnityTest]
        public IEnumerator ExcludedPathRegexIsSkipped() =>
            UniTask.ToCoroutine(async () =>
            {
                Graph graph = await ImportAsync(excludedPaths: new List<string> { @"a\.py$" });

                Assert.IsFalse(Contains(graph, "a.py"));
                Assert.IsFalse(Contains(graph, "A"));
                Assert.IsTrue(Contains(graph, "B"));
            });

        [UnityTest]
        public IEnumerator SymbolsWithTheSameNameGetUniqueIDs() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.AddSymbols(aPath, Symbol("main", SymbolKind.Function, 18, 20, 18, 4));

                Graph graph = await ImportAsync();

                List<Node> mains = graph.Nodes().Where(x => x.SourceName == "main").ToList();
                Assert.AreEqual(2, mains.Count);
                Assert.AreNotEqual(mains[0].ID, mains[1].ID);
                Assert.IsTrue(mains.Any(x => x.ID == "a.py.main"));
            });

        [UnityTest]
        public IEnumerator DeprecatedSymbolsAreMarked() =>
            UniTask.ToCoroutine(async () =>
            {
                DocumentSymbol old = new()
                {
                    Name = "old",
                    Kind = SymbolKind.Function,
                    Range = new LspRange(0, 0, 5, 0),
                    SelectionRange = new LspRange(0, 4, 0, 7),
                    Tags = new Container<SymbolTag>(new[] { SymbolTag.Deprecated })
                };
                handler.AddSymbols(bPath, old);

                Graph graph = await ImportAsync();

                Assert.IsTrue(Find(graph, "old", NodeKind.Function).HasToggle("Deprecated"));
                Assert.IsFalse(Find(graph, "baz", NodeKind.Method).HasToggle("Deprecated"));
            });

        [UnityTest]
        public IEnumerator HoverTextIsStoredIfSupported() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.Capabilities.HoverProvider = true;
                handler.AddHover(aPath, 0, 6, new Hover
                {
                    Contents = new MarkedStringsOrMarkupContent(new MarkupContent { Kind = MarkupKind.PlainText, Value = "class A" })
                });

                Graph graph = await ImportAsync();

                Assert.AreEqual("<noparse>class A</noparse>", Find(graph, "A", NodeKind.Class).GetString("HoverText"));
                Assert.IsFalse(Find(graph, "B", NodeKind.Class).TryGetString("HoverText", out _));
            });

        [UnityTest]
        public IEnumerator SymbolInformationIsRejected() =>
            UniTask.ToCoroutine(async () =>
            {
                handler = new FakeLSPHandler(projectPath, LSPServer.Pyright);
                handler.AddSymbolInformation(aPath, new SymbolInformation
                {
                    Name = "A",
                    Kind = SymbolKind.Class,
                    Location = new Location { Uri = DocumentUri.File(aPath), Range = new LspRange(0, 0, 10, 0) }
                });
                LogAssert.Expect(LogType.Error, new Regex("SymbolInformation"));

                Graph graph = await ImportAsync();

                Assert.IsFalse(Contains(graph, "A"));
                AssertAllDocumentsClosed();
            });

        [UnityTest]
        public IEnumerator NoSymbolsIsReportedAsError() =>
            UniTask.ToCoroutine(async () =>
            {
                handler = new FakeLSPHandler(projectPath, LSPServer.Pyright);
                LogAssert.Expect(LogType.Error, new Regex("No relevant nodes found"));

                Graph graph = await ImportAsync();

                // Only directories and files.
                Assert.IsTrue(graph.Nodes().All(x => x.Type is "Directory" or "File"));
            });

        [UnityTest]
        public IEnumerator JavaClassesAreGroupedIntoPackages() =>
            UniTask.ToCoroutine(async () =>
            {
                string javaPath = Path.Combine(projectPath, "com", "example", "Foo.java");
                Directory.CreateDirectory(Path.GetDirectoryName(javaPath));
                WriteLines(javaPath, 10);
                handler = new FakeLSPHandler(projectPath, LSPServer.EclipseJdtls);
                handler.AddSymbols(javaPath, Symbol("Foo", SymbolKind.Class, 0, 9, 0, 13,
                                                    Symbol("run", SymbolKind.Method, 1, 4, 1, 16),
                                                    Symbol("stop", SymbolKind.Method, 4, 8, 4, 16)));

                Graph graph = await ImportAsync();

                Node package = Find(graph, "com.example", NodeKind.Package);
                Node fooClass = Find(graph, "Foo", NodeKind.Class);
                Assert.AreSame(package, fooClass.Parent);
                Assert.AreEqual(2, fooClass.GetInt("Num_Methods"));
            });

        #endregion

        #region Edges

        [UnityTest]
        public IEnumerator ReferencesPointFromUserToUsed() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.Capabilities.ReferencesProvider = true;
                // foo is referenced in main and in baz.
                AddLocations(Request.Reference, aPath, foo, At(aPath, 14, 4, 7), At(bPath, 3, 8, 11));

                Graph graph = await ImportAsync();

                CollectionAssert.AreEqual(new[] { ("baz", "foo"), ("main", "foo") }, EdgesOf(graph, LSP.Reference));
                AssertAllDocumentsClosed();
            });

        [UnityTest]
        public IEnumerator ReferencesNeedTheCapability() =>
            UniTask.ToCoroutine(async () =>
            {
                AddLocations(Request.Reference, aPath, foo, At(aPath, 14, 4, 7));

                Graph graph = await ImportAsync();

                Assert.AreEqual(0, graph.EdgeCount);
            });

        [UnityTest]
        public IEnumerator ExcludedEdgeKindsAreNotRequested() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.Capabilities.ReferencesProvider = true;
                AddLocations(Request.Reference, aPath, foo, At(aPath, 14, 4, 7));

                Graph graph = await ImportAsync(edges: EdgeKind.All & ~EdgeKind.Reference);

                Assert.AreEqual(0, graph.EdgeCount);
            });

        [UnityTest]
        public IEnumerator RepeatedLocationsYieldOneEdge() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.Capabilities.ReferencesProvider = true;
                AddLocations(Request.Reference, aPath, foo, At(aPath, 14, 4, 7), At(aPath, 15, 4, 7));

                Graph graph = await ImportAsync();

                CollectionAssert.AreEqual(new[] { ("main", "foo") }, EdgesOf(graph, LSP.Reference));
            });

        [UnityTest]
        public IEnumerator SelfReferencesAreAvoidedOnRequest() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.Capabilities.ReferencesProvider = true;
                // A recursive call of foo within foo.
                AddLocations(Request.Reference, aPath, foo, At(aPath, 2, 8, 11));

                Graph avoided = await ImportAsync(avoidSelfReferences: true);
                Graph kept = await ImportAsync(avoidSelfReferences: false);

                CollectionAssert.IsEmpty(EdgesOf(avoided, LSP.Reference));
                CollectionAssert.AreEqual(new[] { ("foo", "foo") }, EdgesOf(kept, LSP.Reference));
            });

        [UnityTest]
        public IEnumerator ParentReferencesAreAvoidedOnRequest() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.Capabilities.ReferencesProvider = true;
                // A location in A, but outside of all its methods.
                AddLocations(Request.Reference, aPath, foo, At(aPath, 0, 0, 5));

                Graph avoided = await ImportAsync(avoidParentReferences: true);
                Graph kept = await ImportAsync(avoidParentReferences: false);

                CollectionAssert.IsEmpty(EdgesOf(avoided, LSP.Reference));
                CollectionAssert.AreEqual(new[] { ("A", "foo") }, EdgesOf(kept, LSP.Reference));
            });

        [UnityTest]
        public IEnumerator LocationsOutsideOfAllSymbolsAreIgnored() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.Capabilities.ReferencesProvider = true;
                // Line 11 of a.py lies between A and main; notes.txt is not part of the import.
                AddLocations(Request.Reference, aPath, foo, At(aPath, 11, 0, 3),
                             At(Path.Combine(projectPath, "src", "notes.txt"), 1, 0, 3));

                Graph graph = await ImportAsync();

                Assert.AreEqual(0, graph.EdgeCount);
            });

        [UnityTest]
        public IEnumerator DefinitionLinksPointToTheirTargetAndKeepTheSelectionRange() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.Capabilities.DefinitionProvider = true;
                AddLocations(Request.Definition, bPath, baz, new LocationOrLocationLink(new LocationLink
                {
                    TargetUri = DocumentUri.File(aPath),
                    TargetRange = foo.Range,
                    TargetSelectionRange = foo.SelectionRange
                }));

                Graph graph = await ImportAsync(edges: EdgeKind.Definition);

                Edge edge = graph.Edges().Single();
                Assert.AreEqual(LSP.Definition, edge.Type);
                Assert.AreEqual("baz", edge.Source.SourceName);
                Assert.AreEqual("foo", edge.Target.SourceName);
                Assert.AreEqual(new Range(2, 2, 9, 12), edge.GetRange(SelectionRangeAttribute));
            });

        [UnityTest]
        public IEnumerator DefinitionsAndDeclarationsAreOffByDefault() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.Capabilities.DefinitionProvider = true;
                handler.Capabilities.DeclarationProvider = true;
                AddLocations(Request.Definition, bPath, baz, At(aPath, 2, 8, 11));
                AddLocations(Request.Declaration, bPath, baz, At(aPath, 2, 8, 11));
                Graph graph = new(projectPath, "test");
                LSPImporter importer = new(handler, new List<string> { projectPath }, new List<string>(),
                                           IncludeDiagnostics: DiagnosticKind.None);

                await importer.LoadAsync(graph);

                Assert.AreEqual(0, graph.EdgeCount);
            });

        [UnityTest]
        public IEnumerator DeclarationsPointToTheirTarget() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.Capabilities.DeclarationProvider = true;
                AddLocations(Request.Declaration, bPath, baz, At(aPath, 2, 8, 11));

                Graph graph = await ImportAsync(edges: EdgeKind.Declaration);

                CollectionAssert.AreEqual(new[] { ("baz", "foo") }, EdgesOf(graph, LSP.Declaration));
            });

        [UnityTest]
        public IEnumerator TypeDefinitionsPointToTheType() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.Capabilities.TypeDefinitionProvider = true;
                AddLocations(Request.TypeDefinition, aPath, main, At(bPath, 0, 6, 7));

                Graph graph = await ImportAsync();

                CollectionAssert.AreEqual(new[] { ("main", "B") }, EdgesOf(graph, LSP.OfType));
            });

        [UnityTest]
        public IEnumerator ImplementationsPointToWhatTheyImplement() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.Capabilities.ImplementationProvider = true;
                // baz implements foo.
                AddLocations(Request.Implementation, aPath, foo, At(bPath, 1, 8, 11));

                Graph graph = await ImportAsync();

                CollectionAssert.AreEqual(new[] { ("baz", "foo") }, EdgesOf(graph, LSP.ImplementationOf));
            });

        [UnityTest]
        public IEnumerator OutgoingCallsPointFromCallerToCallee() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.Capabilities.CallHierarchyProvider = true;
                handler.AddOutgoingCalls(CallItem(aPath, main), CallItem(aPath, foo), CallItem(bPath, baz));

                Graph graph = await ImportAsync();

                CollectionAssert.AreEqual(new[] { ("main", "baz"), ("main", "foo") }, EdgesOf(graph, LSP.Call));
                Edge toFoo = graph.Edges().Single(x => x.Target.SourceName == "foo");
                Assert.AreEqual(new Range(2, 2, 9, 12), toFoo.GetRange(SelectionRangeAttribute));
            });

        [UnityTest]
        public IEnumerator CallHierarchyItemsOfOtherSymbolsAreNotSelected() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.Capabilities.CallHierarchyProvider = true;
                // The item prepared at main's position has a range different from main's,
                // so the importer must not attribute its calls to main.
                CallHierarchyItem other = new()
                {
                    Name = main.Name,
                    Kind = main.Kind,
                    Uri = DocumentUri.File(aPath),
                    Range = new LspRange(12, 0, 13, 0),
                    SelectionRange = main.SelectionRange
                };
                handler.AddOutgoingCalls(other, CallItem(aPath, foo));

                Graph graph = await ImportAsync();

                CollectionAssert.IsEmpty(EdgesOf(graph, LSP.Call));
            });

        [UnityTest]
        public IEnumerator SupertypesPointFromSubtypeToSupertype() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.Capabilities.TypeHierarchyProvider = true;
                handler.AddSupertypes(TypeItem(bPath, classB), TypeItem(aPath, classA));

                Graph graph = await ImportAsync();

                CollectionAssert.AreEqual(new[] { ("B", "A") }, EdgesOf(graph, LSP.Extend));
            });

        #endregion

        #region Diagnostics

        [UnityTest]
        public IEnumerator PulledDiagnosticsAreCountedAtTheTightestNode() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.Capabilities.DiagnosticProvider = new DiagnosticsRegistrationOptions.StaticOptions();
                handler.AddPulledDiagnostics(aPath,
                                             DiagnosticAt(DiagnosticSeverity.Error, 2),   // in foo
                                             DiagnosticAt(DiagnosticSeverity.Error, 3),   // in foo
                                             DiagnosticAt(DiagnosticSeverity.Warning, 13), // in main
                                             DiagnosticAt(DiagnosticSeverity.Hint, 6));   // in bar, but not imported

                Graph graph = await ImportAsync(diagnostics: DiagnosticKind.Error | DiagnosticKind.Warning);

                Node nodeFoo = Find(graph, "foo", NodeKind.Method);
                Node nodeMain = Find(graph, "main", NodeKind.Function);
                Node nodeBar = Find(graph, "bar", NodeKind.Method);
                Assert.AreEqual(2, nodeFoo.GetInt(DiagnosticSeverity.Error.Name()));
                Assert.IsFalse(nodeFoo.TryGetInt(DiagnosticSeverity.Warning.Name(), out _));
                Assert.AreEqual(1, nodeMain.GetInt(DiagnosticSeverity.Warning.Name()));
                Assert.IsFalse(nodeBar.TryGetInt(DiagnosticSeverity.Hint.Name(), out _));
            });

        [UnityTest]
        public IEnumerator PublishedDiagnosticsAreUsedWithoutPullSupport() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.PublishDiagnostics(bPath, DiagnosticAt(DiagnosticSeverity.Information, 2));
                LogAssert.Expect(LogType.Warning, new Regex("does not support pull diagnostics"));

                Graph graph = await ImportAsync(diagnostics: DiagnosticKind.All);

                Assert.AreEqual(1, Find(graph, "baz", NodeKind.Method).GetInt(DiagnosticSeverity.Information.Name()));
            });

        #endregion

        #region Progress and cancellation

        [UnityTest]
        public IEnumerator ProgressIncreasesUpToOne() =>
            UniTask.ToCoroutine(async () =>
            {
                handler.Capabilities.ReferencesProvider = true;
                List<float> progress = new();

                await ImportAsync(changePercentage: progress.Add);

                Assert.IsNotEmpty(progress);
                for (int i = 1; i < progress.Count; i++)
                {
                    Assert.GreaterOrEqual(progress[i], progress[i - 1], $"Progress decreased at step {i}.");
                }
                Assert.AreEqual(1f, progress[^1]);
            });

        [UnityTest]
        public IEnumerator CancellationStopsTheImport() =>
            UniTask.ToCoroutine(async () =>
            {
                using CancellationTokenSource cancellation = new();
                cancellation.Cancel();

                try
                {
                    await ImportAsync(token: cancellation.Token);
                    Assert.Fail("The import should have been canceled.");
                }
                catch (OperationCanceledException)
                {
                    // Expected.
                }
                AssertAllDocumentsClosed();
            });

        #endregion
    }

    /// <summary>
    /// Tests for the conversions between the importer's flag enums and their LSP counterparts.
    /// </summary>
    internal class TestLSPImporterKinds
    {
        [Test]
        public void SymbolKindsMapToSingleNodeKinds()
        {
            Assert.AreEqual(NodeKind.File, SymbolKind.File.ToNodeKind());
            Assert.AreEqual(NodeKind.Class, SymbolKind.Class.ToNodeKind());
            Assert.AreEqual(NodeKind.TypeParameter, SymbolKind.TypeParameter.ToNodeKind());
        }

        [Test]
        public void NodeKindsRoundTrip()
        {
            foreach (SymbolKind kind in Enum.GetValues(typeof(SymbolKind)).Cast<SymbolKind>())
            {
                CollectionAssert.AreEqual(new[] { kind }, kind.ToNodeKind().ToSymbolKind(), kind.ToString());
            }
        }

        [Test]
        public void CombinedNodeKindsMapToTheirSymbolKinds()
        {
            CollectionAssert.AreEquivalent(new[] { SymbolKind.Class, SymbolKind.Method },
                                           (NodeKind.Class | NodeKind.Method).ToSymbolKind());
            CollectionAssert.IsEmpty(NodeKind.None.ToSymbolKind());
            CollectionAssert.AreEquivalent(Enum.GetValues(typeof(SymbolKind)), NodeKind.All.ToSymbolKind());
        }

        [Test]
        public void DiagnosticKindsRoundTrip()
        {
            foreach (DiagnosticSeverity severity in Enum.GetValues(typeof(DiagnosticSeverity)).Cast<DiagnosticSeverity>())
            {
                CollectionAssert.AreEqual(new[] { severity }, severity.ToDiagnosticKind().ToDiagnosticSeverity(), severity.ToString());
            }
        }

        [Test]
        public void CombinedDiagnosticKindsMapToTheirSeverities()
        {
            CollectionAssert.AreEquivalent(new[] { DiagnosticSeverity.Error, DiagnosticSeverity.Warning },
                                           (DiagnosticKind.Error | DiagnosticKind.Warning).ToDiagnosticSeverity());
            CollectionAssert.IsEmpty(DiagnosticKind.None.ToDiagnosticSeverity());
        }
    }
}
