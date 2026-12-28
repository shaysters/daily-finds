using System.IO.Compression;
using System.Text.Json;
using DailyFinds;
using Onj.SignedUpdater;

// key <private key file> <public key file>: makes a signing key. Never replaces one.
// pack <app folder> <version> <private key file> <public key file> <out folder>: makes the three signed files a release needs.
// feed <out folder> <version> <notes>: a pretend download page, for trying an update on this computer.
switch (args)
{
    case ["key", var secret, var open]:
        if (File.Exists(secret)) throw new IOException("There is already a key there. It was not touched.");
        using (var key = SigningKeys.CreatePrivateKey())
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(secret))!);
            File.WriteAllText(secret, SigningKeys.ExportXml(key, true));
            File.WriteAllText(open, SigningKeys.ExportXml(key, false));
        }
        Console.WriteLine("Key made.");
        return;
    case ["pack", var app, var version, var secret, var open, var to]:
        if (Directory.Exists(Path.Combine(app, "User"))) throw new InvalidDataException("There is a User folder with saved finds in the app folder.");
        Directory.CreateDirectory(to);
        string zip = Path.Combine(to, Name(version));
        File.Delete(zip);
        ZipFile.CreateFromDirectory(app, zip, CompressionLevel.SmallestSize, false);
        var policy = AppUpdate.Policy(File.ReadAllText(open));
        using (var key = SigningKeys.ImportXml(File.ReadAllText(secret), true))
        {
            var signed = PackageSigner.Sign(zip, policy.Product, policy.Platform, Version.Parse(version), key, policy);
            // Fails here, not on someone's computer, when the two keys do not belong together.
            PackageVerifier.VerifyManifest(signed.ManifestBytes, signed.Signature, policy, Version.Parse(version));
            File.WriteAllBytes(zip + ".json", signed.ManifestBytes);
            File.WriteAllText(zip + ".json.sig", signed.Signature);
        }
        Console.WriteLine($"{Path.GetFileName(zip)}, {new FileInfo(zip).Length / 1048576} MB, signed.");
        return;
    case ["feed", var to, var version, var notes]:
        File.WriteAllText(Path.Combine(to, "releases.json"), JsonSerializer.Serialize(new[] { new { tag_name = "v" + version, draft = false, prerelease = false, body = notes, assets =
            new[] { "", ".json", ".json.sig" }.Select(end => Name(version) + end).Select(name => new { name, size = new FileInfo(Path.Combine(to, name)).Length, browser_download_url = $"https://github.com/someone/app/releases/download/v{version}/{name}" }) } }));
        return;
    default: throw new ArgumentException("Use key, pack or feed.");
}

static string Name(string version) => AppUpdate.PackageName.Replace("{version}", version);
