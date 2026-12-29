using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Onj.SignedUpdater;

namespace DailyFinds;

/// <summary>A checked new version, unpacked and ready to be put in place once the app has closed.</summary>
public sealed record StagedUpdate(string Folder, Version Version);

/// <summary>What happens after the files are in place.</summary>
public enum Reopen { Normal, Hidden, No }

/// <summary>How the last update ended. No problem means it worked.</summary>
public sealed record UpdateResult(string Version, string? Problem);

public interface IUpdates
{
    /// <summary>False until the app has a public page to get updates from.</summary>
    bool Available { get; }
    Task<UpdateOffer?> Check(CancellationToken c);
    Task<StagedUpdate> Download(UpdateOffer offer, Action<int>? percent, CancellationToken c);
    /// <summary>Starts the part that waits for this app to close and then replaces its files.</summary>
    void Start(StagedUpdate staged, Reopen reopen);
}

/// <summary>What an earlier update left behind.</summary>
public enum Interrupted { No, StillInstalling, Continued, Broken }

/// <summary>Finds, checks and unpacks new versions. Built on Andre Louis's Onj Signed Updater: only a package signed with our own key is ever used.</summary>
public sealed class AppUpdate : IUpdates
{
    internal const string Flag = "--apply-update", AppFile = "DailyFinds.exe", PackageFile = "package.zip", ManifestFile = "manifest.json", SignatureFile = "manifest.sig", VersionsFile = "versions.txt", NewFolder = "new";
    private const string Product = "DailyFinds", Platform = "windows-x64", TagPrefix = "v";
    public const string PackageName = "DailyFinds-Windows-x64-{version}.zip";
    private static readonly string[] Needed = [AppFile, "DailyFinds.dll", "DailyFinds.Core.dll"];

    private readonly string target, root, repository, key;
    private readonly Version current;
    private readonly GitHubUpdates web;
    private readonly Action<ProcessStartInfo> launch;

    internal AppUpdate(string target, string root, string repository, Version current, string key, HttpMessageHandler web, Action<ProcessStartInfo> launch)
    {
        (this.target, this.root, this.repository, this.current, this.key, this.launch) = (Path.TrimEndingDirectorySeparator(target), root, repository, current, key, launch);
        this.web = new(new OnlyOurPage(repository, web), TimeSpan.FromHours(1));
    }

