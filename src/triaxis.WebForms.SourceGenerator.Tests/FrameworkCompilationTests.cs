using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using triaxis.WebForms.SourceGenerator.Emit;
using triaxis.WebForms.SourceGenerator.Model;
using triaxis.WebForms.SourceGenerator.Parsing;

namespace triaxis.WebForms.SourceGenerator.Tests;

/// <summary>
/// Compiles generated frames against real net48 metadata rather than the
/// hand-written System.Web stubs the other tests use. Stubs only prove the
/// generator emits the text we expected; these prove the framework accepts it.
/// <c>Async="true"</c> shipped broken (CS0535: Page implements
/// IHttpAsyncHandler explicitly, so re-declaring the interface leaves both
/// members unimplemented) precisely because nothing here existed.
/// </summary>
public class FrameworkCompilationTests
{
    [Fact]
    public void Async_page_frame_compiles_against_System_Web()
    {
        string frame = EmitFrame(
            "<%@ Page Async=\"true\" AsyncTimeout=\"45\" Inherits=\"System.Web.UI.Page\" %>\r\n");

        AssertCompiles(frame);
        Assert.Contains("AsyncTimeout = global::System.TimeSpan.FromSeconds(45D);", frame);
    }

    [Fact]
    public void Synchronous_page_frame_compiles_against_System_Web()
    {
        AssertCompiles(EmitFrame("<%@ Page Inherits=\"System.Web.UI.Page\" %>\r\n"));
    }

    [Theory]
    [InlineData("<%@ Import Namespace=\"Row=B.Row\" %><%= Row.OnlyB %>", "")]
    [InlineData("<%= Row.OnlyB %>", "<add namespace=\"Row=B.Row\" />")]
    [InlineData("<%@ Import Namespace=\"Sub=B.Nested\" %><%= Sub.Thing.Value %>", "")]
    [InlineData("<%= Sub.Thing.Value %>", "<add namespace=\"Sub=B.Nested\" />")]
    public void Aliased_import_compiles_alongside_same_named_class(string markup, string configNamespaces)
    {
        Assert.Empty(CompilePage(markup, "<add namespace=\"A\" />" + configNamespaces));
    }

    [Theory]
    [InlineData("<%@ Import Namespace=\"Row=No.Such.Row\" %>", "")]
    [InlineData("", "<add namespace=\"Row=No.Such.Row\" />")]
    public void Alias_with_unknown_target_is_reported_by_the_compiler(string markup, string configNamespaces)
    {
        string error = Assert.Single(CompilePage(markup, configNamespaces));
        Assert.Contains("CS0246", error);
        Assert.Contains("'No'", error);
    }

    private static string[] CompilePage(string markup, string configNamespaces)
    {
        const string rows =
            "namespace A { public class Row { } }\n" +
            "namespace B { public class Row { public const string OnlyB = \"b\"; } }\n" +
            "namespace B.Nested { public class Thing { public const string Value = \"t\"; } }\n";

        GeneratorDriverTests
            .CreateDefaultAspxDriver(
                "<%@ Page Inherits=\"System.Web.UI.Page\" %>" + markup,
                $"<configuration><system.web><pages><namespaces>{configNamespaces}</namespaces></pages></system.web></configuration>")
            .RunGeneratorsAndUpdateCompilation(CreateCompilation(rows), out Compilation compilation, out _);

        Assert.Contains(compilation.SyntaxTrees, t => t.FilePath.EndsWith("default_aspx.g.cs"));
        return Errors(compilation);
    }

    private static string EmitFrame(string markup)
    {
        MarkupDirective directive = MarkupParserDriver
            .Parse("Default.aspx", new StringReader(markup)).Directive!;
        return PageFrameEmitter.Emit(directive, "/Default.aspx");
    }

    private static void AssertCompiles(string frame) => Assert.Empty(Errors(CreateCompilation(frame)));

    private static CSharpCompilation CreateCompilation(string source)
    {
        // The frame references ASP._global_asax (emitted separately) and calls
        // InitializeCulture, which is protected on Page — supply the first and
        // let the second compile from inside the generated subclass.
        const string companions =
            "namespace ASP { public class _global_asax : global::System.Web.HttpApplication { } }\n";

        return CSharpCompilation.Create(
            "frameworkprobe",
            new[] { CSharpSyntaxTree.ParseText(source), CSharpSyntaxTree.ParseText(companions) },
            ReferenceAssemblies(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static string[] Errors(Compilation compilation) =>
        compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.ToString())
            .ToArray();

    private static IEnumerable<MetadataReference> ReferenceAssemblies()
    {
        string directory = typeof(FrameworkCompilationTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "ReferenceAssemblies")
            .Value!;

        foreach (string name in new[] { "mscorlib", "System", "System.Core", "System.Web", "System.Configuration" })
        {
            yield return MetadataReference.CreateFromFile(Path.Combine(directory, name + ".dll"));
        }
    }
}
