using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Godot;

namespace PokemonBox;

/// <summary>
/// Optional in-app updater for the NuGet packages of the project (PKHeX.Core, Microsoft.Data.Sqlite…).
/// It only edits the version numbers in the .csproj: the new packages are used after the next build in Godot.
/// </summary>
public static partial class PackageUpdater
{
    public readonly record struct Update(string Id, string Current, string Latest);

    /// <summary>Resolved once (on the main thread, through <see cref="Available"/>); an exported build has no .csproj.</summary>
    public static readonly string ProjectFile = ProjectSettings.GlobalizePath("res://PokemonBox.csproj");
    private static readonly System.Net.Http.HttpClient Http = new(new System.Net.Http.HttpClientHandler { AllowAutoRedirect = false, AutomaticDecompression = System.Net.DecompressionMethods.All })
        { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 4 << 20 };
    private static readonly TimeSpan BuildTimeout = TimeSpan.FromMinutes(5);

    public static bool Available => File.Exists(ProjectFile);
    public static string BackupFile => ProjectFile + ".bak";
    private static string LockFile => Path.Combine(Path.GetDirectoryName(ProjectFile)!, "packages.lock.json");

    [GeneratedRegex("""(<PackageReference\s+Include="([A-Za-z0-9._-]+)"\s+Version=")([^"]+)""")]
    private static partial Regex Reference();

    [GeneratedRegex(@"^\d{1,9}(\.\d{1,9}){1,3}\z", RegexOptions.CultureInvariant)]
    private static partial Regex StableVersion(); // the only shape ever written to the .csproj

    /// <summary>Compares every PackageReference with the newest stable, still listed version on nuget.org.</summary>
    public static async Task<List<Update>> CheckAsync()
    {
        List<Update> updates = [];
        foreach (Match m in Reference().Matches(await File.ReadAllTextAsync(ProjectFile)))
        {
            var (id, current) = (m.Groups[2].Value, m.Groups[3].Value);
            if (!Version.TryParse(current, out var now)) continue;
            using var json = await GetJson($"v3-flatcontainer/{id.ToLowerInvariant()}/index.json");
            var newer = json.RootElement.GetProperty("versions").EnumerateArray().Select(v => v.GetString() ?? "")
                .Where(v => StableVersion().IsMatch(v) && Version.Parse(v) > now).OrderByDescending(Version.Parse);
            foreach (string version in newer)
            {
                // The index also names withdrawn versions, and authors unlist a release precisely when it is broken or compromised.
                using var leaf = await GetJson($"v3/registration5-gz-semver2/{id.ToLowerInvariant()}/{version}.json");
                if (!leaf.RootElement.TryGetProperty("listed", out var listed) || listed.ValueKind != JsonValueKind.True) continue;
                updates.Add(new(id, current, version));
                break;
            }
        }
        return updates;
    }

    private static async Task<JsonDocument> GetJson(string path) => JsonDocument.Parse(await Http.GetByteArrayAsync("https://api.nuget.org/" + path));

    /// <summary>
    /// Writes the new versions (the previous .csproj is kept as .bak) and test-builds the project into a private temp folder.
    /// Anything other than a clean build (compile error, hash mismatch, timeout, no SDK) restores the project as it was.
    /// Returns null on success, or the reason why nothing was changed.
    /// </summary>
    public static string? Apply(List<Update> updates)
    {
        if (FindDotnet() is not { } dotnet) return "No se ha encontrado .NET SDK para comprobar las versiones nuevas.";
        byte[] original = File.ReadAllBytes(ProjectFile);
        byte[]? originalLock = File.Exists(LockFile) ? File.ReadAllBytes(LockFile) : null;
        string output = Directory.CreateTempSubdirectory("PokemonBox-update-").FullName; // unpredictable name, private to this user
        bool ok = false;
        try
        {
            File.WriteAllBytes(BackupFile, original);
            File.WriteAllText(ProjectFile, Reference().Replace(File.ReadAllText(ProjectFile), m =>
                updates.FindIndex(u => u.Id == m.Groups[2].Value) is >= 0 and var i ? m.Groups[1].Value + updates[i].Latest : m.Value));
            // -o keeps the DLLs of the running app untouched (Windows locks them).
            var start = new ProcessStartInfo(dotnet, ["build", ProjectFile, "-o", output, "--nologo", "-v", "q", "-nodeReuse:false"])
                { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(ProjectFile)! };
            using var build = Process.Start(start)!;
            var log = build.StandardOutput.ReadToEndAsync();
            if (!build.WaitForExit(BuildTimeout))
            {
                build.Kill(true);
                return "La compilación de prueba ha tardado demasiado.";
            }
            ok = build.ExitCode == 0;
            return ok ? null : log.GetAwaiter().GetResult().Split('\n').FirstOrDefault(l => l.Contains("error "))?.Trim() ?? $"dotnet build terminó con código {build.ExitCode}";
        }
        finally
        {
            if (!ok)
            {
                File.WriteAllBytes(ProjectFile, original);
                if (originalLock is not null) File.WriteAllBytes(LockFile, originalLock);
                File.Delete(BackupFile);
            }
            try { Directory.Delete(output, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Absolute path of the SDK: the installation this process already runs on, or else the PATH. Never a bare "dotnet",
    /// which Windows would look up first in the current folder, where any downloaded file could be waiting.
    /// </summary>
    private static string? FindDotnet()
    {
        string exe = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        string running = Path.GetFullPath(Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
        return (System.Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Where(Path.IsPathFullyQualified).Prepend(running)
            .Select(dir => Path.Combine(dir, exe)).Where(File.Exists).Select(file => File.ResolveLinkTarget(file, true)?.FullName ?? file)
            .FirstOrDefault(file => Directory.Exists(Path.Combine(Path.GetDirectoryName(file)!, "sdk")));
    }
}
