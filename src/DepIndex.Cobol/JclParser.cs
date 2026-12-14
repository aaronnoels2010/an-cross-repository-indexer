using System.Text.RegularExpressions;
using DepIndex.Cobol.Jcl;
using DepIndex.Core.Model;
using DepIndex.Core.Parsing;

namespace DepIndex.Cobol;

/// <summary>Finds jobs, procs, the programs they run and the datasets they read and write in z/OS JCL.</summary>
public sealed partial class JclParser(JclOptions? options = null) : IDependencyParser
{
    private readonly JclOptions _options = options ?? new JclOptions();

    public string Id => "jcl";

    public string Version { get; } = $"2.{OptionsFingerprint.Of(options ?? new JclOptions())}";

    public bool CanParse(string path) => _options.IsJcl(path);

    public ParseResult Parse(SourceFile file)
    {
        var statements = JclStatementReader.Read(file.Text);
        var state = new State(file, _options);

        foreach (var statement in statements)
        {
            if (statement.Is("JOB"))
            {
                state.Define(MainframeKinds.JclJob, statement.Name ?? state.FileName, statement.Line);
            }
            else if (statement.Is("PROC"))
            {
                state.BeginProc(statement.Name ?? state.FileName, statement.Line);
                state.AddSymbols(JclOperands.Parse(statement.Operands), procDefaults: true);
            }
            else if (statement.Is("PEND"))
            {
                state.EndProc();
            }
            else if (statement.Is("SET"))
            {
                state.AddSymbols(JclOperands.Parse(statement.Operands), procDefaults: false);
            }
            else if (statement.Is("INCLUDE") && JclOperands.Parse(statement.Operands)["MEMBER"] is { } member)
            {
                state.Add(MainframeKinds.Includes, MainframeKinds.JclInclude, member, statement.Line, new() { ["via"] = "include" });
            }
            else if (statement.Is("EXEC"))
            {
                AddExec(state, statement);
            }
            else if (statement.Is("DD"))
            {
                AddDd(state, statement);
            }
        }

        return new ParseResult(state.Definitions, state.References, []);
    }

    private static void AddExec(State state, JclStatement statement)
    {
        var operands = JclOperands.Parse(statement.Operands);
        state.Step = statement.Name ?? state.Step;
        state.DdName = null;
        var attributes = new Dictionary<string, string> { ["step"] = state.Step ?? string.Empty };

        if (operands["PGM"] is { } program)
        {
            (program, var inferred) = state.Substitute(program);
            if (!program.StartsWith("*.", StringComparison.Ordinal))
            {
                attributes["via"] = "pgm";
                var kind = state.Options.IsUtility(program) ? MainframeKinds.Utility : MainframeKinds.Program;
                state.Add(MainframeKinds.Runs, kind, program, statement.Line, attributes, inferred);
            }

            return;
        }

        var proc = operands["PROC"] ?? operands.Positional.FirstOrDefault();
        if (proc is not null)
        {
            var (name, inferred) = state.Substitute(proc);
            state.Add(MainframeKinds.Executes, MainframeKinds.JclProc, name, statement.Line, attributes, inferred);
        }
    }

    private static void AddDd(State state, JclStatement statement)
    {
        var operands = JclOperands.Parse(statement.Operands);
        state.DdName = statement.Name ?? state.DdName;
        if (state.DdName is { } ddName && state.Options.TsoCommandDdNames.Contains(ddName, StringComparer.OrdinalIgnoreCase))
        {
            AddTsoRunPrograms(state, statement);
        }

        var dsn = operands["DSN"] ?? operands["DSNAME"];
        if (dsn is null || dsn.StartsWith("&&", StringComparison.Ordinal) || dsn.StartsWith("*.", StringComparison.Ordinal))
        {
            return;
        }

        (dsn, var inferred) = state.Substitute(dsn);

        var attributes = new Dictionary<string, string>
        {
            ["step"] = state.Step ?? string.Empty,
            ["dd"] = state.DdName ?? string.Empty,
        };

        var match = DatasetSuffix().Match(dsn);
        if (match.Success)
        {
            dsn = match.Groups["name"].Value;
            var suffix = match.Groups["suffix"].Value;
            attributes[suffix.Length > 0 && (suffix[0] is '+' or '-' || suffix.All(char.IsDigit)) ? "generation" : "member"] = suffix;
        }

        var disp = DispositionStatus(operands["DISP"]);
        attributes["disp"] = disp;
        var edge = disp == "SHR" ? MainframeKinds.Reads : MainframeKinds.Writes;
        state.Add(edge, MainframeKinds.Dataset, dsn, statement.Line, attributes, inferred);
    }

