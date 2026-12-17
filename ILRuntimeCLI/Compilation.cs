using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using ILRuntime.Runtime.Debugger;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ILRuntimeDebugEngine;

sealed partial class Session
{
    // ModuleMetadata borrows its pointer. Keep the pinned owner with the reference.
    readonly Dictionary<string, (byte[] owner, PortableExecutableReference reference)> metadata = new();
    readonly Dictionary<string, byte[]> snippets = new();
    readonly HashSet<string> unavailable = new();

    // The CLI parser is only a syntax classifier. Never dispatch a second invocation
    // after the Host has started evaluating an expression.
    static bool Lightweight(ExpressionSyntax expr) => !expr.ContainsDiagnostics &&
        expr.DescendantNodesAndSelf().All(n => n is IdentifierNameSyntax or ThisExpressionSyntax
            or LiteralExpressionSyntax or MemberAccessExpressionSyntax or InvocationExpressionSyntax
            or ArgumentListSyntax or ArgumentSyntax or ParenthesizedExpressionSyntax
            or ConditionalExpressionSyntax or ConditionalAccessExpressionSyntax or MemberBindingExpressionSyntax
            or ElementAccessExpressionSyntax or ElementBindingExpressionSyntax or BracketedArgumentListSyntax
            or BinaryExpressionSyntax or PrefixUnaryExpressionSyntax) &&
        !expr.DescendantTokens().Any(t => t.IsKind(SyntaxKind.IsKeyword) || t.IsKind(SyntaxKind.AsKeyword)
            || t.IsKind(SyntaxKind.DefaultKeyword) || t.IsKind(SyntaxKind.RefKeyword) || t.IsKind(SyntaxKind.OutKeyword));

    sealed record SnippetSource(SyntaxNode Body, string Prefix, string Location, string Declarations);

