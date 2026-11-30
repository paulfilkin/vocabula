namespace Vocabula.Terminology.Storage;

/// <summary>The stages of opening a termbase, for its progress (#30).  The application words them.</summary>
public enum OpenStage
{
    /// <summary>The file is online only (OneDrive or another cloud-files provider) and is read for the first time, which downloads it; bytes.</summary>
    Downloading,

    /// <summary>The file is read to make its fingerprint, or to check it hasn't changed; bytes.</summary>
    Reading,

    /// <summary>The .sdltb's tables are copied into the working copy; rows, once counted.</summary>
    Copying,

    /// <summary>The working copy's indexes and full-text tables are built; no count.</summary>
    Indexing,

    /// <summary>The term table and field index are made from the entries; entries.</summary>
    Terms,

    /// <summary>The termbase is opened and its counts gathered; no count.</summary>
    Opening,
}

/// <summary>Where opening a termbase has got to: the stage, and how much of it is done of all (both 0 when it isn't counted).</summary>
public readonly record struct OpenProgress(OpenStage Stage, long Done, long Total);
