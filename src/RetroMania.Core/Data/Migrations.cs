namespace RetroMania.Core.Data;

/// <summary>Numbered schema scripts. PRAGMA user_version records the last one applied.</summary>
internal static class Migrations
{
    public static readonly string[] Scripts =
    [
        // 1: initial catalogue
        """
        CREATE TABLE Platform (
            Id TEXT PRIMARY KEY,
            Name TEXT NOT NULL,
            Maker TEXT NOT NULL,
            Year INTEGER,
            Accent TEXT NOT NULL,
            SortOrder INTEGER NOT NULL
        );

        CREATE TABLE LibraryRoot (
            Id INTEGER PRIMARY KEY,
            VolumeSerial TEXT NOT NULL,
            VolumeLabel TEXT,
            PathOnVolume TEXT NOT NULL,
            LastDriveRoot TEXT NOT NULL,
            IsManaged INTEGER NOT NULL DEFAULT 0,
            UNIQUE (VolumeSerial, PathOnVolume)
        );

        CREATE TABLE Game (
            Id INTEGER PRIMARY KEY,
            PlatformId TEXT NOT NULL REFERENCES Platform(Id),
            Title TEXT NOT NULL,
            SortTitle TEXT NOT NULL,
            Region TEXT,
            Tags TEXT,
            Year INTEGER,
            Publisher TEXT,
            Developer TEXT,
            Genre TEXT,
            Players INTEGER,
            Description TEXT,
            Serial TEXT,
            IsFavourite INTEGER NOT NULL DEFAULT 0,
            PlayCount INTEGER NOT NULL DEFAULT 0,
            PlaySeconds INTEGER NOT NULL DEFAULT 0,
            LastPlayed TEXT,
            AddedAt TEXT NOT NULL,
            Emulator TEXT,
            Core TEXT
        );
        CREATE INDEX IX_Game_Platform_Sort ON Game (PlatformId, SortTitle);
        CREATE INDEX IX_Game_Sort ON Game (SortTitle);
        CREATE INDEX IX_Game_LastPlayed ON Game (LastPlayed);

        CREATE TABLE GameFile (
            Id INTEGER PRIMARY KEY,
            GameId INTEGER NOT NULL REFERENCES Game(Id) ON DELETE CASCADE,
            RootId INTEGER NOT NULL REFERENCES LibraryRoot(Id),
            RelativePath TEXT NOT NULL,
            Size INTEGER NOT NULL,
            Crc32 TEXT,
            DiscNumber INTEGER,
            UNIQUE (RootId, RelativePath)
        );
        CREATE INDEX IX_GameFile_Game ON GameFile (GameId);
        CREATE INDEX IX_GameFile_Crc ON GameFile (Crc32);

        CREATE TABLE PlaySession (
            Id INTEGER PRIMARY KEY,
            GameId INTEGER NOT NULL REFERENCES Game(Id) ON DELETE CASCADE,
            StartedAt TEXT NOT NULL,
            Seconds INTEGER NOT NULL,
            Emulator TEXT
        );

        CREATE TABLE Setting (
            Key TEXT PRIMARY KEY,
            Value TEXT
        );

        CREATE VIRTUAL TABLE GameSearch USING fts5 (
            Title, Publisher, Developer,
            content = 'Game', content_rowid = 'Id',
            tokenize = 'unicode61 remove_diacritics 2'
        );
        CREATE TRIGGER Game_ai AFTER INSERT ON Game BEGIN
            INSERT INTO GameSearch (rowid, Title, Publisher, Developer) VALUES (new.Id, new.Title, new.Publisher, new.Developer);
        END;
        CREATE TRIGGER Game_ad AFTER DELETE ON Game BEGIN
            INSERT INTO GameSearch (GameSearch, rowid, Title, Publisher, Developer) VALUES ('delete', old.Id, old.Title, old.Publisher, old.Developer);
        END;
        CREATE TRIGGER Game_au AFTER UPDATE OF Title, Publisher, Developer ON Game BEGIN
            INSERT INTO GameSearch (GameSearch, rowid, Title, Publisher, Developer) VALUES ('delete', old.Id, old.Title, old.Publisher, old.Developer);
            INSERT INTO GameSearch (rowid, Title, Publisher, Developer) VALUES (new.Id, new.Title, new.Publisher, new.Developer);
        END;
        """,
    ];
}
