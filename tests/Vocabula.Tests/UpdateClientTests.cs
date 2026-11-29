using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Vocabula.Updates;

namespace Vocabula.Tests;

/// <summary>
/// The update client (vocabula/Updates/UpdateClient.cs, compiled in here): version order, the latest-release answer,
/// and the checks a downloaded installer must pass before anything is installed.  Keys are made in the test; no
/// network is used.
/// </summary>
public sealed class UpdateClientTests : IDisposable
{
    private const string Slug = "vocabula";
    private const string Endpoint = "https://updates.example/wp-json/multifarious-updates/v1/products/vocabula/latest";
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public UpdateClientTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        _key.Dispose();
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private Dictionary<string, string> Keys => new() { ["test-1"] = _key.ExportSubjectPublicKeyInfoPem() };

    private UpdateClient Client(string current = "0.1.0", string slug = Slug, HttpMessageHandler? handler = null) =>
        new(Endpoint, slug, Keys, SemanticVersion.Parse(current), "Vocabula", new HttpClient(handler ?? new Answer(HttpStatusCode.NotFound, "")));

    /// <summary>An installer of random bytes and a release that describes and signs it as the publisher would.</summary>
    private (string Path, UpdateInfo Info) Release(string version = "0.2.0", string channel = "stable", ECDsa? signer = null)
    {
        var bytes = RandomNumberGenerator.GetBytes(4096);
        var path = Path.Combine(_folder, "setup.exe");
        File.WriteAllBytes(path, bytes);
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var message = Encoding.UTF8.GetBytes(UpdateClient.BuildMessage(Slug, version, channel, hash, bytes.Length));
        var signature = (signer ?? _key).SignData(message, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return (path, new UpdateInfo
        {
            Product = Slug,
            Version = version,
            Channel = channel,
            ReleaseChannel = channel,
            Size = bytes.Length,
            Sha256 = hash,
            Signature = Convert.ToBase64String(signature),
            KeyId = "test-1",
            DownloadUrl = "https://updates.example/download/1",
        });
    }

    // ---- versions ----

    [Fact]
    public void Versions_order_as_semver_says()
    {
        // The example order from semver.org 2.0.0, section 11.
        string[] ordered = ["1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta", "1.0.0-beta.2", "1.0.0-beta.11", "1.0.0-rc.1", "1.0.0", "1.0.1", "1.1.0", "2.0.0"];
        for (var i = 1; i < ordered.Length; i++)
            Assert.True(SemanticVersion.Parse(ordered[i - 1]) < SemanticVersion.Parse(ordered[i]), $"{ordered[i - 1]} < {ordered[i]}");
        Assert.True(SemanticVersion.Parse("0.10.0") > SemanticVersion.Parse("0.9.9"));
        Assert.Equal(0, SemanticVersion.Parse("1.0.0+build.5").CompareTo(SemanticVersion.Parse("1.0.0")));
    }

    [Theory]
    [InlineData("1.0")]
    [InlineData("01.0.0")]
    [InlineData("v1.0.0")]
    [InlineData("1.0.0-")]
    [InlineData("")]
    public void Invalid_versions_are_refused(string text) => Assert.False(SemanticVersion.TryParse(text, out _));

    // ---- verification ----

    [Fact]
    public void A_genuine_release_passes()
    {
        var (path, info) = Release();
        Assert.Null(Client().Verify(path, info));
    }

    [Fact]
    public void The_signed_message_has_the_plugins_form() =>
        Assert.Equal("multifarious-update-v1\nvocabula\n0.2.0\nstable\nabcdef\n4096", UpdateClient.BuildMessage("vocabula", "0.2.0", "stable", "ABCDEF", 4096));

    [Fact]
    public void A_changed_byte_is_refused()
    {
        var (path, info) = Release();
        var bytes = File.ReadAllBytes(path);
        bytes[100] ^= 0xFF;
        File.WriteAllBytes(path, bytes);
        Assert.Equal(UpdateProblem.HashMismatch, Client().Verify(path, info)?.Problem);
    }

    [Fact]
    public void A_file_of_the_wrong_size_is_refused()
    {
        var (path, info) = Release();
        File.AppendAllText(path, "x");
        Assert.Equal(UpdateProblem.SizeWrong, Client().Verify(path, info)?.Problem);
    }

    [Fact]
    public void A_missing_file_is_refused()
    {
        var (path, info) = Release();
        File.Delete(path);
        Assert.Equal(UpdateProblem.FileMissing, Client().Verify(path, info)?.Problem);
    }

    [Fact]
    public void An_unknown_key_is_refused()
    {
        var (path, info) = Release();
        info.KeyId = "test-2";
        var failure = Client().Verify(path, info);
        Assert.Equal(UpdateProblem.UnknownKey, failure?.Problem);
        Assert.Equal("test-2", failure!.Values.Single());
    }

    [Fact]
    public void A_signature_by_another_key_is_refused()
    {
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var (path, info) = Release(signer: other);
        Assert.Equal(UpdateProblem.SignatureBad, Client().Verify(path, info)?.Problem);
    }

    [Fact]
    public void A_release_signed_for_another_channel_is_refused()
    {
        var (path, info) = Release(channel: "beta");
        info.ReleaseChannel = "stable";
        Assert.Equal(UpdateProblem.SignatureBad, Client().Verify(path, info)?.Problem);
    }

    [Fact]
    public void A_release_signed_for_another_product_is_refused()
    {
        var (path, info) = Release();
        Assert.Equal(UpdateProblem.SignatureBad, Client(slug: "mycelia").Verify(path, info)?.Problem);
    }

    [Fact]
    public void A_signature_that_is_not_base64_is_refused()
    {
        var (path, info) = Release();
        info.Signature = "not base64!";
        Assert.Equal(UpdateProblem.SignatureNotBase64, Client().Verify(path, info)?.Problem);
    }

    [Fact]
    public void Whitespace_in_the_signature_is_tolerated()
    {
        var (path, info) = Release();
        info.Signature = string.Join("\n", info.Signature.Chunk(20).Select(c => new string(c)));
        Assert.Null(Client().Verify(path, info));
    }

    [Fact]
    public void Downloads_come_only_from_the_update_server_over_https()
    {
        var client = Client();
        Assert.True(client.IsAllowedDownload(new Uri("https://updates.example/download/1")));
        Assert.False(client.IsAllowedDownload(new Uri("https://elsewhere.example/download/1")));
        Assert.False(client.IsAllowedDownload(new Uri("http://updates.example/download/1")));
        Assert.Throws<ArgumentException>(() => new UpdateClient("http://updates.example/latest", Slug, Keys, SemanticVersion.Parse("0.1.0"), "Vocabula"));
    }

    // ---- download ----

    [Fact]
    public async Task A_download_that_fails_verification_leaves_no_file()
    {
        var (path, info) = Release();
        var bytes = File.ReadAllBytes(path);
        bytes[0] ^= 0xFF;
        var client = Client(handler: new Answer(HttpStatusCode.OK, bytes));
        var folder = Path.Combine(_folder, "downloads");
        var ex = await Assert.ThrowsAsync<UpdateException>(() => client.DownloadAndVerifyAsync(info, folder, "VocabulaSetup", null, TestContext.Current.CancellationToken));
        Assert.Equal(UpdateProblem.HashMismatch, ex.Failure.Problem);
        Assert.Empty(Directory.EnumerateFiles(folder));
    }

    [Fact]
    public async Task A_genuine_download_is_kept_under_its_own_name()
    {
        var (path, info) = Release();
        var client = Client(handler: new Answer(HttpStatusCode.OK, File.ReadAllBytes(path)));
        var saved = await client.DownloadAndVerifyAsync(info, Path.Combine(_folder, "downloads"), "VocabulaSetup", null, TestContext.Current.CancellationToken);
        Assert.Equal("VocabulaSetup-0.2.0.exe", Path.GetFileName(saved));
        Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(saved));
    }

