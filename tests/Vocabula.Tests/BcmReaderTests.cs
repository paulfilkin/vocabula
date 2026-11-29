using System.Text;
using Vocabula.Terminology.Extraction;

namespace Vocabula.Tests;

/// <summary>
/// The BCM reader (#72) on an invented document in the shape Trados Cloud's file versions download in: every kind of
/// content a segment holds, segments wrapped at paragraph level, structure-only units, statuses and locks.
/// </summary>
public sealed class BcmReaderTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", "bcm-" + Guid.NewGuid().ToString("N"));

    public BcmReaderTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private const string Document = """
        {"id":"d1","name":"guide.docx","sourceLanguageCode":"en-GB","targetLanguageCode":"de-DE","files":[
         {"id":"f1","originalFileName":"guide.docx","paragraphUnits":[
          {"id":"u1","source":{"type":"paragraph","children":[
             {"type":"segment","segmentNumber":"1","children":[
               {"type":"text","text":"Press the "},
               {"type":"tagPair","children":[{"type":"text","text":"power button"}]},
               {"type":"text","text":" and"},{"type":"placeholderTag"},{"type":"text","text":"wait."}]},
             {"type":"text","text":" "},
             {"type":"segment","segmentNumber":"2","children":[{"type":"text","text":"The ink   cartridge­is empty."}]}]},
           "target":{"type":"paragraph","children":[
             {"type":"segment","segmentNumber":"1","confirmationLevel":"Translated","children":[
               {"type":"text","text":"Drücken Sie die "},
               {"type":"tagPair","children":[{"type":"text","text":"Ein-Taste"}]},
               {"type":"text","text":" und warten Sie."}]},
             {"type":"segment","segmentNumber":"2","confirmationLevel":"ApprovedSignOff","isLocked":true,"children":[{"type":"text","text":"Die Tintenpatrone ist leer."}]}]}},
          {"id":"u2","isStructure":true,"source":{"type":"paragraph","children":[{"type":"segment","segmentNumber":"3","children":[{"type":"text","text":"Header"}]}]}},
          {"id":"u3","isLocked":true,"source":{"type":"paragraph","children":[
             {"type":"tagPair","children":[
               {"type":"segment","segmentNumber":"4","children":[
                 {"type":"locked","children":[{"type":"text","text":"PW-200"}]},
                 {"type":"text","text":" pump "},
                 {"type":"comment","children":[{"type":"text","text":"housing"}]},
                 {"type":"revision","revisionType":"Deleted","children":[{"type":"text","text":" old"}]},
                 {"type":"revision","revisionType":"Inserted","children":[{"type":"text","text":" cover"}]},
                 {"type":"feedback","feedbackType":"Deleted","children":[{"type":"text","text":" plate"}]},
                 {"type":"terminology","children":[{"type":"structureTag"},{"type":"text","text":"seal"}]}]}]}]},
           "target":{"type":"paragraph","children":[
             {"type":"segment","segmentNumber":"4","confirmationLevel":"Draft","children":[]}]}},
          {"id":"u4","source":{"type":"paragraph","children":[
             {"type":"segment","segmentNumber":"5","children":[{"type":"placeholderTag"}]},
             {"type":"segment","segmentNumber":"6","children":[{"type":"text","text":"Untranslated sentence."}]}]}}
         ]}]}
        """;

    private string Write(string json)
    {
        var path = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".bcm.json");
        File.WriteAllText(path, json, new UTF8Encoding(false));
        return path;
    }

    [Fact]
    public void Segments_have_their_text_translation_status_and_lock()
    {
        var segments = BcmReader.Read(Write(Document)).ToList();
        Assert.Equal(["1", "2", "4", "6"], segments.Select(s => s.Location));
        Assert.All(segments, s => Assert.Equal("guide.docx", s.Document));

        Assert.Equal("Press the power button and wait.", segments[0].Source);
        Assert.Equal("Drücken Sie die Ein-Taste und warten Sie.", segments[0].Target);
        Assert.Equal(SegmentStatus.Translated, segments[0].Status);
        Assert.False(segments[0].Locked);

        // White space made single, soft hyphens out, as every reader cleans.
        Assert.Equal("The ink cartridgeis empty.", segments[1].Source);
        Assert.Equal(SegmentStatus.SignedOff, segments[1].Status);
        Assert.True(segments[1].Locked);

        // Wrapped at paragraph level; locked content, comments and insertions kept, deletions out; the unit's lock.
        Assert.Equal("PW-200 pump housing cover seal", segments[2].Source);
        Assert.Null(segments[2].Target);
        Assert.Equal(SegmentStatus.Draft, segments[2].Status);
        Assert.True(segments[2].Locked);

        // No target segment: not translated.
        Assert.Null(segments[3].Target);
        Assert.Equal(SegmentStatus.NotTranslated, segments[3].Status);
    }

    [Fact]
    public void Languages_come_from_the_document()
    {
        Assert.Equal(("en-GB", "de-DE"), BcmReader.Languages(Write(Document)));
        Assert.Equal(("fr", (string?)null), BcmReader.Languages(Write("""{"sourceLanguageCode":"fr","files":[]}""")));
    }

    [Fact]
    public void The_document_can_be_named_by_the_caller()
    {
        Assert.All(BcmReader.Read(Write(Document), "Project › guide.docx"), s => Assert.Equal("Project › guide.docx", s.Document));
    }

    [Fact]
    public void A_file_that_isnt_json_is_unreadable_and_a_missing_one_not_found()
    {
        var ex = Assert.Throws<SourceException>(() => BcmReader.Read(Write("not json")).ToList());
        Assert.Equal(SourceError.Unreadable, ex.Error);
        Assert.Equal(SourceError.NotFound, Assert.Throws<SourceException>(() => BcmReader.Read(Path.Combine(_folder, "none.json")).ToList()).Error);
    }
}
