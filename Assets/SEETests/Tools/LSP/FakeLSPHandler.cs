using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using Cysharp.Threading.Tasks.Linq;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server.Capabilities;

namespace SEE.Tools.LSP
{
    /// <summary>
    /// A stand-in for <see cref="LSPHandler"/> that answers the requests of <see cref="LSPImporter"/>
    /// from canned data instead of a language server process.
    ///
    /// Tests register the answers with the <c>Add...</c> methods. Position-based requests are
    /// looked up by the document and the exact position that is queried; an unregistered request
    /// is answered with nothing, as a language server would for a position without a symbol.
    /// </summary>
    internal class FakeLSPHandler : ILSPHandler
    {
        /// <summary>
        /// The kinds of requests that answer with locations.
        /// </summary>
        public enum LocationRequest
        {
            Definition,
            Declaration,
            TypeDefinition,
            Implementation,
            Reference
        }

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="projectPath">The path to the project to be analyzed.</param>
        /// <param name="server">The language server to pretend to be. Only its file extensions matter,
        /// as well as whether it is <see cref="LSPServer.EclipseJdtls"/>.</param>
        public FakeLSPHandler(string projectPath, LSPServer server)
        {
            ProjectPath = projectPath;
            Server = server;
        }

        /// <inheritdoc/>
        public LSPServer Server { get; set; }

        /// <inheritdoc/>
        public string ProjectPath { get; set; }

        /// <summary>
        /// The capabilities the fake claims to have. Tests switch individual features on and off here.
        /// By default, nothing but document symbols is supported.
        /// </summary>
        public ServerCapabilities Capabilities { get; } = new()
        {
            DocumentSymbolProvider = true
        };

        /// <inheritdoc/>
        IServerCapabilities ILSPHandler.ServerCapabilities => Capabilities;

        /// <summary>
        /// The time the importer waits for published diagnostics. Zero, so that tests do not wait.
        /// </summary>
        public TimeSpan TimeoutSpan { get; set; } = TimeSpan.Zero;

        /// <summary>
        /// How often each document is currently open, by normalized path.
        /// </summary>
        private readonly Dictionary<string, int> openCount = new();

        /// <summary>
        /// The normalized paths of all documents in the order they were opened, including repetitions.
        /// </summary>
        public List<string> OpenedDocuments { get; } = new();

        /// <summary>
        /// The normalized paths of all documents that are still open.
        /// </summary>
        public IEnumerable<string> StillOpenDocuments => openCount.Where(x => x.Value > 0).Select(x => x.Key);

        /// <summary>
        /// The normalized paths of all documents that were closed more often than opened.
        /// </summary>
        public List<string> OverClosedDocuments { get; } = new();

        // The registered answers. Documents are identified by their normalized path (see Key),
        // positions by zero-based line and character.

        /// <summary>The symbols of each document.</summary>
        private readonly Dictionary<string, List<SymbolInformationOrDocumentSymbol>> symbols = new();

        /// <summary>The answers to location requests, by request and position.</summary>
        private readonly Dictionary<(LocationRequest, string, int, int), List<LocationOrLocationLink>> locations = new();

        /// <summary>The hover information, by position.</summary>
        private readonly Dictionary<(string, int, int), Hover> hovers = new();

        /// <summary>The diagnostics a pull request returns, by document.</summary>
        private readonly Dictionary<string, List<Diagnostic>> pulledDiagnostics = new();

        /// <summary>The diagnostics the server has published, but the importer has not handled yet.</summary>
        private readonly Queue<PublishDiagnosticsParams> publishedDiagnostics = new();

        /// <summary>The call hierarchy items prepared at a position, each with the items it calls.</summary>
        private readonly Dictionary<(string, int, int), List<(CallHierarchyItem item, List<CallHierarchyItem> callees)>> calls = new();

        /// <summary>The type hierarchy items prepared at a position, each with its supertypes.</summary>
        private readonly Dictionary<(string, int, int), List<(TypeHierarchyItem item, List<TypeHierarchyItem> supertypes)>> supertypes = new();

        /// <summary>
        /// Returns the key under which the document at <paramref name="path"/> is stored.
        /// The importer passes the same document in different spellings (e.g., with mixed
        /// separators on Windows), so all of them have to map to the same key.
        /// </summary>
        /// <param name="path">The path of a document.</param>
        /// <returns>The normalized path.</returns>
        public static string Key(string path)
        {
            string full = Path.GetFullPath(path);
            return Path.DirectorySeparatorChar == '\\' ? full.ToLowerInvariant() : full;
        }

