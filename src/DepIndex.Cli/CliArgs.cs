namespace DepIndex.Cli;

/// <summary>Minimal argument parser: positional values, "--name value" options and "--flag" switches.</summary>
public sealed class CliArgs
{
    private static readonly HashSet<string> Flags = ["force", "verbose", "help", "no-blob-cache"];

    private readonly Dictionary<string, string> _options = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _flags = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Positional { get; } = [];

    public static CliArgs Parse(IReadOnlyList<string> args)
    {
        var result = new CliArgs();
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i].StartsWith("--", StringComparison.Ordinal))
            {
                var name = args[i][2..];
                if (Flags.Contains(name) || i + 1 >= args.Count)
                {
                    result._flags.Add(name);
                }
                else
                {
                    result._options[name] = args[++i];
                }
            }
            else
            {
                result.Positional.Add(args[i]);
            }
        }

        return result;
    }

    public string? this[string name] => _options.GetValueOrDefault(name);

    public bool Has(string flag) => _flags.Contains(flag);

    public int Int(string name, int fallback) => int.TryParse(this[name], out var value) ? value : fallback;
}
