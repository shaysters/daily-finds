using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Onj.SignedUpdater;

namespace DailyFinds;

/// <summary>Updates from start to end with small pretend programs, in a temporary folder and never online.</summary>
public sealed class UpdateTests : IDisposable
{
    private static readonly RSA Key = SigningKeys.CreatePrivateKey();
    private static readonly string PublicKey = SigningKeys.ExportXml(Key, false);
    private const string Page = "https://github.com/someone/app/releases/download/";

    private readonly string folder = Directory.CreateTempSubdirectory("dailyfinds-update").FullName;
    private readonly List<ProcessStartInfo> launched = [];
    private string Target => Path.Combine(folder, "app");
    private string Root => Path.Combine(folder, "updates");
    private string Found(string name) => File.ReadAllText(Path.Combine(Target, name));

    public UpdateTests()
    {
        Write(Target, "0.1.0", "old.dll");
        Directory.CreateDirectory(Path.Combine(Target, "User"));
        File.WriteAllText(Path.Combine(Target, "User", "Finds.json"), "my finds");
        File.WriteAllText(Path.Combine(Target, "My notes.txt"), "my notes");
    }

    public void Dispose() => Directory.Delete(folder, true);

    private static void Write(string to, string version, params string[] extra)
    {
        Directory.CreateDirectory(to);
        foreach (string name in extra.Concat(["DailyFinds.exe", "DailyFinds.dll", "DailyFinds.Core.dll"])) File.WriteAllText(Path.Combine(to, name), version);
    }

    private FakeWeb Published(string version, RSA? key = null, Action<string>? change = null, bool preview = false, params string[] extra)
    {
        string from = Path.Combine(folder, "files-" + version), name = $"DailyFinds-Windows-x64-{version}.zip", zip = Path.Combine(folder, name);
        Write(from, version, extra);
        ZipFile.CreateFromDirectory(from, zip);
        var signed = PackageSigner.Sign(zip, "DailyFinds", "windows-x64", Version.Parse(version), key ?? Key, AppUpdate.Policy(PublicKey));
        long size = new FileInfo(zip).Length;
        change?.Invoke(zip);
        byte[] package = File.ReadAllBytes(zip);
        string address = $"{Page}v{version}/{name}";
        return new FakeWeb()
            .Text("api.github.com/repos/someone/app/releases", JsonSerializer.Serialize(new[] { new { tag_name = "v" + version, draft = false, prerelease = preview, body = "What is new", assets = new[]
                { new { name, browser_download_url = address, size }, new { name = name + ".json", browser_download_url = address + ".json", size = 10L }, new { name = name + ".json.sig", browser_download_url = address + ".json.sig", size = 10L } } } }))
            .Text(address + ".json.sig", signed.Signature)
            .Add(address + ".json", () => new(HttpStatusCode.OK) { Content = new ByteArrayContent(signed.ManifestBytes) })
            .Add(address, () => new(HttpStatusCode.OK) { Content = new ByteArrayContent(package) });
    }

    private AppUpdate App(HttpMessageHandler web, string current = "0.1.0", string repository = "someone/app") =>
        new(Target, Root, repository, Version.Parse(current), PublicKey, web, launched.Add);

    private async Task<StagedUpdate> Stage(AppUpdate app) => await app.Download((await app.Check(default))!, null, default);

    private UpdateJob Job(StagedUpdate staged, AppUpdate app, Reopen reopen = Reopen.Normal)
    {
        app.Start(staged, reopen);
        var start = launched[^1];
        Assert.Equal("DailyFinds.exe", Path.GetFileName(start.FileName));
        // As if the app had already closed.
        string[] args = [.. start.ArgumentList];
        args[2] = "999999";
        return UpdateJob.Read(args, Path.GetDirectoryName(start.FileName)!, Root)!;
    }