    public static AppUpdate ForThisApp()
    {
        string folder = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), repository = AppInfo.Repository;
        HttpMessageHandler web = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
#if UPDATE_TEST
        repository = TestFeed.Repository;
        web = new TestFeed();
#endif
        return new(folder, RootFor(folder), repository, Version.Parse(AppInfo.Version), PublicKey(), web, start => (Process.Start(start) ?? throw new IOException("The update could not be started.")).Dispose());
    }

    public static string PublicKey()
    {
        using var stream = typeof(AppUpdate).Assembly.GetManifestResourceStream("DailyFinds.UpdatePublicKey.xml")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    // Copies in different folders update on their own.
    internal static string RootFor(string target) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Product, "Updates",
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(target.ToUpperInvariant())))[..24]);

    public static UpdatePolicy Policy(string key) => new()
    {
        Product = Product, Platform = Platform, PublicKeyXml = key, ManagedPaths = Needed, RequiredFiles = Needed, AllowAnyPath = true, RetryCount = 10, RetryDelayMilliseconds = 300
    };

    public bool Available => repository != "";

    public async Task<UpdateOffer?> Check(CancellationToken c)
    {
        if (!Available) return null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(c);
        limit.CancelAfter(TimeSpan.FromSeconds(25));
        string[] parts = repository.Split('/');
        try { return await web.CheckAsync(parts[0], parts[1], TagPrefix, PackageName, current, limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!c.IsCancellationRequested) { throw new HttpRequestException("No answer in time."); }
    }

    public async Task<StagedUpdate> Download(UpdateOffer offer, Action<int>? percent, CancellationToken c)
    {
        // Better to find out now than after a long download.
        using (new FileStream(Path.Combine(target, ".update-test-" + Guid.NewGuid().ToString("N")), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
        string job = Path.Combine(root, "job-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(job);
        try
        {
            int last = -1;
            web.Progress = bytes =>
            {
                int now = (int)(bytes * 100 / offer.Package.Size);
                if (now != last) percent?.Invoke(last = now);
            };
            var got = await web.DownloadAsync(offer, Policy(key), Path.Combine(job, "download"), c).ConfigureAwait(false);
            c.ThrowIfCancellationRequested();
            string package = Path.Combine(job, PackageFile);
            File.Move(got.PackagePath, package);
            await File.WriteAllBytesAsync(Path.Combine(job, ManifestFile), got.ManifestBytes, c).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(job, SignatureFile), got.Signature, c).ConfigureAwait(false);
            await File.WriteAllLinesAsync(Path.Combine(job, VersionsFile), [current.ToString(3), offer.Version.ToString(3)], c).ConfigureAwait(false);
            // The signature has been checked, so the new version can do the replacing. One that cannot even start here then changes nothing.
            await ZipFile.ExtractToDirectoryAsync(package, Path.Combine(job, NewFolder), c).ConfigureAwait(false);
            return new(job, offer.Version);
        }
        catch { try { Directory.Delete(job, true); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { } throw; }
        finally { web.Progress = null; }
    }

    public void Start(StagedUpdate staged, Reopen reopen)
    {
        string folder = Path.Combine(staged.Folder, NewFolder);
        using var app = Process.GetCurrentProcess();
        var start = new ProcessStartInfo(Path.Combine(folder, AppFile)) { WorkingDirectory = folder, UseShellExecute = false };
        foreach (string argument in new[] { Flag, target, app.Id.ToString(CultureInfo.InvariantCulture), app.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture), reopen.ToString() }) start.ArgumentList.Add(argument);
        // Tells a start in the next moments that the update is on its way.
        File.WriteAllText(Path.Combine(root, UpdateJob.UnderWayFile), "");
        try { launch(start); }
        catch { File.Delete(Path.Combine(root, UpdateJob.UnderWayFile)); throw; }
    }

    /// <summary>Looks at an update that is still going or was cut off, such as by a power cut, and carries on with it.</summary>
    public Interrupted Look(Reopen reopen = Reopen.Normal)
    {
        var underWay = new FileInfo(Path.Combine(root, UpdateJob.UnderWayFile));
        // One that never got going must not keep the app closed.
        if (underWay.Exists && (DateTime.UtcNow - underWay.LastWriteTimeUtc).Duration() < TimeSpan.FromMinutes(2)) return Interrupted.StillInstalling;
        string busy = Path.Combine(target, ".onj-update.lock");
        if (File.Exists(busy))
            try { using var free = new FileStream(busy, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return Interrupted.StillInstalling; }
        if (!Pending(target)) return Interrupted.No;
        string? job = Directory.Exists(root) ? Directory.GetDirectories(root, "job-*").Where(Whole).MaxBy(Directory.GetCreationTimeUtc) : null;
        if (job == null) return Interrupted.Broken;
        Start(new(job, current), reopen);
        return Interrupted.Continued;

        static bool Whole(string job) => new[] { PackageFile, ManifestFile, SignatureFile, VersionsFile, Path.Combine(NewFolder, AppFile) }.All(name => File.Exists(Path.Combine(job, name)));
    }

    internal static bool Pending(string target) => File.Exists(Path.Combine(target, ".onj-update-pending.json"));

    /// <summary>How the last update ended, told once.</summary>
    public UpdateResult? TakeResult()
    {
        string file = Path.Combine(root, UpdateJob.ResultFile);
        try
        {
            if (!File.Exists(file)) return null;
            string[] lines = File.ReadAllLines(file);
            File.Delete(file);
            return lines.Length == 0 ? null : new(lines[0], lines.Length > 1 ? string.Join(" ", lines[1..]) : null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Removes what a finished update no longer needs.</summary>
    /// <returns>False when it has to be tried again later.</returns>
    public bool Clean()
    {
        // An update that was cut off still needs its copy of the old files.
        if (Pending(target)) return false;
        try { if (Directory.Exists(root)) Directory.Delete(root, true); return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    public static string Explain(Exception error) => error switch
    {
        HttpRequestException => Words.Of("The download page could not be reached. Try again later."),
        InvalidDataException => Words.Of("The update did not pass its safety check, so it was not used."),
        System.Runtime.Serialization.SerializationException => Words.Of("The download page could not be reached. It sent something unexpected. Try again later."),
        OperationCanceledException => Words.Of("The download was stopped."),
        UnauthorizedAccessException => Words.Of("Windows does not allow changes in the folder Daily Finds is in."),
        _ => Words.Of("The update could not be prepared.") + " " + error.Message
    };

    /// <summary>Refuses every address that is not a release of ours.</summary>
    private sealed class OnlyOurPage(string repository, HttpMessageHandler web) : DelegatingHandler(web)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken c)
        {
            var address = request.RequestUri!;
            bool ours = address.Scheme == "https" && address.IsDefaultPort && address.UserInfo == "" && (
                address.Host == "api.github.com" && address.AbsolutePath == $"/repos/{repository}/releases" ||
                address.Host == "github.com" && address.AbsolutePath.StartsWith($"/{repository}/releases/download/", StringComparison.Ordinal) ||
                address.Host == "release-assets.githubusercontent.com");
            return ours ? base.SendAsync(request, c) : throw new InvalidDataException("The update came from an unexpected address.");
        }
    }

#if UPDATE_TEST
    /// <summary>A pretend download page read from a folder. Left out of every normal build.</summary>
    private sealed class TestFeed : HttpMessageHandler
    {
        internal const string Repository = "someone/app";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken c)
        {
            string name = request.RequestUri!.Host == "api.github.com" ? "releases.json" : Path.GetFileName(request.RequestUri.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage { Content = new StreamContent(File.OpenRead(Path.Combine(Environment.GetEnvironmentVariable("DAILYFINDS_TEST_FEED")!, name))) });
        }
    }
#endif
}

/// <summary>The part that replaces the files. It runs from the unpacked new version, after the app has closed.</summary>
public sealed class UpdateJob
{
    internal const string ResultFile = "result.txt", UnderWayFile = "under-way.txt";
    private readonly string folder, root;
    private readonly int process;
    private readonly DateTime started;
    private readonly Version from, to;
    internal Action<string>? Status;

    public Reopen Reopen { get; }
    public string Target { get; }
    public string Version => to.ToString(3);
    /// <summary>False when the files are a mix of two versions.</summary>
    public bool CanReopen => !AppUpdate.Pending(Target);

    private UpdateJob(string folder, string root, string target, int process, DateTime started, Reopen reopen)
    {
        (this.folder, this.root, Target, this.process, this.started, Reopen) = (folder, root, target, process, started, reopen);
        string[] versions = File.ReadAllLines(Path.Combine(folder, AppUpdate.VersionsFile));
        (from, to) = (System.Version.Parse(versions[0]), System.Version.Parse(versions[1]));
    }

    /// <returns>Null when the app was started normally.</returns>
    public static UpdateJob? Read(string[] args, string appFolder, string? root = null)
    {
        if (args.FirstOrDefault() != AppUpdate.Flag) return null;
        string here = Path.TrimEndingDirectorySeparator(Path.GetFullPath(appFolder));
        if (args is not [_, var target, var id, var ticks, var reopen] || !Path.IsPathFullyQualified(target)) throw new InvalidDataException("The update was not started properly.");
        root ??= AppUpdate.RootFor(target);
        string job = Path.GetDirectoryName(here)!;
        if (Path.GetFileName(here) != AppUpdate.NewFolder || !string.Equals(Path.GetDirectoryName(job), root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The update was not started from its own folder.");
        return new(job, root, target, int.Parse(id, CultureInfo.InvariantCulture), new(long.Parse(ticks, CultureInfo.InvariantCulture), DateTimeKind.Utc), Enum.Parse<Reopen>(reopen));
    }

    /// <summary>Waits for the app to close and puts the new files in place. If that fails, the old ones are put back.</summary>
    /// <returns>What went wrong, or null.</returns>
    public string? Apply(string key)
    {
        string? problem = null;
        try
        {
            ProcessGuard.WaitForExit(process, Path.Combine(Target, AppUpdate.AppFile), started, TimeSpan.FromSeconds(30), CancellationToken.None);
            var policy = AppUpdate.Policy(key);
            policy.Status = Status;
            byte[] manifest = File.ReadAllBytes(Path.Combine(folder, AppUpdate.ManifestFile));
            string signature = File.ReadAllText(Path.Combine(folder, AppUpdate.SignatureFile)), scratch = Path.Combine(folder, "install"), backups = Path.Combine(root, "backups");
            PackageVerifier.VerifyManifest(manifest, signature, policy, to);
            UpdateInstaller.Recover(Target, scratch, backups, policy);
            ForgetOldList();
            UpdateInstaller.Install(Path.Combine(folder, AppUpdate.PackageFile), manifest, signature, from, to, policy, Target, scratch, backups);
        }
        catch (Exception error)
        {
            problem = error is InvalidDataException ? AppUpdate.Explain(error) : error is TimeoutException ? Words.Of("The app took too long to close.") :
                error is UnauthorizedAccessException or IOException && CanReopen ? Words.Of("One of its files was in use.") : error.Message;
        }
        try
        {
            File.WriteAllLines(Path.Combine(root, ResultFile), problem == null ? [Version] : [Version, problem]);
            File.Delete(Path.Combine(root, UnderWayFile));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return problem;
    }

    /// <summary>The list of files from the last update no longer counts once someone has copied another version over it.</summary>
    private void ForgetOldList()
    {
        string list = Path.Combine(Target, ".onj-update-manifest.json");
        if (!File.Exists(list)) return;
        string? version = null;
        try { using var json = JsonDocument.Parse(File.ReadAllBytes(list)); version = json.RootElement.GetProperty("version").GetString(); }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException) { }
        if (System.Version.TryParse(version, out var listed) && listed.ToString(3) == from.ToString(3)) return;
        File.Delete(list);
        File.Delete(Path.Combine(Target, ".onj-update-manifest.sig"));
    }
}
