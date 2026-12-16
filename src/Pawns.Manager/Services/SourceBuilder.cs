// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace Pawns.Manager.Services;

/// <summary>Builds a mod from its source files against the player's own game, so a .cs file works without the .NET SDK.</summary>
static class SourceBuilder
{
    /// <summary>The same usings a new C# project has, as in the starter project.</summary>
    const string Usings = "global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq; "
        + "global using System.Net.Http; global using System.Threading; global using System.Threading.Tasks;";

    public static byte[] Build(Game game, string name, IReadOnlyList<(string Name, string Text)> sources)
    {
        string loader = Path.Combine(AppContext.BaseDirectory, "loader");
        var references = Directory.GetFiles(game.Injector.DataDir, "*.dll")
            .Concat(new[] { Path.Combine(loader, "Pawns.Loader.dll"), Path.Combine(loader, "0Harmony.dll") })
            .Where(IsDotNet).Select(path => MetadataReference.CreateFromFile(path));

        var language = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest);
        var code = sources.Append(("Usings.cs", Usings))
            .Select(s => CSharpSyntaxTree.ParseText(SourceText.From(s.Item2, Encoding.UTF8), language, s.Item1));
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release,
            allowUnsafe: true, nullableContextOptions: NullableContextOptions.Annotations, deterministic: true);

        using var dll = new MemoryStream();
        var result = CSharpCompilation.Create(name, code, references, options)
            .Emit(dll, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.Embedded));
        if (result.Success) return dll.ToArray();

        var errors = result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).OrderBy(d => d.Location.SourceSpan.Start).ToList();
        throw new InvalidDataException("The code has errors, so it can't be built. Send this to whoever made it:\n\n"
            + string.Join("\n", errors.Take(6).Select(e => $"{e.Location.GetLineSpan().Path}, line {e.Location.GetLineSpan().StartLinePosition.Line + 1}: {e.GetMessage()}"))
            + (errors.Count > 6 ? $"\nand {errors.Count - 6} more" : ""));
    }

    static bool IsDotNet(string path)
    {
        try { AssemblyName.GetAssemblyName(path); return true; }
        catch { return false; }   // a library of the system, not of .NET
    }
}
