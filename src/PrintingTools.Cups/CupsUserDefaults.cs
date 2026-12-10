namespace PrintingTools.Cups;

/// <summary>
/// Finds the default queue a user chose, which the CUPS server does not know about: libcups keeps it on the client side, in
/// the <c>LPDEST</c>/<c>PRINTER</c> environment variables and in <c>lpoptions</c> files (<c>lpoptions -d</c> and the macOS
/// print settings write them).
/// </summary>
internal static class CupsUserDefaults
{
    public static string? GetDefaultPrinter()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var files = new List<string>();
        if (!string.IsNullOrEmpty(home))
        {
            files.Add(Path.Combine(home, ".cups", "lpoptions"));
        }

        files.Add("/etc/cups/lpoptions");
        return GetDefaultPrinter(Environment.GetEnvironmentVariable, files);
    }

    internal static string? GetDefaultPrinter(Func<string, string?> environment, IEnumerable<string> lpoptionsFiles)
    {
        if (QueueName(environment("LPDEST")) is { } destination)
        {
            return destination;
        }

        // libcups ignores PRINTER=lp, which old System V set-ups export as a placeholder.
        if (QueueName(environment("PRINTER")) is { } printer && printer != "lp")
        {
            return printer;
        }

        foreach (var file in lpoptionsFiles)
        {
            try
            {
                if (!File.Exists(file))
                {
                    continue;
                }

                foreach (var line in File.ReadLines(file))
                {
                    // "Default NAME[/INSTANCE] option=value ..."; "Dest" lines describe the other queues.
                    var fields = line.Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
                    if (fields.Length >= 2 && fields[0].Equals("Default", StringComparison.OrdinalIgnoreCase))
                    {
                        return QueueName(fields[1]);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // An unreadable preference file must not stop printing; the next source applies.
            }
        }

        return null;
    }

    private static string? QueueName(string? destination)
    {
        var name = destination?.Split('/')[0].Trim();
        return string.IsNullOrEmpty(name) ? null : name;
    }
}
