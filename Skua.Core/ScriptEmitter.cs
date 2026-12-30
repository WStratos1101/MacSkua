using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using System.Collections.Concurrent;
using System.Text;

namespace Skua.Core;

/// <summary>
/// Turns script source into an assembly file. Everything that needs Roslyn lives here,
/// so a client or SKADI tab that only loads cached/worker-compiled scripts avoids retaining Roslyn in memory.
/// </summary>
internal static class ScriptEmitter
{
    public static readonly CSharpCompilationOptions CompilationOptions = new(
        OutputKind.DynamicallyLinkedLibrary,
        optimizationLevel: OptimizationLevel.Release,
        concurrentBuild: true,
        deterministic: true,
        reportSuppressedDiagnostics: false);

    public static readonly CSharpParseOptions ParseOptions = new(
        LanguageVersion.Latest,
        DocumentationMode.None);

    public static List<PortableExecutableReference> LoadReferences(
        IEnumerable<string> paths,
        ConcurrentDictionary<string, Lazy<PortableExecutableReference>>? loaded = null)
    {
        List<PortableExecutableReference> references = [];
        foreach (string path in paths)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                continue;
            try
            {
                references.Add(loaded is null
                    ? MetadataReference.CreateFromFile(path)
                    : loaded.GetOrAdd(path, file => new(() => MetadataReference.CreateFromFile(file))).Value);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException)
            {
                loaded?.TryRemove(path, out _);
            }
        }
        return references;
    }

    public static string? Emit(string source, string outputPath, bool debug, IEnumerable<PortableExecutableReference> references)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source.Trim(), ParseOptions);

        string fileName = Path.GetFileNameWithoutExtension(outputPath);
        int lastDash = fileName.LastIndexOf('-');
        string assemblyName = lastDash > 0 ? fileName[(lastDash + 1)..] : fileName;

        CSharpCompilation compilation = CSharpCompilation.Create(assemblyName)
            .WithOptions(CompilationOptions)
            .WithReferences(references)
            .AddSyntaxTrees(tree);

        string temporaryPath = $"{outputPath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        EmitResult result;
        try
        {
            using (FileStream codeStream = new(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                result = debug
                    ? compilation.Emit(codeStream, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.Embedded))
                    : compilation.Emit(codeStream);
            }

            if (result.Success)
            {
                File.Move(temporaryPath, outputPath, overwrite: true);
                return null;
            }
        }
        finally
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); } catch { }
        }

        StringBuilder errors = new();
        foreach (Diagnostic diagnostic in result.Diagnostics)
        {
            if (diagnostic.IsWarningAsError || diagnostic.Severity == DiagnosticSeverity.Error)
                errors.AppendLine(diagnostic.ToString());
        }
        return errors.ToString();
    }
}