        /// <summary>
        /// Returns the key under which the document at <paramref name="uri"/> is stored.
        /// </summary>
        /// <param name="uri">The URI of a local document.</param>
        /// <returns>The normalized path.</returns>
        private static string Key(DocumentUri uri) => Key(uri.GetFileSystemPath());

        #region Registration

        /// <summary>
        /// Registers the hierarchic <paramref name="documentSymbols"/> of the document at <paramref name="path"/>.
        /// </summary>
        public void AddSymbols(string path, params DocumentSymbol[] documentSymbols)
        {
            GetOrAdd(symbols, Key(path)).AddRange(documentSymbols.Select(x => new SymbolInformationOrDocumentSymbol(x)));
        }

        /// <summary>
        /// Registers flat (deprecated) <paramref name="symbolInformation"/> for the document at <paramref name="path"/>.
        /// </summary>
        public void AddSymbolInformation(string path, params SymbolInformation[] symbolInformation)
        {
            GetOrAdd(symbols, Key(path)).AddRange(symbolInformation.Select(x => new SymbolInformationOrDocumentSymbol(x)));
        }

        /// <summary>
        /// Registers the <paramref name="results"/> of a <paramref name="request"/> at the given
        /// <paramref name="line"/> and <paramref name="character"/> (both zero-based, as in LSP)
        /// of the document at <paramref name="path"/>.
        /// </summary>
        public void AddLocations(LocationRequest request, string path, int line, int character,
                                 params LocationOrLocationLink[] results)
        {
            GetOrAdd(locations, (request, Key(path), line, character)).AddRange(results);
        }

        /// <summary>
        /// Registers the <paramref name="hover"/> at the given position of the document at <paramref name="path"/>.
        /// </summary>
        public void AddHover(string path, int line, int character, Hover hover)
        {
            hovers[(Key(path), line, character)] = hover;
        }

        /// <summary>
        /// Registers the <paramref name="diagnostics"/> that a pull request for the document at
        /// <paramref name="path"/> returns. Only queried if <see cref="ServerCapabilities.DiagnosticProvider"/>
        /// is set in <see cref="Capabilities"/>.
        /// </summary>
        public void AddPulledDiagnostics(string path, params Diagnostic[] diagnostics)
        {
            GetOrAdd(pulledDiagnostics, Key(path)).AddRange(diagnostics);
        }

        /// <summary>
        /// Pretends that the server has published the <paramref name="diagnostics"/> for the document at
        /// <paramref name="path"/>.
        /// </summary>
        public void PublishDiagnostics(string path, params Diagnostic[] diagnostics)
        {
            publishedDiagnostics.Enqueue(new PublishDiagnosticsParams
            {
                Uri = DocumentUri.File(Path.GetFullPath(path)),
                Diagnostics = new Container<Diagnostic>(diagnostics)
            });
        }

        /// <summary>
        /// Registers that <paramref name="item"/> calls the <paramref name="callees"/>.
        /// The item is prepared at the start of its selection range, which is where the importer asks.
        /// </summary>
        public void AddOutgoingCalls(CallHierarchyItem item, params CallHierarchyItem[] callees)
        {
            (string, int, int) key = (Key(item.Uri), item.SelectionRange.Start.Line, item.SelectionRange.Start.Character);
            GetOrAdd(calls, key).Add((item, callees.ToList()));
        }

        /// <summary>
        /// Registers that <paramref name="item"/> has the given <paramref name="itemSupertypes"/>.
        /// The item is prepared at the start of its selection range, which is where the importer asks.
        /// </summary>
        public void AddSupertypes(TypeHierarchyItem item, params TypeHierarchyItem[] itemSupertypes)
        {
            (string, int, int) key = (Key(item.Uri), item.SelectionRange.Start.Line, item.SelectionRange.Start.Character);
            GetOrAdd(supertypes, key).Add((item, itemSupertypes.ToList()));
        }

        private static List<V> GetOrAdd<K, V>(IDictionary<K, List<V>> dictionary, K key)
        {
            if (!dictionary.TryGetValue(key, out List<V> list))
            {
                list = new List<V>();
                dictionary[key] = list;
            }
            return list;
        }

        #endregion

