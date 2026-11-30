using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using Vocabula.Cloud;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// A cloud termbase's working copy (TDD 13.3, #17) against an in-memory stand-in for the cloud that keeps entries and
/// holds to the rules found against the service: a PUT must keep the ids of the languages an entry has, and every value
/// must name its field's id and name.  Reading, local changes, Save with its conflict check, and Refresh.
/// </summary>
public sealed class CloudCopyTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vocabula-copy-" + Guid.NewGuid().ToString("N"));
    private readonly FakeCloud _cloud = new();

    public CloudCopyTests()
    {
        Directory.CreateDirectory(_folder);
        CloudTermbaseService.PollEvery = TimeSpan.FromMilliseconds(1);
        _cloud.Add("""{"termbaseFieldValues":[{"termbaseFieldId":"f1","value":"Legal"}],"languages":[{"language":{"languageCode":"en-GB"},"terms":[{"text":"seize","systemStatus":"preferred","termbaseFieldValues":[{"termbaseFieldId":"f3","value":"Preferred"}]}]},{"language":{"languageCode":"fr"},"terms":[{"text":"saisir"}]}]}""");
        _cloud.Add("""{"languages":[{"language":{"languageCode":"en-GB"},"terms":[{"text":"capture"}]}]}""");
        _cloud.Add("""{"termbaseFieldValues":[{"termbaseFieldId":"f2","value":"true"}],"languages":[{"language":{"languageCode":"en-GB"},"terms":[{"text":"import"}]}]}""");
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { }
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private string Folder => Path.Combine(_folder, "copy");

    private async Task<(CloudCopyState State, TtbTermbase Ttb)> ReadAsync()
    {
        var state = await CloudCopies.ReadAsync(_cloud.Service, "acc", "tb1", Folder, "tester", null, Cancel);
        return (state, TtbTermbase.Open(CloudCopies.TtbOf(Folder)));
    }

    private static int IdOf(TtbTermbase ttb, string term) =>
        ttb.EntryIds().Single(id => ttb.GetEntry(id)!.Languages.SelectMany(l => l.Terms).Any(t => t.Text == term));

    [Fact]
    public async Task A_copy_holds_every_entry_with_its_cloud_id_and_no_changes()
    {
        var (state, ttb) = await ReadAsync();
        using (ttb)
        {
            Assert.Equal(3, ttb.EntryCount);
            Assert.Equal(3, state.Entries.Count);
            Assert.Equal(_cloud.Entries.Keys.Order(), state.Entries.Values.Select(e => e.CloudId).Order());
            Assert.False(CloudCopies.HasLocalChanges(state, ttb));
            Assert.Equal(FieldType.Picklist, ttb.Definition.Field("Subject")!.Type);
            var seize = ttb.GetEntry(IdOf(ttb, "seize"))!;
            Assert.Equal("Legal", seize.Fields.Single(f => f.Type == "Subject").Value);
            Assert.Equal("preferred", seize.Language("English (United Kingdom)")!.Terms.Single().Fields.Single(f => f.Type == CloudMapping.StatusField).Value);
            Assert.Equal(FieldValues.BooleanTrue, ttb.GetEntry(IdOf(ttb, "import"))!.Fields.Single().Value);
            // The state is kept beside the .ttb.
            Assert.Equal(3, CloudCopies.Load(Folder)!.Entries.Count);
        }
    }

    [Fact]
    public async Task Save_sends_what_changed_and_the_copy_then_agrees_with_the_cloud()
    {
        var (state, ttb) = await ReadAsync();
        using (ttb)
        {
            // Change one, add one, delete one.
            var seizeId = IdOf(ttb, "seize");
            var seize = ttb.GetEntry(seizeId)!;
            seize.Language("English (United Kingdom)")!.AddTerm("impound");
            ttb.UpdateEntry(seize, "tester", expectedStored: ttb.GetStoredText(seizeId));
            var added = Terminology.Model.Entry.New();
            added.AddLanguage("French", "FR").AddTerm("importer");
            ttb.AddEntries([added], "tester");
            ttb.DeleteEntry(IdOf(ttb, "capture"), "Tester");
            var (a, c, d) = CloudCopies.LocalChanges(state, ttb);
            Assert.Equal((1, 1, 1), (a.Count, c.Count, d.Count));

            var result = await CloudCopies.SaveAsync(_cloud.Service, Folder, state, ttb, overwrite: false, null, Cancel);
            Assert.Equal((1, 1, 1), (result.Added, result.Changed, result.Deleted));
            Assert.Empty(result.Conflicts);
            Assert.False(state.Changed);
            Assert.False(CloudCopies.HasLocalChanges(state, ttb));
            Assert.Equal(3, _cloud.Entries.Count);
            var cloudSeize = _cloud.Entries[state.Entries[seizeId].CloudId];
            Assert.Equal(["seize", "impound"], cloudSeize["languages"]!.AsArray().First(l => l!["language"]!["languageCode"]!.GetValue<string>() == "en-GB")!["terms"]!.AsArray().Select(t => t!["text"]!.GetValue<string>()));
            // The value went back to its field, with its name, and the status as the term's own.
            Assert.Equal("Legal", cloudSeize["termbaseFieldValues"]![0]!["value"]!.GetValue<string>());
            Assert.Equal("preferred", cloudSeize["languages"]!.AsArray().First(l => l!["language"]!["languageCode"]!.GetValue<string>() == "en-GB")!["terms"]![0]!["systemStatus"]!.GetValue<string>());
            Assert.Contains(_cloud.Entries.Values, e => e["languages"]![0]!["terms"]![0]!["text"]!.GetValue<string>() == "importer");
        }
    }

    [Fact]
    public async Task An_entry_changed_in_the_cloud_since_is_held_back_unless_overwritten()
    {
        var (state, ttb) = await ReadAsync();
        using (ttb)
        {
            var id = IdOf(ttb, "capture");
            _cloud.Edit(state.Entries[id].CloudId, e => e["languages"]![0]!["terms"]![0]!["text"] = "catch");
            var entry = ttb.GetEntry(id)!;
            entry.Languages.Single().Terms.Single().Text = "captured";
            ttb.UpdateEntry(entry, "tester", expectedStored: ttb.GetStoredText(id));

            var held = await CloudCopies.SaveAsync(_cloud.Service, Folder, state, ttb, overwrite: false, null, Cancel);
            Assert.Equal([id], held.Conflicts);
            Assert.Equal(0, held.Changed);
            Assert.True(state.Changed);
            Assert.Equal("catch", _cloud.Text(state.Entries[id].CloudId));

            var written = await CloudCopies.SaveAsync(_cloud.Service, Folder, state, ttb, overwrite: true, null, Cancel);
            Assert.Equal(1, written.Changed);
            Assert.Empty(written.Conflicts);
            Assert.Equal("captured", _cloud.Text(state.Entries[id].CloudId));
            Assert.False(state.Changed);
        }
    }

    [Fact]
    public async Task An_entry_the_cloud_refuses_stays_unsaved_and_the_save_goes_on()
    {
        var (state, ttb) = await ReadAsync();
        using (ttb)
        {
            // The same term twice in one language, which Trados Cloud refuses with 409; another change and a new entry.
            var seizeId = IdOf(ttb, "seize");
            var seize = ttb.GetEntry(seizeId)!;
            seize.Language("English (United Kingdom)")!.AddTerm("seize");
            ttb.UpdateEntry(seize, "tester", expectedStored: ttb.GetStoredText(seizeId));
            var captureId = IdOf(ttb, "capture");
            var capture = ttb.GetEntry(captureId)!;
            capture.Languages.Single().Terms.Single().Text = "captured";
            ttb.UpdateEntry(capture, "tester", expectedStored: ttb.GetStoredText(captureId));
            var added = Terminology.Model.Entry.New();
            added.AddLanguage("French", "FR").AddTerm("importer");
            ttb.AddEntries([added], "tester");
            var seizeBefore = _cloud.Entries[state.Entries[seizeId].CloudId].ToJsonString();

            var result = await CloudCopies.SaveAsync(_cloud.Service, Folder, state, ttb, overwrite: false, null, Cancel);
            Assert.Equal((1, 1, 0), (result.Added, result.Changed, result.Deleted));
            var refusal = Assert.Single(result.Refused);
            Assert.Equal(seizeId, refusal.EntryId);
            Assert.Equal(CloudProblem.Refused, refusal.Failure.Problem);
            Assert.Equal(409, refusal.Failure.Status);
            Assert.Equal("conflict", refusal.Failure.ErrorCode);
            Assert.Contains("duplicate", refusal.Failure.Values[1].ToString());
            // The others were sent; the refused one is as it was in the cloud and still a change here.
            Assert.Equal("captured", _cloud.Text(state.Entries[captureId].CloudId));
            Assert.Contains(_cloud.Entries.Values, e => e["languages"]![0]!["terms"]![0]!["text"]!.GetValue<string>() == "importer");
            Assert.Equal(seizeBefore, _cloud.Entries[state.Entries[seizeId].CloudId].ToJsonString());
            Assert.True(state.Changed);
            var (a, c, d) = CloudCopies.LocalChanges(state, ttb);
            Assert.Equal((0, 0), (a.Count, d.Count));
            Assert.Equal([seizeId], c);
        }
    }

    [Fact]
    public async Task An_entry_deleted_in_the_cloud_but_changed_here_is_gone_until_made_again()
    {
        var (state, ttb) = await ReadAsync();
        using (ttb)
        {
            var id = IdOf(ttb, "capture");
            _cloud.Entries.Remove(state.Entries[id].CloudId);
            var entry = ttb.GetEntry(id)!;
            entry.Languages.Single().Terms.Single().Text = "captured";
            ttb.UpdateEntry(entry, "tester", expectedStored: ttb.GetStoredText(id));
            var held = await CloudCopies.SaveAsync(_cloud.Service, Folder, state, ttb, overwrite: false, null, Cancel);
            Assert.Equal([id], held.GoneInCloud);
            var made = await CloudCopies.SaveAsync(_cloud.Service, Folder, state, ttb, overwrite: true, null, Cancel);
            Assert.Equal(1, made.Added);
            Assert.Equal("captured", _cloud.Text(state.Entries[id].CloudId));
        }
    }

    [Fact]
    public async Task Refresh_takes_the_clouds_changes_and_keeps_entries_changed_on_both_sides()
    {
        var (state, ttb) = await ReadAsync();
        using (ttb)
        {
            var seizeId = IdOf(ttb, "seize");
            var captureId = IdOf(ttb, "capture");
            var importId = IdOf(ttb, "import");
            // In the cloud: seize changed, capture changed, import deleted, a new entry.
            _cloud.Edit(state.Entries[seizeId].CloudId, e => e["languages"]![1]!["terms"]![0]!["text"] = "confisquer");
            _cloud.Edit(state.Entries[captureId].CloudId, e => e["languages"]![0]!["terms"]![0]!["text"] = "catch");
            _cloud.Entries.Remove(state.Entries[importId].CloudId);
            _cloud.Add("""{"languages":[{"language":{"languageCode":"de-DE"},"terms":[{"text":"Erfassung"}]}]}""");
            // Here: capture changed too.
            var capture = ttb.GetEntry(captureId)!;
            capture.Languages.Single().Terms.Single().Text = "captured";
            ttb.UpdateEntry(capture, "tester", expectedStored: ttb.GetStoredText(captureId));

            var result = await CloudCopies.RefreshAsync(_cloud.Service, Folder, state, ttb, "tester", null, Cancel);
            Assert.Equal((1, 1, 1), (result.Added, result.Updated, result.Deleted));
            Assert.Equal([captureId], result.Conflicts);
            Assert.Equal("confisquer", ttb.GetEntry(seizeId)!.Language("French")!.Terms.Single().Text);
            Assert.Equal("captured", ttb.GetEntry(captureId)!.Languages.Single().Terms.Single().Text);
            Assert.Null(ttb.GetEntry(importId));
            Assert.Equal(3, ttb.EntryCount);
            // Only capture is still to send.
            var (a, c, d) = CloudCopies.LocalChanges(state, ttb);
            Assert.Equal((0, 1, 0), (a.Count, c.Count, d.Count));
            Assert.True(state.Changed);
        }
    }

    [Fact]
    public async Task A_changed_structure_stops_save_and_refresh()
    {
        var (state, ttb) = await ReadAsync();
        using (ttb)
        {
            _cloud.ExtraField = true;
            var save = await Assert.ThrowsAsync<CloudException>(() => CloudCopies.SaveAsync(_cloud.Service, Folder, state, ttb, false, null, Cancel));
            Assert.Equal(CloudProblem.StructureChanged, save.Failure.Problem);
            var refresh = await Assert.ThrowsAsync<CloudException>(() => CloudCopies.RefreshAsync(_cloud.Service, Folder, state, ttb, "tester", null, Cancel));
            Assert.Equal(CloudProblem.StructureChanged, refresh.Failure.Problem);
        }
    }

    [Fact]
    public void Addresses_name_the_account_and_termbase()
    {
        var address = CloudCopies.AddressOf("acc1", "tb9");
        Assert.True(CloudCopies.IsAddress(address));
        Assert.Equal(("acc1", "tb9"), CloudCopies.ParseAddress(address));
        Assert.Null(CloudCopies.ParseAddress(@"C:\Termbases\x.ttb"));
    }

    [Fact]
    public void A_fingerprint_ignores_ids_and_dates_but_not_content()
    {
        var a = JsonNode.Parse("""{"id":"1","lastModifiedAt":"x","languages":[{"id":"l1","language":{"languageCode":"en-GB"},"terms":[{"id":"t1","text":"a"}]},{"id":"l2","language":{"languageCode":"fr"},"terms":[{"text":"b"}]}]}""")!;
        var b = JsonNode.Parse("""{"id":"2","languages":[{"language":{"languageCode":"fr"},"terms":[{"id":"t9","text":"b"}]},{"language":{"languageCode":"EN-GB"},"terms":[{"text":"a"}]}]}""")!;
        var c = JsonNode.Parse("""{"languages":[{"language":{"languageCode":"en-GB"},"terms":[{"text":"a","systemStatus":"admitted"}]},{"language":{"languageCode":"fr"},"terms":[{"text":"b"}]}]}""")!;
        Assert.Equal(CloudEntries.Hash(a), CloudEntries.Hash(b));
        Assert.NotEqual(CloudEntries.Hash(a), CloudEntries.Hash(c));
    }

    // ---- The stand-in ----

    /// <summary>
    /// One termbase in memory with three languages and three fields, its entries by id, answering GET, POST, PUT and
    /// DELETE as the service does, and refusing a PUT that drops a kept language's id or a value's name.
    /// </summary>
    internal sealed class FakeCloud : HttpMessageHandler
    {
        private int _next;

        public FakeCloud()
        {
            var account = new CloudAccount { TenantId = "t", ClientId = "c", ApiHost = "https://api.test" };
            account.SetSecret("s");
            Service = new CloudTermbaseService(new TradosCloudClient(account, null, new HttpClient(this)) { AuthAddress = "https://auth.test/token" });
        }

        public CloudTermbaseService Service { get; }
        public Dictionary<string, JsonObject> Entries { get; } = [];
        public bool ExtraField { get; set; }

        private static readonly (string Id, string Name, string Level, string Type)[] Fields = [("f1", "Subject", "entry", "picklist"), ("f2", "Reviewed", "entry", "boolean"), ("f3", "Status", "term", "picklist")];
        private static readonly Dictionary<string, string> English = new() { ["en-GB"] = "English (United Kingdom)", ["fr"] = "French", ["de-DE"] = "German (Germany)" };

        /// <summary>An entry as the service keeps it: every part with an id, values with their field's name.</summary>
        public string Add(string json)
        {
            var entry = JsonNode.Parse(json)!.AsObject();
            var id = $"e{++_next}";
            Stamp(entry, id);
            Entries[id] = entry;
            return id;
        }

        public void Edit(string id, Action<JsonObject> change)
        {
            change(Entries[id]);
            Stamp(Entries[id], id);
        }

        public string Text(string id) => Entries[id]["languages"]![0]!["terms"]![0]!["text"]!.GetValue<string>();

        private void Stamp(JsonObject entry, string id)
        {
            entry["id"] = id;
            entry["termbaseFieldValues"] ??= new JsonArray();
            void Values(JsonNode? list)
            {
                foreach (var v in list?.AsArray() ?? [])
                {
                    v!["id"] ??= $"v{++_next}";
                    v["name"] = Fields.First(f => f.Id == v["termbaseFieldId"]!.GetValue<string>()).Name;
                }
            }
            Values(entry["termbaseFieldValues"]);
            foreach (var l in entry["languages"]!.AsArray())
            {
                l!["id"] ??= $"l{++_next}";
                var code = l["language"]!["languageCode"]!.GetValue<string>();
                l["language"]!["englishName"] = English[code];
                l["termbaseFieldValues"] ??= new JsonArray();
                Values(l["termbaseFieldValues"]);
                foreach (var t in l["terms"]!.AsArray())
                {
                    t!["id"] ??= $"t{++_next}";
                    t["termbaseFieldValues"] ??= new JsonArray();
                    Values(t["termbaseFieldValues"]);
                }
            }
        }

        private JsonObject Termbase() => new()
        {
            ["id"] = "tb1", ["name"] = "Copy test", ["location"] = new JsonObject { ["id"] = "r", ["name"] = "r" },
            ["termbaseStructure"] = new JsonObject
            {
                ["languages"] = new JsonArray(English.Select(e => (JsonNode)new JsonObject { ["languageCode"] = e.Key, ["englishName"] = e.Value }).ToArray()),
                ["fields"] = new JsonArray(Fields.Concat(ExtraField ? [("f9", "Note", "entry", "text")] : []).Select(f => (JsonNode)new JsonObject
                {
                    ["id"] = f.Id, ["name"] = f.Name, ["level"] = f.Level, ["dataType"] = f.Type, ["allowMultiple"] = false, ["isMandatory"] = false,
                    ["pickListValues"] = f.Type == "picklist" ? new JsonArray("Legal", "Medical", "Preferred", "Admitted") : new JsonArray(),
                }).ToArray()),
            },
        };

        private static HttpResponseMessage Json(JsonNode? json, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(json?.ToJsonString() ?? "", Encoding.UTF8, "application/json") };

        private static HttpResponseMessage Refused(string name) =>
            Json(new JsonObject { ["errorCode"] = "invalid", ["message"] = "Input validation errors", ["details"] = new JsonArray(new JsonObject { ["code"] = "invalid", ["name"] = name }) }, HttpStatusCode.BadRequest);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (request.RequestUri!.Host == "auth.test") return Json(new JsonObject { ["access_token"] = "token", ["expires_in"] = 86400 });
            if (request.RequestUri.AbsolutePath == "/public-api/v1/termbases")
                return Json(new JsonObject { ["itemCount"] = 1, ["items"] = new JsonArray(Termbase()) });
            var path = request.RequestUri.AbsolutePath["/public-api/v1/termbases/tb1".Length..];
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
            var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(cancel));
            switch (request.Method.Method, path)
            {
                case ("GET", ""):
                    return Json(Termbase());
                case ("GET", "/entries"):
                    var skip = int.Parse(query["skip"] ?? "0");
                    var top = int.Parse(query["top"] ?? "100");
                    var page = Entries.Values.Skip(skip).Take(top).Select(e => (JsonNode)e.DeepClone()).ToArray();
                    return Json(new JsonObject { ["itemCount"] = Entries.Count, ["items"] = new JsonArray(page) });
                case ("POST", "/entries"):
                    return Json(new JsonObject { ["id"] = Add(body!.ToJsonString()) }, HttpStatusCode.Created);
                case ("GET", var terms) when terms.StartsWith("/terms/"):
                    // The cloud's term search: terms in the language holding the text.
                    var language = terms["/terms/".Length..];
                    var search = query["search"] ?? "";
                    var hits = Entries.Values.SelectMany(e => e["languages"]!.AsArray()
                            .Where(l => l!["language"]!["languageCode"]!.GetValue<string>() == language)
                            .SelectMany(l => l!["terms"]!.AsArray())
                            .Where(t => t!["text"]!.GetValue<string>().Contains(search, StringComparison.OrdinalIgnoreCase))
                            .Select(t => (JsonNode)new JsonObject { ["entryId"] = e["id"]!.GetValue<string>(), ["id"] = t!["id"]!.GetValue<string>(), ["text"] = t["text"]!.GetValue<string>() }))
                        .ToArray();
                    return Json(new JsonObject { ["itemCount"] = hits.Length, ["items"] = new JsonArray(hits) });
            }
            var id = path.StartsWith("/entries/") ? path["/entries/".Length..] : "";
            if (!Entries.TryGetValue(id, out var entry)) return Json(new JsonObject { ["errorCode"] = "notFound", ["message"] = "Termbase entry could not be found." }, HttpStatusCode.NotFound);
            switch (request.Method.Method)
            {
                case "GET":
                    return Json(entry.DeepClone());
                case "DELETE":
                    Entries.Remove(id);
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                case "PUT":
                    var kept = entry["languages"]!.AsArray().ToDictionary(l => l!["language"]!["languageCode"]!.GetValue<string>(), l => l!["id"]!.GetValue<string>());
                    var languages = body!["languages"]!.AsArray();
                    for (var i = 0; i < languages.Count; i++)
                    {
                        var code = languages[i]!["language"]!["languageCode"]!.GetValue<string>();
                        if (kept.TryGetValue(code, out var languageId) && languages[i]!["id"]?.GetValue<string>() != languageId) return Refused($"entry.languages[{i}].language");
                    }
                    // The same term twice in one language, as Trados Cloud answered it on 29 November 2026.
                    for (var i = 0; i < languages.Count; i++)
                    {
                        var texts = languages[i]!["terms"]!.AsArray().Select(t => t!["text"]!.GetValue<string>()).ToList();
                        if (texts.Count != texts.Distinct().Count())
                        {
                            var at = Enumerable.Range(0, texts.Count).First(k => texts.IndexOf(texts[k]) < k);
                            return Json(new JsonObject
                            {
                                ["errorCode"] = "conflict", ["message"] = "An entry with the same value already exists",
                                ["details"] = new JsonArray(new JsonObject { ["code"] = "duplicate", ["name"] = $"concept.languages[{i}].terms[{at}].text" }),
                            }, HttpStatusCode.Conflict);
                        }
                    }
                    if (body.ToJsonString().Contains("\"termbaseFieldId\"") && body.AsObject().DescendantValues().Any(v => v["termbaseFieldId"] is not null && v["name"] is null))
                        return Refused("termbaseFieldValues.value[0].name");
                    var replaced = body.AsObject();
                    // Terms come back with new ids; languages keep theirs.
                    foreach (var t in replaced["languages"]!.AsArray().SelectMany(l => l!["terms"]!.AsArray())) t!.AsObject().Remove("id");
                    Entries[id] = replaced;
                    Stamp(replaced, id);
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            return new HttpResponseMessage(HttpStatusCode.MethodNotAllowed);
        }
    }
}

internal static class JsonWalk
{
    /// <summary>Every object in a JSON tree.</summary>
    public static IEnumerable<JsonObject> DescendantValues(this JsonObject node)
    {
        yield return node;
        foreach (var (_, child) in node)
        {
            if (child is JsonObject o)
                foreach (var d in o.DescendantValues()) yield return d;
            else if (child is JsonArray a)
                foreach (var d in a.OfType<JsonObject>().SelectMany(x => x.DescendantValues())) yield return d;
        }
    }
}