    // ---- the latest-release answer ----

    private static string Json(string version, string channel = "stable", string product = Slug, string? minimum = null) =>
        $$"""
        {"product":"{{product}}","name":"Vocabula","channel":"{{channel}}","releaseChannel":"{{channel}}","version":"{{version}}",
         "minimumVersion":{{(minimum is null ? "null" : $"\"{minimum}\"")}},"size":4096,"sha256":"{{new string('a', 64)}}",
         "signature":"AA==","keyId":"test-1","downloadUrl":"https://updates.example/download/1","notes":""}
        """;

    [Theory]
    [InlineData("0.2.0", null, UpdateOutcome.Available)]
    [InlineData("0.2.0", "0.1.5", UpdateOutcome.Required)]
    [InlineData("0.1.0", null, UpdateOutcome.UpToDate)]
    [InlineData("0.0.9", null, UpdateOutcome.UpToDate)]
    public async Task The_answer_is_compared_with_the_running_version(string latest, string? minimum, UpdateOutcome expected)
    {
        var client = Client(handler: new Answer(HttpStatusCode.OK, Json(latest, minimum: minimum)));
        Assert.Equal(expected, (await client.CheckAsync("stable", TestContext.Current.CancellationToken)).Outcome);
    }

    [Fact]
    public async Task A_stable_check_is_never_offered_a_beta()
    {
        var client = Client(handler: new Answer(HttpStatusCode.OK, Json("0.2.0-beta.1", "beta")));
        Assert.Equal(UpdateOutcome.NoRelease, (await client.CheckAsync("stable", TestContext.Current.CancellationToken)).Outcome);
        Assert.Equal(UpdateOutcome.Available, (await client.CheckAsync("beta", TestContext.Current.CancellationToken)).Outcome);
    }

    [Fact]
    public async Task No_release_and_server_errors_are_told_apart()
    {
        Assert.Equal(UpdateOutcome.NoRelease, (await Client().CheckAsync("stable", TestContext.Current.CancellationToken)).Outcome);

        var failed = await Client(handler: new Answer(HttpStatusCode.InternalServerError, "")).CheckAsync("stable", TestContext.Current.CancellationToken);
        Assert.Equal(UpdateOutcome.Failed, failed.Outcome);
        Assert.Equal(UpdateProblem.ServerStatus, failed.Error?.Problem);
    }

    [Fact]
    public async Task An_answer_about_another_product_fails()
    {
        var result = await Client(handler: new Answer(HttpStatusCode.OK, Json("0.2.0", product: "mycelia"))).CheckAsync("stable", TestContext.Current.CancellationToken);
        Assert.Equal(UpdateOutcome.Failed, result.Outcome);
        Assert.Equal(UpdateProblem.OtherProduct, result.Error?.Problem);
    }

    [Fact]
    public async Task An_incomplete_answer_fails()
    {
        var result = await Client(handler: new Answer(HttpStatusCode.OK, "{\"product\":\"vocabula\"}")).CheckAsync("stable", TestContext.Current.CancellationToken);
        Assert.Equal(UpdateProblem.Incomplete, result.Error?.Problem);
    }

    /// <summary>Answers every request with one status and body.</summary>
    private sealed class Answer(HttpStatusCode status, byte[] body) : HttpMessageHandler
    {
        public Answer(HttpStatusCode status, string body) : this(status, Encoding.UTF8.GetBytes(body)) { }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(body) });
    }
}