        #region ILSPHandler

        /// <inheritdoc/>
        public string OpenDocument(string path)
        {
            string key = Key(path);
            OpenedDocuments.Add(key);
            openCount[key] = openCount.GetValueOrDefault(key) + 1;
            return File.ReadAllText(path);
        }

        /// <inheritdoc/>
        public void CloseDocument(string path)
        {
            string key = Key(path);
            if (openCount.GetValueOrDefault(key) == 0)
            {
                OverClosedDocuments.Add(key);
                return;
            }
            openCount[key]--;
        }

        /// <inheritdoc/>
        public IUniTaskAsyncEnumerable<SymbolInformationOrDocumentSymbol> DocumentSymbols(string path)
        {
            return Answer(symbols, Key(path));
        }

        /// <inheritdoc/>
        public UniTask<Hover> HoverAsync(string path, int line, int character = 0)
        {
            return UniTask.FromResult(hovers.GetValueOrDefault((Key(path), line, character)));
        }

        /// <inheritdoc/>
        public UniTask<IEnumerable<Diagnostic>> PullDocumentDiagnosticsAsync(string path)
        {
            // Like the real handler, null means that there is nothing (new) for this document.
            return UniTask.FromResult<IEnumerable<Diagnostic>>(pulledDiagnostics.GetValueOrDefault(Key(path)));
        }

        /// <inheritdoc/>
        public IEnumerable<PublishDiagnosticsParams> GetUnhandledPublishedDiagnostics()
        {
            while (publishedDiagnostics.Count > 0)
            {
                yield return publishedDiagnostics.Dequeue();
            }
        }

        /// <inheritdoc/>
        public IUniTaskAsyncEnumerable<LocationOrLocationLink> References(string path, int line, int character = 0,
                                                                         bool includeDeclaration = false)
        {
            return Answer(locations, (LocationRequest.Reference, Key(path), line, character));
        }

        /// <inheritdoc/>
        public IUniTaskAsyncEnumerable<LocationOrLocationLink> TypeDefinition(string path, int line, int character = 0)
        {
            return Answer(locations, (LocationRequest.TypeDefinition, Key(path), line, character));
        }

        /// <inheritdoc/>
        public IUniTaskAsyncEnumerable<LocationOrLocationLink> Declaration(string path, int line, int character = 0)
        {
            return Answer(locations, (LocationRequest.Declaration, Key(path), line, character));
        }

        /// <inheritdoc/>
        public IUniTaskAsyncEnumerable<LocationOrLocationLink> Definition(string path, int line, int character = 0)
        {
            return Answer(locations, (LocationRequest.Definition, Key(path), line, character));
        }

        /// <inheritdoc/>
        public IUniTaskAsyncEnumerable<LocationOrLocationLink> Implementation(string path, int line, int character = 0)
        {
            return Answer(locations, (LocationRequest.Implementation, Key(path), line, character));
        }

        /// <inheritdoc/>
        public IUniTaskAsyncEnumerable<CallHierarchyItem> OutgoingCalls(Func<CallHierarchyItem, bool> selectItems,
                                                                        string path, int line, int character = 0)
        {
            // As in the real handler: prepare the items at the position, keep the selected ones,
            // and return what each of them calls.
            return Lookup(calls, (Key(path), line, character))
                        .Where(x => selectItems(x.item))
                        .SelectMany(x => x.callees)
                        .ToUniTaskAsyncEnumerable();
        }

        /// <inheritdoc/>
        public IUniTaskAsyncEnumerable<TypeHierarchyItem> Supertypes(Func<TypeHierarchyItem, bool> selectItems,
                                                                     string path, int line, int character = 0)
        {
            return Lookup(supertypes, (Key(path), line, character))
                             .Where(x => selectItems(x.item))
                             .SelectMany(x => x.supertypes)
                             .ToUniTaskAsyncEnumerable();
        }

        private static IUniTaskAsyncEnumerable<V> Answer<K, V>(IDictionary<K, List<V>> dictionary, K key)
        {
            return Lookup(dictionary, key).ToUniTaskAsyncEnumerable();
        }

        private static List<V> Lookup<K, V>(IDictionary<K, List<V>> dictionary, K key)
        {
            // A copy, so that the importer does not observe later registrations.
            return dictionary.TryGetValue(key, out List<V> list) ? list.ToList() : new List<V>();
        }

        #endregion
    }
}
