using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server.Capabilities;

namespace SEE.Tools.LSP
{
    /// <summary>
    /// The part of <see cref="LSPHandler"/> that <see cref="LSPImporter"/> depends on.
    ///
    /// This interface exists so that the importer can be run against something other than
    /// a real language server process, most notably a fake in the tests.
    /// </summary>
    public interface ILSPHandler
    {
        /// <summary>
        /// The language server to be used.
        /// </summary>
        LSPServer Server { get; }

        /// <summary>
        /// The path to the project to be analyzed.
        /// </summary>
        string ProjectPath { get; }

        /// <summary>
        /// The capabilities of the language server.
        /// </summary>
        IServerCapabilities ServerCapabilities { get; }

        /// <summary>
        /// The maximum time to wait for a response from the language server.
        /// </summary>
        TimeSpan TimeoutSpan { get; }

        /// <summary>
        /// Opens the document at the given <paramref name="path"/> in the language server.
        /// </summary>
        /// <param name="path">The path to the document.</param>
        /// <returns>The contents of the document as known to the language server.</returns>
        /// <seealso cref="LSPHandler.OpenDocument"/>
        string OpenDocument(string path);

        /// <summary>
        /// Closes the document at the given <paramref name="path"/> in the language server.
        /// </summary>
        /// <param name="path">The path to the document.</param>
        /// <seealso cref="LSPHandler.CloseDocument"/>
        void CloseDocument(string path);

        /// <summary>
        /// Retrieves the symbols in the document at the given <paramref name="path"/>.
        /// </summary>
        /// <param name="path">The path to the document.</param>
        /// <returns>An asynchronous enumerable that emits the symbols in the document.</returns>
        /// <seealso cref="LSPHandler.DocumentSymbols"/>
        IUniTaskAsyncEnumerable<SymbolInformationOrDocumentSymbol> DocumentSymbols(string path);

        /// <summary>
        /// Retrieves hover information for the document at the given <paramref name="path"/> at the given
        /// <paramref name="line"/> and <paramref name="character"/>.
        /// </summary>
        /// <param name="path">The path to the document.</param>
        /// <param name="line">The line number in the document.</param>
        /// <param name="character">The column in the line.</param>
        /// <returns>The hover information for the document at the given position.</returns>
        /// <seealso cref="LSPHandler.HoverAsync"/>
        UniTask<Hover> HoverAsync(string path, int line, int character = 0);

        /// <summary>
        /// Requests diagnostics for the document at the given <paramref name="path"/>.
        /// </summary>
        /// <param name="path">The path to the document.</param>
        /// <returns>The diagnostics for the document at the given path,
        /// or null if the diagnostics are unchanged/unavailable.</returns>
        /// <seealso cref="LSPHandler.PullDocumentDiagnosticsAsync"/>
        UniTask<IEnumerable<Diagnostic>> PullDocumentDiagnosticsAsync(string path);

        /// <summary>
        /// Retrieves the unhandled diagnostics that have been published by the language server.
        /// </summary>
        /// <returns>An enumerable of the unhandled published diagnostics.</returns>
        /// <seealso cref="LSPHandler.GetUnhandledPublishedDiagnostics"/>
        IEnumerable<PublishDiagnosticsParams> GetUnhandledPublishedDiagnostics();

        /// <summary>
        /// Retrieves all references to the symbol in the document with the given <paramref name="path"/> at the given
        /// <paramref name="line"/> and <paramref name="character"/>.
        /// </summary>
        /// <param name="path">The path to the document.</param>
        /// <param name="line">The line number in the document.</param>
        /// <param name="character">The column in the line.</param>
        /// <param name="includeDeclaration">Whether to include the declaration of the symbol in the results.</param>
        /// <returns>An asynchronous enumerable that emits the locations of the references to the symbol.</returns>
        /// <seealso cref="LSPHandler.References"/>
        IUniTaskAsyncEnumerable<LocationOrLocationLink> References(string path, int line, int character = 0, bool includeDeclaration = false);

