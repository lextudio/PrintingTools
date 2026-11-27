using System.Reflection;
using System.Runtime.Loader;

namespace PrintingTools.Wpf.Tests;

/// <summary>
/// Loads RuntimeProbe into an isolated <see cref="AssemblyLoadContext"/> that resolves LibreWPF's real WPF assemblies
/// (WindowsBase, PresentationCore, ...) from the LibreWPF checkout's build output. PrintingTools.Core is shared with the
/// default context so that the model types have one identity on both sides.
/// </summary>
internal sealed class AlcHost : AssemblyLoadContext
{
    private static readonly Lazy<AlcHost> Instance = new(() => new AlcHost());
    private readonly string _libreWpfRoot;
    private readonly Dictionary<string, string> _index = new(StringComparer.OrdinalIgnoreCase);
    private readonly Assembly _probe;

    private AlcHost()
        : base("LibreWPF", isCollectible: false)
    {
        _libreWpfRoot = typeof(AlcHost).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "LibreWpfRoot").Value ?? throw new InvalidOperationException("LibreWpfRoot is not set.");
        if (string.IsNullOrWhiteSpace(_libreWpfRoot))
        {
            throw new InvalidOperationException("LibreWpfRoot is not set: pass -p:LibreWpfRoot=<built LibreWPF checkout>/ or check this repository out as LibreWPF's external/PrintingTools.");
        }

        if (!Directory.Exists(Path.Combine(_libreWpfRoot, "artifacts", "bin", "PresentationCore")))
        {
            throw new DirectoryNotFoundException($"LibreWPF has not been built: {_libreWpfRoot}artifacts/bin/PresentationCore is missing (pass -p:LibreWpfRoot=<checkout>/).");
        }

        foreach (var dir in new[] { Path.Combine(_libreWpfRoot, "artifacts", "bin"), Path.Combine(_libreWpfRoot, "src"), Path.Combine(_libreWpfRoot, "external") })
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(dir, "*.dll", SearchOption.AllDirectories))
            {
                // Prefer Release/Debug build outputs of net10.0, never reference assemblies or other platforms' copies.
                if (file.Contains("/bin/", StringComparison.Ordinal) && file.Contains("net10.0", StringComparison.Ordinal) &&
                    !file.Contains("/ref/", StringComparison.Ordinal) && !file.Contains("-ref/", StringComparison.Ordinal) &&
                    !file.Contains("net10.0-windows", StringComparison.Ordinal) && !file.Contains("/runtimes/", StringComparison.Ordinal))
                {
                    AddNewest(Path.GetFileNameWithoutExtension(file), file);
                }
            }
        }

        // Several projects build a System.Printing.dll (reference assembly, empty stub, managed implementation); the
        // managed implementation is the one under test.
        var managed = Newest(Path.Combine(_libreWpfRoot, "artifacts", "bin", "System.Printing.Managed"), "System.Printing");
        if (managed is not null)
        {
            _index["System.Printing"] = managed;
        }

        _probe = LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "probe", "PrintingTools.Wpf.RuntimeProbe.dll"));
    }

    public static T Call<T>(string method, params object[] args)
    {
        var host = Instance.Value;
        var probe = host._probe.GetType("PrintingTools.Wpf.RuntimeProbe.Probe", throwOnError: true)!;
        try
        {
            return (T)probe.GetMethod(method, BindingFlags.Public | BindingFlags.Static)!.Invoke(null, args)!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    /// <summary>The most recently built of <c>&lt;dir&gt;/Release|Debug/net10.0/&lt;name&gt;.dll</c> (a stale Release build must not hide a fresh Debug one).</summary>
    private static string? Newest(string dir, string name) =>
        new[] { "Release", "Debug" }
            .Select(config => Path.Combine(dir, config, "net10.0", name + ".dll"))
            .Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();

    private void AddNewest(string name, string file)
    {
        if (!_index.TryGetValue(name, out var existing) || File.GetLastWriteTimeUtc(file) > File.GetLastWriteTimeUtc(existing))
        {
            _index[name] = file;
        }
    }

    protected override Assembly? Load(AssemblyName name)
    {
        if (name.Name is null || name.Name == "PrintingTools.Core")
        {
            return null; // shared with the default context
        }

        var probeCopy = Path.Combine(AppContext.BaseDirectory, "probe", name.Name + ".dll");
        if (File.Exists(probeCopy))
        {
            return LoadFromAssemblyPath(probeCopy);
        }

        if (!_index.ContainsKey(name.Name) || name.Name != "System.Printing")
        {
            // The real assembly sits at artifacts/bin/<name>/<config>/net10.0; the scan below could pick a cycle-breaker stub.
            var exact = Newest(Path.Combine(_libreWpfRoot, "artifacts", "bin", name.Name), name.Name);
            if (exact is not null)
            {
                return LoadFromAssemblyPath(exact);
            }
        }

        return _index.TryGetValue(name.Name, out var path) ? LoadFromAssemblyPath(path) : null;
    }
}
