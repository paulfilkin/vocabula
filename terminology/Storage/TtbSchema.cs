namespace Vocabula.Terminology.Storage;

/// <summary>
/// The table layout of a .ttb file, written exactly as termbases made by other programs have it, so that they accept
/// Vocabula's files.  Research: Docs/Research/TTB_Schema.sql.  Order matters: tables, then the pragmas, then indexes,
/// then the full-text index and its triggers.
/// </summary>
internal static class TtbSchema
{
    public static readonly string[] Tables =
    [
        """
        CREATE TABLE "mtBlobs" (
            "ObjectId" INTEGER NOT NULL CONSTRAINT "PK_mtBlobs" PRIMARY KEY AUTOINCREMENT,
            "ConceptId" INTEGER NOT NULL,
            "Blob" TEXT NOT NULL,
            "Name" TEXT NOT NULL
        )
        """,
        """
        CREATE TABLE "mtCatalog" (
            "ObjectId" INTEGER NOT NULL CONSTRAINT "PK_mtCatalog" PRIMARY KEY AUTOINCREMENT,
            "Name" TEXT NOT NULL,
            "UserId" INTEGER NOT NULL,
            "RoleId" INTEGER NOT NULL,
            "ObjectType" INTEGER NOT NULL,
            "SystemObject" INTEGER NOT NULL,
            "Description" TEXT NOT NULL,
            "Version" INTEGER NOT NULL
        )
        """,
        """
        CREATE TABLE "mtCatalogObjects" (
            "ObjectId" INTEGER NOT NULL CONSTRAINT "PK_mtCatalogObjects" PRIMARY KEY AUTOINCREMENT,
            "Description" TEXT NOT NULL
        )
        """,
        """
        CREATE TABLE "mtConcepts" (
            "ConceptId" INTEGER NOT NULL CONSTRAINT "PK_mtConcepts" PRIMARY KEY AUTOINCREMENT,
            "Text" TEXT NOT NULL,
            "Incomplete" INTEGER NOT NULL
        )
        """,
        """
        CREATE TABLE "mtFields" (
            "Name" TEXT NOT NULL CONSTRAINT "PK_mtFields" PRIMARY KEY,
            "Type" INTEGER NOT NULL
        )
        """,
        """
        CREATE TABLE "mtFieldsValues" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_mtFieldsValues" PRIMARY KEY AUTOINCREMENT,
            "Index" TEXT NOT NULL,
            "Level" INTEGER NOT NULL,
            "Path" TEXT NOT NULL,
            "EntryId" INTEGER NOT NULL,
            "Value" TEXT NOT NULL,
            "CompleteValue" TEXT NULL
        )
        """,
        """
        CREATE TABLE "mtIndexes" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_mtIndexes" PRIMARY KEY AUTOINCREMENT,
            "Name" TEXT NOT NULL,
            "Locale" TEXT NOT NULL
        )
        """,
        """
        CREATE TABLE "mtLocks" (
            "ConceptId" INTEGER NOT NULL CONSTRAINT "PK_mtLocks" PRIMARY KEY AUTOINCREMENT,
            "Lock" TEXT NOT NULL,
            "SessionId" TEXT NOT NULL
        )
        """,
        """
        CREATE TABLE "mtSearchStats" (
            "UserId" TEXT NOT NULL,
            "SearchString" TEXT NOT NULL,
            "SearchType" TEXT NOT NULL,
            "SearchFlags" TEXT NOT NULL,
            "IndexName" TEXT NOT NULL,
            "FilterName" TEXT NULL,
            "ExecutionTime" TEXT NOT NULL
        )
        """,
        """
        CREATE TABLE "mtSystem" (
            "Name" TEXT NOT NULL CONSTRAINT "PK_mtSystem" PRIMARY KEY,
            "Value" TEXT NOT NULL
        )
        """,
        """
        CREATE TABLE "mtTermbaseProps" (
            "PropId" INTEGER NOT NULL CONSTRAINT "PK_mtTermbaseProps" PRIMARY KEY AUTOINCREMENT,
            "Value" TEXT NOT NULL
        )
        """,
        """
        CREATE TABLE "mtTerms" (
            "TermId" INTEGER NOT NULL CONSTRAINT "PK_mtTerms" PRIMARY KEY AUTOINCREMENT,
            "TermText" TEXT NOT NULL,
            "IndexId" INTEGER NOT NULL,
            "ConceptId" INTEGER NOT NULL
        )
        """,
        """
        CREATE TABLE "UniqueIDs" (
            "TheName" TEXT NOT NULL CONSTRAINT "PK_UniqueIDs" PRIMARY KEY,
            "TheId" INTEGER NOT NULL
        )
        """,
    ];

