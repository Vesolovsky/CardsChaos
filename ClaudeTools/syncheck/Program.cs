using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// Syntax check of each file, then one compilation of all of them together with only the .NET
// runtime referenced (no Unity, no game). Unity and game types are unknown there, so only the
// errors that do not depend on them are reported: name clashes between locals, duplicate members,
// unassigned locals, and calls to this code's own members with the wrong arguments or names.
class P
{
    static readonly HashSet<string> ReferenceFree = new HashSet<string>
    {
        "CS0128", // a local of that name is already defined in this scope
        "CS0136", // a local or parameter of that name is used in an enclosing scope
        "CS0841", // a local used before it is declared
        "CS0100", // duplicate parameter name
        "CS0102", // the type already contains a definition for that member
        "CS0111", // a member with the same parameter types is already defined
        "CS0165", // use of an unassigned local
        "CS0117", // a known type has no such member
        "CS1061", // a known type has no such instance member
        "CS1501", // no overload of a known method takes that many arguments
        "CS1739", // no parameter of that name
        "CS7036", // a required argument is missing
        "CS0161", // not all code paths return a value
        "CS1622", // return with a value in an iterator
        "CS1621", // yield inside an anonymous method
        "CS1626", // yield return inside a try with a catch
    };

    static int Main(string[] args)
    {
        int bad = 0;
        var opts = new CSharpParseOptions(LanguageVersion.CSharp9, preprocessorSymbols: new[] { "UNITY_EDITOR" });
        var trees = new List<SyntaxTree>();
        foreach (var f in args)
        {
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(f), opts, f);
            trees.Add(tree);
            foreach (var d in tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error))
            {
                Console.WriteLine(d.ToString());
                bad++;
            }
        }
        Console.WriteLine($"{args.Length} files, {bad} syntax errors");

        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
            .Split(Path.PathSeparator)
            .Where(p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            .Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("check", trees, refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        int semantic = 0;
        foreach (var d in compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error && ReferenceFree.Contains(d.Id)))
        {
            Console.WriteLine(d.ToString());
            semantic++;
        }
        Console.WriteLine($"{semantic} reference-free semantic errors (local name clashes, duplicates, own-member calls)");
        return bad == 0 && semantic == 0 ? 0 : 1;
    }
}
