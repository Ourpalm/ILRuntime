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
    sealed record Compiled(byte[] Image, DiagnosticInfo[] Diagnostics);
    sealed record DiagnosticInfo(string severity, string id, string source, int? line, int? column, string message);
    readonly Dictionary<string, Compiled> snippets = new();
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

    static SnippetSource ParseEval(string source, Arguments a)
    {
        var expr = SyntaxFactory.ParseExpression(source);
        SyntaxNode node = expr.ContainsDiagnostics ? SyntaxFactory.ParseStatement(source) : expr;
        if (node.ContainsDiagnostics || node is LocalFunctionStatementSyntax or BlockSyntax ||
            node.DescendantNodes().Any(n => n is StatementSyntax))
        {
            var unit = CSharpSyntaxTree.ParseText(source, path: "eval");
            if (node.ContainsDiagnostics && unit.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
            {
                var syntax = unit.GetDiagnostics().ToArray();
                a.Result.code = "SYNTAX_ERROR";
                a.Result.diagnostics = Diagnostics(syntax, a.Origin);
                throw new ArgumentException("Invalid eval syntax.");
            }
            a.Result.code = "EVAL_SCOPE";
            var errors = node.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error);
            throw new ArgumentException(string.Join("\n", errors.Select(d => d.ToString()).Prepend(
                "eval accepts one expression or simple statement. Use exec for multiple statements, blocks, loops and definitions.")));
        }
        return new(node, "", "#line 1 \"eval\"\n", "");
    }

    static SnippetSource ParseExec(string source, Arguments a)
    {
        var unit = CSharpSyntaxTree.ParseText(source, path: "exec").GetCompilationUnitRoot();
        var syntax = unit.GetDiagnostics().ToArray();
        if (syntax.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            a.Result.code = "SYNTAX_ERROR";
            a.Result.diagnostics = Diagnostics(syntax, a.Origin);
            throw new ArgumentException("Invalid exec syntax.");
        }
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
        var source = a.Source;
        var state = a.Result;
        state.phase = "parse";
        var snippet = a.Command == "exec" ? ParseExec(source, a) : ParseEval(source, a);
        bool paused = stopped.HasValue;
        BinaryReader Select(CliProtocol.Op op)
        {
            return Request(op, writer =>
            {
                writer.Write(paused);
                if (paused) { writer.Write(thread); writer.Write(frame); }
                writer.Write(a.Has("expect-stop"));
                if (a.Has("expect-stop")) writer.Write(a["expect-stop"]);
                if (op == CliProtocol.Op.Eval) writer.Write(source);
            }, a.Timeout, state);
        }
        if (snippet.Body is ExpressionSyntax expr && Lightweight(expr))
        {
            state.engine = "lightweight";
            state.phase = "execute";
            using var result = Select(CliProtocol.Op.Eval);
            if (ReadFlag(result)) return ReadResult(result, state);
            if (result.BaseStream.Position != result.BaseStream.Length) throw new InvalidDataException("Trailing eval data.");
            if (state.execution != "notStarted") throw new InvalidDataException("Unsafe compiler switch.");
        }

        state.engine = "roslyn";
        state.phase = "context";
        using var context = Select(CliProtocol.Op.Context);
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
        state.phase = "metadata";
        var missing = assemblies.Where(x => !metadata.ContainsKey(x.id) && !unavailable.Contains(x.id)).ToArray();
        if (missing.Length > 0)
        {
            using var images = Request(CliProtocol.Op.Metadata, w =>
            {
                w.Write(token);
                w.Write(missing.Length);
                foreach (var asm in missing) w.Write(asm.id);
            }, a.Timeout, state);
            foreach (var asm in missing)
            {
                int size = images.ReadInt32();
                if (size == -1) { unavailable.Add(asm.id); continue; }
                byte[] bytes = GC.AllocateUninitializedArray<byte>(size, pinned: true);
                images.BaseStream.ReadExactly(bytes);
                if (bytes.AsSpan().StartsWith("ILRN"u8))
                {
                    using var declaration = ILRuntime.PrecompiledAssembly.ReadDebugDeclarations(new MemoryStream(bytes, false));
                    using var stream = new MemoryStream();
                    declaration.Write(stream);
                    stream.Position = 0;
                    using var pe = new System.Reflection.PortableExecutable.PEReader(stream);
                    var root = pe.GetMetadata();
                    size = root.Length;
                    bytes = GC.AllocateUninitializedArray<byte>(size, pinned: true);
                    root.GetContent().CopyTo(bytes);
                }
                var module = ModuleMetadata.CreateFromMetadata(Marshal.UnsafeAddrOfPinnedArrayElement(bytes, 0),
                    size);
                if (module.GetModuleVersionId() != Guid.ParseExact(asm.id, "N"))
                    throw new InvalidDataException("Metadata version mismatch for " + asm.name);
                metadata.Add(asm.id, (bytes, AssemblyMetadata.Create(module).GetReference(display: asm.name)));
            }
        }
        var available = assemblies.Where(x => metadata.ContainsKey(x.id)).ToArray();

        var absentNames = assemblies.Where(x => unavailable.Contains(x.id)).Select(x => x.name).ToArray();
        var identifiers = snippet.Body.DescendantTokens().Select(t => t.ValueText).ToHashSet();
        state.phase = "compile";
        bool report = a.Command == "exec";
        var used = variables.Where(v => identifiers.Contains(v.name) && !(report && v.name == "Report")).ToArray();
        // Preserve the width of "this" so mapped diagnostic columns remain stable.
        string self = Enumerable.Range(0, 1000).Select(i => "_" + i.ToString("D3"))
            .First(name => !identifiers.Contains(name));
        var args = used.Select(v => v.type + " " + (v.name == "this" ? self : "@" + v.name));
        if (report) args = args.Append("global::ILRuntime.Runtime.Debugger.CliReport Report");
        string parameters = string.Join(", ", args);
        string header = string.Join("\n", imports.Select(s => "using " + s + ";"));
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join(",", available.Select(x => x.id)) + "\0" + header + "\0" + parameters + "\0" + a.Command + "\0" + source)));
        if (!snippets.TryGetValue(hash, out var compiled))
        {
            compiled = Compile(available.Select(x => metadata[x.id].reference), hash, header, parameters, self, snippet, absentNames, a);
            snippets.Add(hash, compiled);
        }
        state.diagnostics = compiled.Diagnostics.Select(d =>
            d.source == "<generated>" ? d : d with { source = a.Origin }).ToArray();
        if (a.Has("check")) return null;
        var image = compiled.Image;
        state.phase = "execute";
        using var response = Request(CliProtocol.Op.Execute, w =>
        {
            w.Write(token);
            w.Write(hash);
            w.Write(used.Length);
            w.Write(report);
            foreach (var v in used) w.Write(v.name);
            w.Write(image.Length);
            w.Write(image);
        }, a.Timeout, state);
        return ReadResult(response, state);
    }

    sealed class RewriteThis(string self) : CSharpSyntaxRewriter
    {
        public override SyntaxNode VisitThisExpression(ThisExpressionSyntax node) =>
            SyntaxFactory.IdentifierName(self).WithTriviaFrom(node);
    }

    static DiagnosticInfo[] Diagnostics(IEnumerable<Diagnostic> diagnostics, string origin) =>
        diagnostics.Where(d => d.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning).Select(d =>
        {
            var span = d.Location.GetMappedLineSpan();
            return new DiagnosticInfo(d.Severity == DiagnosticSeverity.Error ? "error" : "warning", d.Id,
                string.IsNullOrEmpty(span.Path) ? "<generated>" : origin,
                span.IsValid ? span.StartLinePosition.Line + 1 : null,
                span.IsValid ? span.StartLinePosition.Character + 1 : null, d.GetMessage());
        }).ToArray();

    static Compiled Compile(IEnumerable<MetadataReference> references, string hash, string header,
        string parameters, string self, SnippetSource snippet, string[] missing, Arguments a)
    {
        var (body, prefix, location, declarations) = snippet;
        string name = "ILRuntime_DebugEval_" + hash;
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
            optimizationLevel: OptimizationLevel.Release, metadataImportOptions: MetadataImportOptions.All);
        // Roslyn's debugger binder can access non-public frame members. This API is
        // internal to the pinned compiler package, so an incompatible upgrade fails here.
        var flags = typeof(CSharpCompilationOptions).GetProperty("TopLevelBinderFlags", BindingFlags.Instance | BindingFlags.NonPublic);
        flags.SetValue(options, Enum.Parse(flags.PropertyType, "IgnoreAccessibility"));
        var rewritten = new RewriteThis(self).Visit(body);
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
        if (!emit.Success)
        {
            a.Result.code = "COMPILE_ERROR";
            a.Result.diagnostics = Diagnostics(emit.Diagnostics, a.Origin);
            a.Result.unavailableAssemblies = missing;
            throw new InvalidOperationException("Compilation failed.");
        }
        return new Compiled(output.ToArray(), Diagnostics(emit.Diagnostics, a.Command));
    }
}