        /// <summary>
        /// Retrieves the type definition belonging to the symbol in the document with the given
        /// <paramref name="path"/> at the given <paramref name="line"/> and <paramref name="character"/>.
        /// </summary>
        /// <param name="path">The path to the document.</param>
        /// <param name="line">The line number in the document.</param>
        /// <param name="character">The column in the line.</param>
        /// <returns>An asynchronous enumerable that emits the location of the type definition of the symbol.</returns>
        /// <seealso cref="LSPHandler.TypeDefinition"/>
        IUniTaskAsyncEnumerable<LocationOrLocationLink> TypeDefinition(string path, int line, int character = 0);

        /// <summary>
        /// Retrieves the declaration of the symbol in the document with the given <paramref name="path"/> at the given
        /// <paramref name="line"/> and <paramref name="character"/>.
        /// </summary>
        /// <param name="path">The path to the document.</param>
        /// <param name="line">The line number in the document.</param>
        /// <param name="character">The column in the line.</param>
        /// <returns>An asynchronous enumerable that emits the location of the declaration of the symbol.</returns>
        /// <seealso cref="LSPHandler.Declaration"/>
        IUniTaskAsyncEnumerable<LocationOrLocationLink> Declaration(string path, int line, int character = 0);

        /// <summary>
        /// Retrieves the definition of the symbol in the document with the given <paramref name="path"/> at the given
        /// <paramref name="line"/> and <paramref name="character"/>.
        /// </summary>
        /// <param name="path">The path to the document.</param>
        /// <param name="line">The line number in the document.</param>
        /// <param name="character">The column in the line.</param>
        /// <returns>An asynchronous enumerable that emits the location of the definition of the symbol.</returns>
        /// <seealso cref="LSPHandler.Definition"/>
        IUniTaskAsyncEnumerable<LocationOrLocationLink> Definition(string path, int line, int character = 0);

        /// <summary>
        /// Retrieves the implementation of the function or method in the document with the given
        /// <paramref name="path"/> at the given <paramref name="line"/> and <paramref name="character"/>.
        /// </summary>
        /// <param name="path">The path to the document.</param>
        /// <param name="line">The line number in the document.</param>
        /// <param name="character">The column in the line.</param>
        /// <returns>An asynchronous enumerable that emits the location of the implementation of the symbol.</returns>
        /// <seealso cref="LSPHandler.Implementation"/>
        IUniTaskAsyncEnumerable<LocationOrLocationLink> Implementation(string path, int line, int character = 0);

        /// <summary>
        /// Retrieves all outgoing calls for the symbol in the document with the given <paramref name="path"/> at the given
        /// <paramref name="line"/> and <paramref name="character"/>.
        /// </summary>
        /// <param name="selectItems">A function that should return true for the desired symbols to select
        /// the outgoing calls for.</param>
        /// <param name="path">The path to the document.</param>
        /// <param name="line">The line number in the document.</param>
        /// <param name="character">The column in the line.</param>
        /// <returns>An asynchronous enumerable that emits the <see cref="CallHierarchyItem"/>s of the outgoing calls.</returns>
        /// <seealso cref="LSPHandler.OutgoingCalls"/>
        IUniTaskAsyncEnumerable<CallHierarchyItem> OutgoingCalls(Func<CallHierarchyItem, bool> selectItems,
                                                                 string path, int line, int character = 0);

        /// <summary>
        /// Retrieves all supertypes for the symbol in the document with the given <paramref name="path"/> at the given
        /// <paramref name="line"/> and <paramref name="character"/>.
        /// </summary>
        /// <param name="selectItems">A function that should return true for the desired symbols to select
        /// the supertypes for.</param>
        /// <param name="path">The path to the document.</param>
        /// <param name="line">The line number in the document.</param>
        /// <param name="character">The column in the line.</param>
        /// <returns>An asynchronous enumerable that emits the <see cref="TypeHierarchyItem"/>s of the supertypes.</returns>
        /// <seealso cref="LSPHandler.Supertypes"/>
        IUniTaskAsyncEnumerable<TypeHierarchyItem> Supertypes(Func<TypeHierarchyItem, bool> selectItems,
                                                              string path, int line, int character = 0);
    }
}
