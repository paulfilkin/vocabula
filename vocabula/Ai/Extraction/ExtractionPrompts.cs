using System.Text.Json.Nodes;

namespace Vocabula.Ai.Extraction;

/// <summary>
/// The fixed prompts and reply tools of term extraction's AI model steps (#16, TDD 9.14).  They are for the model and
/// stay English in code, as the Assistant's do; the languages are named in each request.  Each prompt stays the same
/// for a whole run, so a hosted service can read it from its cache.  The model answers by calling the step's one tool,
/// whose schema is the reply's shape; a model on this computer that writes the JSON as text is read as well.
/// </summary>
public static class ExtractionPrompts
{
    public const string Candidates =
        "You find terms in text for a terminology database. A term is a word or phrase with a specialised meaning in the "
        + "subject of the text: names of things, parts, materials, processes, properties, units, roles, and product and "
        + "feature names. These are not terms: general-language words and phrases, whole sentences or clauses, everyday "
        + "verbs, numbers on their own, and people's names.\n\n"
        + "Copy each term exactly as it is written in the segment, as one continuous piece of that segment's text, with the "
        + "same spelling, case and form. Do not translate, correct, shorten, expand or change the form of a term, and do not "
        + "give anything that is not in the text. Give each term once for each segment it occurs in. A segment with no "
        + "terms gets none.\n\n"
        + "Answer only by calling report_terms.";

    public const string Targets =
        "You find the translations of terms in translated segments. Each item has a source term, a source segment that "
        + "contains it, and that segment's translation. Give the exact text in the translation that translates the term: "
        + "copy it from the translation as one continuous piece, with the spelling, case and form it has there. Do not "
        + "translate the term yourself, correct the translation, or give a form that is not in the translation. Where the "
        + "translation leaves the term out, or rephrases it so that no piece of it translates the term, give null.\n\n"
        + "Some items list translations that statistics suggest. Use one only if it is the text this translation uses for "
        + "the term.\n\n"
        + "Answer only by calling report_translations.";

    public const string BaseForms =
        "You give the dictionary form of terms for a terminology database: the form a termbase entry uses. For a noun or "
        + "noun phrase that is usually the singular and, where the language has cases, the nominative; for a verb, the "
        + "infinitive. Keep the capitals of proper names and of nouns the language writes with a capital. Choose from the "
        + "forms listed for each term: the dictionary form if it is there, otherwise the listed form closest to it.\n\n"
        + "Answer only by calling report_base_forms.";

    public const string Definitions =
        "You draft definitions for a terminology database. For each term, write one sentence that defines it as it is used "
        + "in the segments given, in the term's language, without starting with the term itself. If one of the segments "
        + "defines or explains the term, base the definition on it, and give from \"source\" with that segment's number. If "
        + "none does, write the definition from your own knowledge and give from \"model\" with no segment. Never present "
        + "your own knowledge as coming from the segments.\n\n"
        + "Answer only by calling report_definitions.";

    public static readonly ToolSpec CandidatesTool = new("report_terms", "Report the terms found in the segments.",
        Schema.Object(("terms", Schema.Array(Schema.Nested(null,
                ("term", Schema.String("The term exactly as it is in the segment."), true),
                ("segment", Schema.Integer("The segment's number."), true)),
            "Every term found, once per segment it occurs in."), true)));

    public static readonly ToolSpec TargetsTool = new("report_translations", "Report the translation of each item's term.",
        Schema.Object(("items", Schema.Array(Schema.Nested(null,
                ("item", Schema.Integer("The item's number."), true),
                ("translation", NullableString("The exact text in the translation that translates the term, or null."), true)),
            "One answer for each item."), true)));

    public static readonly ToolSpec BaseFormsTool = new("report_base_forms", "Report each term's dictionary form.",
        Schema.Object(("items", Schema.Array(Schema.Nested(null,
                ("id", Schema.Integer("The term's id."), true),
                ("base", Schema.String("The dictionary form, one of the forms listed."), true)),
            "One answer for each term."), true)));

    public static readonly ToolSpec DefinitionsTool = new("report_definitions", "Report a draft definition for each term.",
        Schema.Object(("items", Schema.Array(Schema.Nested(null,
                ("id", Schema.Integer("The term's id."), true),
                ("definition", Schema.String("One sentence."), true),
                ("from", Schema.String("Where the definition comes from.", "source", "model"), true),
                ("segment", NullableInteger("The number of the segment it is based on, or null."), false)),
            "One answer for each term."), true)));

    private static JsonObject NullableString(string description) =>
        new() { ["type"] = new JsonArray("string", "null"), ["description"] = description };

    private static JsonObject NullableInteger(string description) =>
        new() { ["type"] = new JsonArray("integer", "null"), ["description"] = description };
}