    [Fact]
    public async Task AnUpdateReplacesTheProgramAndNothingElse()
    {
        var app = App(Published("0.2.0", extra: "new.dll"));
        var seen = new List<int>();
        var offer = await app.Check(default);
        Assert.Equal("What is new", offer!.Notes);
        var staged = await app.Download(offer, seen.Add, default);
        Assert.Equal(100, seen[^1]);
        Assert.Equal("0.1.0", Found("DailyFinds.exe"));
        var job = Job(staged, app);
        Assert.Null(job.Apply(PublicKey));
        Assert.Equal(Reopen.Normal, job.Reopen);
        Assert.True(job.CanReopen);
        Assert.Equal(Target, job.Target);
        foreach (string name in new[] { "DailyFinds.exe", "DailyFinds.dll", "DailyFinds.Core.dll", "new.dll" }) Assert.Equal("0.2.0", Found(name));
        Assert.Equal("my finds", Found("User/Finds.json"));
        Assert.Equal("my notes", Found("My notes.txt"));
        Assert.Equal(new UpdateResult("0.2.0", null), app.TakeResult());
        Assert.Null(app.TakeResult());
        Assert.True(app.Clean());
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public async Task ASecondUpdateTakesAwayFilesNoLongerNeeded()
    {
        var first = App(Published("0.2.0", extra: "gone.dll"));
        Assert.Null(Job(await Stage(first), first).Apply(PublicKey));
        Assert.Equal("0.2.0", Found("gone.dll"));
        var second = App(Published("0.3.0"), "0.2.0");
        Assert.Null(Job(await Stage(second), second).Apply(PublicKey));
        Assert.False(File.Exists(Path.Combine(Target, "gone.dll")));
        Assert.Equal("my notes", Found("My notes.txt"));
    }

    [Fact]
    public async Task CopyingAVersionOverByHandDoesNotStopLaterUpdates()
    {
        var first = App(Published("0.2.0"));
        Assert.Null(Job(await Stage(first), first).Apply(PublicKey));
        Write(Target, "0.3.0");
        var later = App(Published("0.4.0"), "0.3.0");
        Assert.Null(Job(await Stage(later), later).Apply(PublicKey));
        Assert.Equal("0.4.0", Found("DailyFinds.dll"));
    }

    [Theory]
    [InlineData("0.2.0")]
    [InlineData("0.3.0")]
    public async Task NothingIsOfferedWhenThereIsNothingNewer(string current) => Assert.Null(await App(Published("0.2.0"), current).Check(default));

    [Fact]
    public async Task PreviewVersionsAreNotOffered() => Assert.Null(await App(Published("0.2.0", preview: true)).Check(default));

    [Fact]
    public async Task NothingIsAskedBeforeTheAppIsPublished()
    {
        var web = Published("0.2.0");
        var app = App(web, repository: "");
        Assert.False(app.Available);
        Assert.Null(await app.Check(default));
        Assert.Empty(web.Asked);
        Assert.Equal("shaysters/daily-finds", AppInfo.Repository);
    }

    [Fact]
    public async Task AnUpdateSignedBySomeoneElseIsRefused()
    {
        using var other = SigningKeys.CreatePrivateKey();
        var app = App(Published("0.2.0", other));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Stage(app));
        Assert.Contains("safety check", AppUpdate.Explain(error));
        Assert.Empty(Directory.Exists(Root) ? Directory.GetDirectories(Root) : []);
        Assert.Equal("0.1.0", Found("DailyFinds.exe"));
    }

    [Fact]
    public async Task AChangedDownloadIsRefused()
    {
        var app = App(Published("0.2.0", change: zip => { byte[] all = File.ReadAllBytes(zip); all[40] ^= 1; File.WriteAllBytes(zip, all); }));
        await Assert.ThrowsAsync<InvalidDataException>(() => Stage(app));
        Assert.Equal("0.1.0", Found("DailyFinds.exe"));
    }

    [Fact]
    public async Task ADownloadChangedAfterCheckingIsRefused()
    {
        var app = App(Published("0.2.0"));
        var staged = await Stage(app);
        File.AppendAllText(Path.Combine(staged.Folder, "package.zip"), "x");
        Assert.NotNull(Job(staged, app).Apply(PublicKey));
        Assert.Equal("0.1.0", Found("DailyFinds.exe"));
        Assert.Equal("0.2.0", app.TakeResult()!.Version);
    }

    [Fact]
    public void APackageCannotTouchSavedFinds() =>
        Assert.Throws<InvalidDataException>(() => Published("0.2.0", change: null, extra: "User"));