    static SnippetSource ParseEval(string source)
    {
        var expr = SyntaxFactory.ParseExpression(source);
        SyntaxNode node = expr.ContainsDiagnostics ? SyntaxFactory.ParseStatement(source) : expr;
        if (node.ContainsDiagnostics || node is LocalFunctionStatementSyntax or BlockSyntax ||
            node.DescendantNodes().Any(n => n is StatementSyntax))
        {
            var errors = node.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error);
            throw new ArgumentException(string.Join("\n", errors.Select(d => d.ToString()).Prepend(
                "eval accepts one expression or simple statement. Use exec for multiple statements, blocks, loops and definitions.")));
        }
        return new(node, "", "#line 1 \"eval\"\n", "");
    }

    static SnippetSource ParseExec(string source)
    {
        var unit = CSharpSyntaxTree.ParseText(source, path: "exec").GetCompilationUnitRoot();
        ReportErrors(unit.GetDiagnostics(), Array.Empty<string>());
        var globals = unit.Members.OfType<GlobalStatementSyntax>().ToArray();
        // Keep imports outside the generated namespace and user types alongside
        // Snippet. Only top-level statements can refer to the selected frame.
        int start = unit.Members.Count == 0 ? source.Length : unit.Members[0].FullSpan.Start;
        int end = globals.Length == 0 ? start : globals[^1].FullSpan.End;
        string Location(int offset)
        {
            var pos = unit.SyntaxTree.GetText().Lines.GetLinePosition(offset);
            return $"#line {pos.Line + 1} \"exec\"\n" + new string(' ', pos.Character);
        }
        return new(SyntaxFactory.Block(globals.Select(g => g.Statement)),
            "#line 1 \"exec\"\n" + source[..start] + "\n#line default\n",
            Location(start), Location(end) + source[end..]);
    }

    Value EvaluateCode(Arguments a, int thread, int frame)
    {
        var source = a.Has("file") ? File.ReadAllText(a["file"]) : a.Items[0];
        var snippet = a.Command == "exec" ? ParseExec(source) : ParseEval(source);
        bool paused = stopped.HasValue;
        void SelectFrame(BinaryWriter writer)
        {
            writer.Write(paused);
            if (paused) { writer.Write(thread); writer.Write(frame); }
        }
        if (snippet.Body is ExpressionSyntax expr && Lightweight(expr))
        {
            using var result = Request(CliProtocol.Op.Eval, w => { SelectFrame(w); w.Write(source); }, a.Timeout);
            if (result.ReadBoolean()) return Read(result);
        }

        using var context = Request(CliProtocol.Op.Context, SelectFrame, a.Timeout);
        var token = context.ReadString();
        var variables = Enumerable.Range(0, context.ReadInt32())
            .Select(_ => (name: context.ReadString(), type: context.ReadString())).ToArray();
        var imports = new HashSet<string> { "System", "System.Linq", "System.Collections.Generic" };
        for (int n = context.ReadInt32(); n > 0; n--)
        {
            string alias = context.ReadString(), name = context.ReadString();
            if (name.Length != 0) imports.Add(alias.Length == 0 ? name : alias + " = " + name);
        }
        var assemblies = Enumerable.Range(0, context.ReadInt32())
            .Select(_ => (id: context.ReadString(), name: context.ReadString())).ToArray();
        var missing = assemblies.Where(x => !metadata.ContainsKey(x.id) && !unavailable.Contains(x.id)).ToArray();
        // The first v2 Host reports a missing image for an entire batch. Only
        // metadata requests are repeatable. Never resubmit Execute or Eval.
        while (missing.Length > 0)
        {
            BinaryReader responseImages;
            const string noImage = "No metadata image for ";
            try
            {
                responseImages = Request(CliProtocol.Op.Metadata, w =>
                {
                    w.Write(token);
                    w.Write(missing.Length);
                    foreach (var asm in missing) w.Write(asm.id);
                }, a.Timeout);
            }
            catch (InvalidOperationException ex) when (ex.Message.StartsWith(noImage, StringComparison.Ordinal))
            {
                var absent = missing.Single(x => x.name == ex.Message[noImage.Length..]);
                unavailable.Add(absent.id);
                missing = missing.Where(x => x.id != absent.id).ToArray();
                continue;
            }
            using var images = responseImages;
            foreach (var asm in missing)
            {
                int size = images.ReadInt32();
                if (size == -1) { unavailable.Add(asm.id); continue; }
                byte[] bytes = GC.AllocateUninitializedArray<byte>(size, pinned: true);
                images.BaseStream.ReadExactly(bytes);
                var module = ModuleMetadata.CreateFromMetadata(Marshal.UnsafeAddrOfPinnedArrayElement(bytes, 0),
                    size);
                if (module.GetModuleVersionId() != Guid.ParseExact(asm.id, "N"))
                    throw new InvalidDataException("Metadata version mismatch for " + asm.name);
                metadata.Add(asm.id, (bytes, AssemblyMetadata.Create(module).GetReference(display: asm.name)));
            }
            break;
        }
        var available = assemblies.Where(x => metadata.ContainsKey(x.id)).ToArray();

        var absentNames = assemblies.Where(x => unavailable.Contains(x.id)).Select(x => x.name).ToArray();
        var identifiers = snippet.Body.DescendantTokens().Select(t => t.ValueText).ToHashSet();
        var used = variables.Where(v => identifiers.Contains(v.name)).ToArray();
        string parameters = string.Join(", ", used.Select(v => v.type + " " + (v.name == "this" ? "__self" : "@" + v.name)));
        string header = string.Join("\n", imports.Select(s => "using " + s + ";"));
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join(",", available.Select(x => x.id)) + "\0" + header + "\0" + parameters + "\0" + a.Command + "\0" + source)));
        if (!snippets.TryGetValue(hash, out var image))
        {
            image = Compile(available.Select(x => metadata[x.id].reference), hash, header, parameters, snippet, absentNames);
            snippets.Add(hash, image);
        }
        using var response = Request(CliProtocol.Op.Execute, w =>
        {
            w.Write(token);
            w.Write(hash);
            w.Write(used.Length);
            foreach (var v in used) w.Write(v.name);
            w.Write(image.Length);
            w.Write(image);
        }, a.Timeout);
        return Read(response);
    }

    sealed class RewriteThis : CSharpSyntaxRewriter
    {
        public override SyntaxNode VisitThisExpression(ThisExpressionSyntax node) =>
            SyntaxFactory.IdentifierName("__self").WithTriviaFrom(node);
    }

    static void ReportErrors(IEnumerable<Diagnostic> diagnostics, string[] missing)
    {
        var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        if (errors.Length != 0)
            throw new InvalidOperationException(string.Join("\n", errors.Select(d => d.ToString())) +
                (missing.Length == 0 ? "" : "\nUnavailable assemblies: " + string.Join("; ", missing)));
    }

    static byte[] Compile(IEnumerable<MetadataReference> references, string hash, string header,
        string parameters, SnippetSource snippet, string[] missing)
    {
        var (body, prefix, location, declarations) = snippet;
        string name = "ILRuntime_DebugEval_" + hash;
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
            optimizationLevel: OptimizationLevel.Release, metadataImportOptions: MetadataImportOptions.All);
        // Roslyn's debugger binder can access non-public frame members. This API is
        // internal to the pinned compiler package, so an incompatible upgrade fails here.
        var flags = typeof(CSharpCompilationOptions).GetProperty("TopLevelBinderFlags", BindingFlags.Instance | BindingFlags.NonPublic);
        flags.SetValue(options, Enum.Parse(flags.PropertyType, "IgnoreAccessibility"));
        var rewritten = new RewriteThis().Visit(body);
        bool expression = body is ExpressionSyntax;
        bool returns = expression || body.DescendantNodesAndSelf(n => n is not AnonymousFunctionExpressionSyntax
            and not LocalFunctionStatementSyntax).OfType<ReturnStatementSyntax>().Any(r => r.Expression != null);
        CSharpCompilation Create(bool value)
        {
            string text = rewritten is BlockSyntax block ? block.Statements.ToFullString() : rewritten.ToFullString();
            string code = prefix + header + "\nnamespace " + name + " { public static class Snippet { public static " +
                (value ? "object" : "void") + " Run(" + parameters + ") {\n" +
                (expression && value ? "return\n" : "") + location + text +
                (expression ? "\n;" : "") + "\n#line default\n} }\n" + declarations + "\n}";
            return CSharpCompilation.Create(name, new[] { CSharpSyntaxTree.ParseText(code) }, references, options);
        }
        var compilation = Create(returns);
        if (expression)
        {
            var tree = compilation.SyntaxTrees.Single();
            var result = tree.GetRoot().DescendantNodes().OfType<ReturnStatementSyntax>().First();
            if (compilation.GetSemanticModel(tree).GetTypeInfo(result.Expression).Type?.SpecialType == SpecialType.System_Void)
                compilation = Create(false);
        }
        using var output = new MemoryStream();
        var emit = compilation.Emit(output);
        if (!emit.Success) ReportErrors(emit.Diagnostics, missing);
        return output.ToArray();
    }
}
