using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using Vocabula.Ai.Extraction;
using Vocabula.Cloud;
using Vocabula.Terminology.Extraction;

namespace Vocabula.Tests;

/// <summary>
/// Trados Cloud projects as sources for term extraction (#72, TDD 13.5) against a stand-in: the projects listed, each
/// target file's newest bcm version (not the latest version, which can be a native file) downloaded and kept by version,
/// a second fetch downloading nothing, a new version replacing the old, and the project's segments read from the BCM.
/// </summary>
public sealed class CloudProjectTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", "projects-" + Guid.NewGuid().ToString("N"));
    private readonly Stand _stand = new();

    public CloudProjectTests()
    {
        Directory.CreateDirectory(_folder);
        CloudProjects.Root = _folder;
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static string Bcm(string target, string source, string translation) => $$$"""
        {"sourceLanguageCode":"en-GB","targetLanguageCode":"{{{target}}}","files":[{"originalFileName":"guide.docx","paragraphUnits":[
          {"source":{"type":"paragraph","children":[{"type":"segment","segmentNumber":"1","children":[{"type":"text","text":"{{{source}}}"}]}]},
           "target":{"type":"paragraph","children":[{"type":"segment","segmentNumber":"1","confirmationLevel":"Translated","children":[{"type":"text","text":"{{{translation}}}"}]}]}}]}]}
        """;

    private const string ProjectList = """
        {"itemCount":2,"items":[
          {"id":"p0","name":"Old manuals","status":"archived","createdAt":"2025-01-01T00:00:00Z","languageDirections":[{"sourceLanguage":{"languageCode":"en-GB"},"targetLanguage":{"languageCode":"es-ES"}}]},
          {"id":"p1","name":"Pumps","status":"inProgress","createdAt":"2026-11-01T00:00:00Z","languageDirections":[{"sourceLanguage":{"languageCode":"en-GB"},"targetLanguage":{"languageCode":"de-DE"}},{"sourceLanguage":{"languageCode":"en-GB"},"targetLanguage":{"languageCode":"fr-FR"}}]}]}
        """;

    private const string TargetFiles = """
        {"itemCount":2,"items":[
          {"id":"f-de","name":"guide.docx","languageDirection":{"sourceLanguage":{"languageCode":"en-GB"},"targetLanguage":{"languageCode":"de-DE"}}},
          {"id":"f-fr","name":"guide.docx","languageDirection":{"sourceLanguage":{"languageCode":"en-GB"},"targetLanguage":{"languageCode":"fr-FR"}}}]}
        """;

    private const string GermanVersions = """{"itemCount":3,"items":[{"id":"v1","type":"bcm","version":1},{"id":"v2","type":"bcm","version":2},{"id":"v3","type":"native","version":3}]}""";

    [Fact]
    public async Task Projects_are_listed_newest_first_with_their_languages()
    {
        var list = await CloudProjects.ListAsync(_stand.Service, Cancel);
        Assert.Equal(["Pumps", "Old manuals"], list.Select(p => p.Name));
        Assert.Equal("en-GB", list[0].SourceLanguage);
        Assert.Equal(["de-DE", "fr-FR"], list[0].TargetLanguages);
        Assert.Equal("archived", list[1].Status);
    }

    [Fact]
    public async Task The_newest_bcm_version_is_downloaded_once_and_replaced_when_it_changes()
    {
        var project = (await CloudProjects.ListAsync(_stand.Service, Cancel))[0];
        var first = await CloudProjects.FetchAsync(_stand.Service, "acc", project, null, Cancel);
        Assert.Equal((2, 0), (first.Downloaded, first.Reused));
        // The German file's latest version is native: its bcm version 2 was taken.
        Assert.Equal("v2", first.Project.Files.Single(f => f.TargetLanguage == "de-DE").VersionId);
        Assert.Equal(2, _stand.Downloads);

        var again = await CloudProjects.FetchAsync(_stand.Service, "acc", project, null, Cancel);
        Assert.Equal((0, 2), (again.Downloaded, again.Reused));
        Assert.Equal(2, _stand.Downloads);

        // A new bcm version of the French file: downloaded, and the old one removed.
        _stand.FrenchVersion = "v9";
        var third = await CloudProjects.FetchAsync(_stand.Service, "acc", project, null, Cancel);
        Assert.Equal((1, 1), (third.Downloaded, third.Reused));
        var files = Directory.GetFiles(CloudProjects.FolderOf("acc", "p1"), "*.bcm.json").Select(Path.GetFileName).Order().ToList();
        Assert.Equal(["de-DE-f-de-v2.bcm.json", "fr-FR-f-fr-v9.bcm.json"], files);
    }

    [Fact]
    public async Task A_cloud_project_source_reads_its_files_as_a_studio_project_does()
    {
        var project = (await CloudProjects.ListAsync(_stand.Service, Cancel))[0];
        var source = ExtractionSource.FromCloud((await CloudProjects.FetchAsync(_stand.Service, "acc", project, null, Cancel)).Project);
        Assert.Equal(SourceKind.CloudProject, source.Kind);
        Assert.Equal("trados-cloud-project:acc/p1", source.Path);
        Assert.Equal(["en-GB"], source.SourceLanguages);
        Assert.Equal(["de-DE", "fr-FR"], source.TargetLanguages);

        var french = source.Segments("en-GB", "fr-FR").Single();
        Assert.Equal(("Press the power button.", "Appuyez sur le bouton."), (french.Source, french.Target));
        Assert.Equal("guide.docx", french.Document);
        // One language only: the first target language's files, for their source text.
        var one = source.Segments("en-GB", null).Single();
        Assert.Equal("Press the power button.", one.Source);
        Assert.Null(one.Target);
    }

    /// <summary>Two projects; the first has a German and a French file, the German one's latest version native.</summary>
    private sealed class Stand : HttpMessageHandler
    {
        public Stand()
        {
            var account = new CloudAccount { TenantId = "t", ClientId = "c", ApiHost = "https://api.test" };
            account.SetSecret("s");
            Service = new CloudTermbaseService(new TradosCloudClient(account, null, new HttpClient(this)) { AuthAddress = "https://auth.test/token" });
        }

        public CloudTermbaseService Service { get; }
        public int Downloads;
        public string FrenchVersion = "v5";

        private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (request.RequestUri!.Host == "auth.test") return Task.FromResult(Json("""{"access_token":"x","expires_in":86400}"""));
            var path = request.RequestUri.AbsolutePath["/public-api/v1/".Length..];
            var answer = path switch
            {
                "projects" => Json(ProjectList),
                "projects/p1/target-files" => Json(TargetFiles),
                "projects/p1/target-files/f-de/versions" => Json(GermanVersions),
                "projects/p1/target-files/f-fr/versions" => Json("{\"itemCount\":1,\"items\":[{\"id\":\"" + FrenchVersion + "\",\"type\":\"bcm\",\"version\":" + (FrenchVersion == "v5" ? 5 : 9) + "}]}"),
                _ when path.EndsWith("/download") => Download(path),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") },
            };
            return Task.FromResult(answer);
        }

        private HttpResponseMessage Download(string path)
        {
            Downloads++;
            return Json(path.Contains("f-de")
                ? Bcm("de-DE", "Press the power button.", "Drücken Sie die Taste.")
                : Bcm("fr-FR", "Press the power button.", "Appuyez sur le bouton."));
        }
    }
}