    [Fact]
    public async Task AFileInUsePutsEverythingBack()
    {
        var app = App(Published("0.2.0"));
        var job = Job(await Stage(app), app);
        using (new FileStream(Path.Combine(Target, "DailyFinds.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.NotNull(job.Apply(PublicKey));
        Assert.True(job.CanReopen);
        foreach (string name in new[] { "DailyFinds.exe", "DailyFinds.dll", "DailyFinds.Core.dll" }) Assert.Equal("0.1.0", Found(name));
        Assert.NotNull(app.TakeResult()!.Problem);
        Assert.Equal(Interrupted.No, app.Look());
    }

    [Fact]
    public async Task AnInterruptedUpdateIsFinishedAtTheNextStart()
    {
        var app = App(Published("0.2.0"));
        var job = Job(await Stage(app), app);
        // Kept as it was after the first new file, as if the power had gone.
        string cut = Path.Combine(folder, "cut");
        job.Status = text =>
        {
            if (!text.StartsWith("Installed:") || Directory.Exists(cut)) return;
            Directory.CreateDirectory(cut);
            foreach (string file in Directory.GetFiles(Target).Where(file => !file.EndsWith(".lock"))) File.Copy(file, Path.Combine(cut, Path.GetFileName(file)));
        };
        Assert.Null(job.Apply(PublicKey));
        Directory.Delete(Target, true);
        Directory.Move(cut, Target);
        Assert.Single(new[] { "DailyFinds.exe", "DailyFinds.dll", "DailyFinds.Core.dll" }, name => Found(name) == "0.2.0");
        Assert.False(job.CanReopen);
        Assert.True(File.Exists(Path.Combine(Target, ".onj-update-pending.json")));
        Assert.False(app.Clean());
        launched.Clear();
        Assert.Equal(Interrupted.Continued, app.Look());
        string[] args = [.. launched.Single().ArgumentList];
        args[2] = "999999";
        Assert.Null(UpdateJob.Read(args, Path.GetDirectoryName(launched[0].FileName)!, Root)!.Apply(PublicKey));
        Assert.Equal("0.2.0", Found("DailyFinds.Core.dll"));
        Assert.Equal(Interrupted.No, app.Look());
    }

    [Fact]
    public void OpeningTheAppDuringAnUpdateIsNoticed()
    {
        var app = App(new FakeWeb());
        Assert.Equal(Interrupted.No, app.Look());
        using (new FileStream(Path.Combine(Target, ".onj-update.lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None)) Assert.Equal(Interrupted.StillInstalling, app.Look());
        Assert.Equal(Interrupted.No, app.Look());
        File.WriteAllText(Path.Combine(Target, ".onj-update-pending.json"), "{}");
        Assert.Equal(Interrupted.Broken, app.Look());
    }

    [Fact]
    public async Task OnlyTheAppsOwnPageIsAsked()
    {
        var web = new FakeWeb().Add("api.github.com", () => new(HttpStatusCode.Redirect) { Headers = { Location = new("https://example.com/releases") } });
        await Assert.ThrowsAsync<InvalidDataException>(() => App(web).Check(default));
        Assert.DoesNotContain(web.Asked, address => address.Contains("example.com"));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task NoAnswerIsExplained(HttpStatusCode status)
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => App(new FakeWeb().Text("api.github.com", "{}", status)).Check(default));
        Assert.Contains("could not be reached", AppUpdate.Explain(error));
    }

    [Fact]
    public async Task StoppingADownloadLeavesNothingBehind()
    {
        using var stop = new CancellationTokenSource();
        var app = App(Published("0.2.0"));
        var offer = await app.Check(default);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.Download(offer!, _ => stop.Cancel(), stop.Token));
        Assert.Empty(Directory.GetDirectories(Root));
    }

    [Fact]
    public void OtherStartsAreNotUpdates()
    {
        Assert.Null(UpdateJob.Read([], Target, Root));
        Assert.Null(UpdateJob.Read(["--tray"], Target, Root));
        // Only a copy unpacked by the updater may replace files.
        Assert.Throws<InvalidDataException>(() => UpdateJob.Read(["--apply-update", Target, "1", "1", "Normal"], Target, Root));
    }

    [Fact]
    public void TheAppHoldsOnlyThePublicKey()
    {
        using var key = SigningKeys.ImportXml(AppUpdate.PublicKey(), false);
        Assert.True(key.KeySize >= 3072);
        Assert.DoesNotContain("<D>", AppUpdate.PublicKey());
    }

    [Fact]
    public async Task ReopeningRightAwayDoesNotRemoveTheUpdate()
    {
        var app = App(Published("0.2.0"));
        // Started, but it has not come as far as touching the app's folder.
        var job = Job(await Stage(app), app);
        Assert.Equal(Interrupted.StillInstalling, App(new FakeWeb()).Look());
        Assert.Null(job.Apply(PublicKey));
        Assert.Equal(Interrupted.No, App(new FakeWeb()).Look());
    }

    [Fact]
    public async Task AnUpdateThatNeverRanDoesNotKeepTheAppClosed()
    {
        var app = App(Published("0.2.0"));
        app.Start(await Stage(app), Reopen.No);
        foreach (string file in Directory.GetFiles(Root)) File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-5));
        Assert.Equal(Interrupted.No, app.Look());
    }
}