    /// <summary>DB2 batch: IKJEFT01 reads "RUN PROGRAM(name)" from in-stream SYSTSIN data.</summary>
    private static void AddTsoRunPrograms(State state, JclStatement statement)
    {
        foreach (var (line, text) in statement.InStreamData)
        {
            var match = TsoRunProgram().Match(text);
            if (match.Success)
            {
                state.Add(MainframeKinds.Runs, MainframeKinds.Program, match.Groups["program"].Value, line,
                    new() { ["step"] = state.Step ?? string.Empty, ["via"] = "ikjeft01" });
            }
        }
    }

    /// <summary>The first DISP sub-parameter. JCL uses NEW when it is missing.</summary>
    private static string DispositionStatus(string? disp)
    {
        if (string.IsNullOrEmpty(disp))
        {
            return "NEW";
        }

        var status = JclOperands.SplitTopLevel(disp.Trim('(', ')'), ',')[0].Trim().ToUpperInvariant();
        return status.Length == 0 ? "NEW" : status;
    }

    [GeneratedRegex(@"^(?<name>[^(]+)\((?<suffix>[^)]*)\)$")]
    private static partial Regex DatasetSuffix();

    [GeneratedRegex(@"\bRUN\s+PROG(RAM)?\s*\(\s*(?<program>[A-Z0-9#@$]+)\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex TsoRunProgram();

    [GeneratedRegex(@"(?<!&)&(?<name>[A-Z#@$][A-Z0-9#@$]{0,7})\.?", RegexOptions.IgnoreCase)]
    private static partial Regex Symbol();

    private sealed class State(SourceFile file, JclOptions options)
    {
        public string FileName { get; } = Path.GetFileNameWithoutExtension(file.Path).ToUpperInvariant();

        public List<SymbolDefinition> Definitions { get; } = [];

        public List<SymbolReference> References { get; } = [];

        public JclOptions Options { get; } = options;

        public SymbolDefinition? Owner { get; private set; }

        private SymbolDefinition? _ownerBeforeProc;

        private readonly Dictionary<string, (string Value, bool ProcDefault)> _symbols = new(StringComparer.OrdinalIgnoreCase);

        public string? Step { get; set; }

        public string? DdName { get; set; }

        public void Define(NodeKind kind, string name, int line)
        {
            Owner = new SymbolDefinition(kind, name.ToUpperInvariant(), line);
            Definitions.Add(Owner);
        }

        /// <summary>A PROC inside a job is an in-stream proc: it owns the statements until PEND.</summary>
        public void BeginProc(string name, int line)
        {
            _ownerBeforeProc = Owner?.Kind == MainframeKinds.JclJob ? Owner : null;
            Define(MainframeKinds.JclProc, name, line);
            Step = null;
        }

        public void EndProc()
        {
            Owner = _ownerBeforeProc ?? Owner;
            _ownerBeforeProc = null;
            Step = null;
        }

        /// <summary>PROC defaults are only defaults: a calling EXEC can override them, so names built from them are inferred.</summary>
        public void AddSymbols(JclOperands operands, bool procDefaults)
        {
            foreach (var (name, value) in operands.Keywords)
            {
                _symbols[name] = (value.Trim('\''), procDefaults);
            }
        }

        /// <summary>
        /// Replaces "&amp;NAME" and "&amp;NAME." with known values. Unknown symbols stay in the text.
        /// <c>Inferred</c> is true when a PROC default was used.
        /// </summary>
        public (string Value, bool Inferred) Substitute(string value)
        {
            var usedDefault = false;
            var result = Symbol().Replace(value, m =>
            {
                if (!_symbols.TryGetValue(m.Groups["name"].Value, out var known))
                {
                    return m.Value;
                }

                usedDefault |= known.ProcDefault;
                return known.Value;
            });

            return (result, usedDefault);
        }

        public void Add(EdgeKind edge, NodeKind targetKind, string targetName, int line, Dictionary<string, string> attributes,
            bool inferred = false)
        {
            if (Owner is null)
            {
                Define(DefaultKind(), FileName, 1);
            }

            var name = targetName.Trim().ToUpperInvariant();
            var confidence = name.Contains('&') ? Confidence.Unresolved
                : inferred ? Confidence.Inferred
                : Confidence.Exact;
            References.Add(new SymbolReference(Owner!.Key, edge, new SymbolKey(targetKind, name), line, confidence, attributes));
        }

        private NodeKind DefaultKind() =>
            Options.IsProc(file.Path) ? MainframeKinds.JclProc
            : Options.IsInclude(file.Path) ? MainframeKinds.JclInclude
            : MainframeKinds.JclJob;
    }
}
