using Vocabula.Terminology.Exchange;

namespace Vocabula.Ui.Views;

/// <summary>The Convert workspace's choices (#19), kept in settings.json under <c>Convert</c>; a preset holds the same.</summary>
public sealed class ConvertChoices
{
    /// <summary>The output format, by <see cref="ConvertFormat"/> name.</summary>
    public string Format { get; set; } = nameof(ConvertFormat.Excel);

    /// <summary>Outputs go in <see cref="Folder"/> rather than beside each input.</summary>
    public bool UseFolder { get; set; }
    public string Folder { get; set; } = "";
    public string Existing { get; set; } = nameof(ExistingFiles.Number);
    public bool Bilingual { get; set; }
    public string Source { get; set; } = "";
    public string Target { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Copyright { get; set; } = "";

    /// <summary>Merging the files into one (#57): how (<see cref="MergeMode"/> name), by which language or field, regional varieties as one, into which master termbase.</summary>
    public bool Merge { get; set; }
    public string MergeMode { get; set; } = nameof(Terminology.Exchange.MergeMode.Append);
    public string MergeLanguage { get; set; } = "";
    public string MergeField { get; set; } = "";
    public bool SubLanguages { get; set; }
    public string Master { get; set; } = "";

    /// <summary>The content filter (#57), empty for none.</summary>
    public string Filter { get; set; } = "";

    /// <summary>Format settings (#81): pictures beside a spreadsheet or TBX output, and how spreadsheets are written.</summary>
    public bool Pictures { get; set; } = true;
    public bool SheetTags { get; set; } = true;
    public bool SheetHistory { get; set; }
    public bool SheetRowPerSynonym { get; set; }
    public bool SheetGroupFields { get; set; }
    public string SheetSeparator { get; set; } = "|";

    /// <summary>The field list (#83): what each language and field of the files is, by its name in them.</summary>
    public FieldList Fields { get; set; } = new();

    public ConvertChoices Copy()
    {
        var copy = (ConvertChoices)MemberwiseClone();
        copy.Fields = Fields.Copy();
        return copy;
    }
}

/// <summary>A named set of choices.</summary>
public sealed class ConvertPreset
{
    public string Name { get; set; } = "";
    public ConvertChoices Choices { get; set; } = new();
}

public sealed class ConvertSettings
{
    public ConvertChoices Current { get; set; } = new();
    public List<ConvertPreset> Presets { get; set; } = [];

    /// <summary>The preset chosen last, or empty.</summary>
    public string Preset { get; set; } = "";
}