    /// <summary>WAL is kept in the file; the other two apply to the creating connection.</summary>
    public static readonly string[] CreationPragmas =
    [
        "PRAGMA journal_mode=WAL",
        "PRAGMA synchronous=NORMAL",
        "PRAGMA temp_store=MEMORY",
    ];

    public static readonly string[] Indexes =
    [
        "CREATE INDEX IF NOT EXISTS idx_fields_values_combo ON mtFieldsValues ([index], [level], [path])",
        "CREATE INDEX IF NOT EXISTS idx_fields_values_entryid ON mtFieldsValues ([entryid])",
        "CREATE INDEX IF NOT EXISTS idx_fields_values_value ON mtFieldsValues ([value])",
        "CREATE INDEX IF NOT EXISTS idx_terms_termtext ON mtTerms(TermText)",
        "CREATE INDEX IF NOT EXISTS idx_terms_indexid_termtext ON mtTerms(IndexId, TermText)",
        "CREATE INDEX IF NOT EXISTS idx_terms_conceptid ON mtTerms(ConceptId)",
        "CREATE INDEX IF NOT EXISTS idx_terms_conceptid_indexid ON mtTerms(ConceptId, IndexId)",
    ];

    /// <summary>The full-text index over terms, kept up to date by triggers inside the file.</summary>
    public static readonly string[] FullText =
    [
        """
        CREATE VIRTUAL TABLE IF NOT EXISTS terms_fts USING fts5(
            TermText,
            content='mtTerms',
            content_rowid='TermId',
            tokenize='unicode61 remove_diacritics 0',
            prefix = '2, 3'
        )
        """,
        """
        CREATE TRIGGER IF NOT EXISTS terms_fts_insert AFTER INSERT ON mtTerms BEGIN
            INSERT INTO terms_fts(rowid, TermText) VALUES (new.TermId, new.TermText);
        END
        """,
        """
        CREATE TRIGGER IF NOT EXISTS terms_fts_update AFTER UPDATE ON mtTerms BEGIN
            INSERT INTO terms_fts(terms_fts, rowid, TermText) VALUES('delete', old.TermId, old.TermText);
            INSERT INTO terms_fts(rowid, TermText) VALUES(new.TermId, new.TermText);
        END
        """,
        """
        CREATE TRIGGER IF NOT EXISTS terms_fts_delete AFTER DELETE ON mtTerms BEGIN
            INSERT INTO terms_fts(terms_fts, rowid, TermText) VALUES('delete', old.TermId, old.TermText);
        END
        """,
    ];

    /// <summary>The tables a termbase must have to be opened.</summary>
    public static readonly string[] RequiredTables =
        ["mtBlobs", "mtCatalog", "mtCatalogObjects", "mtConcepts", "mtFields", "mtFieldsValues", "mtIndexes", "mtSystem", "mtTerms", "terms_fts"];

    // Catalogue object types and the special ids of catalogue objects and blobs.
    public const int DefinitionObjectId = -2;
    public const int CatalogFilter = 1;
    public const int CatalogStyleSheet = 2;
    public const int CatalogInputModel = 3;
    public const int CatalogVersion = 2025;
    public const int BlobCopyright = -4, BlobFriendlyName = -5, BlobDescription = -6;
}
